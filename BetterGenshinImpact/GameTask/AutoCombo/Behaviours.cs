using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.AutoFight.Model;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Helpers;
using CsTrees;
using CsTrees.Blackboard;
using System;
using System.Threading.Tasks;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.AutoCombo;

/// <summary>
/// Outbreak Readiness Detection Assistance
/// </summary>
internal static class BehaviourHelper
{
    /// <summary>
    /// Check whether the specified character Q burst is ready (shared determination by IsBurstReady and UseBurstIfReady)
    /// cached Outputs whether this result comes from cache
    /// </summary>
    /// <param name="runtime">The running environment used for screenshots, the node passes the running environment where the target character is located (<see cref="Avatar.Runtime"/>) </param>
    /// <param name="avatar">Target character</param>
    /// <param name="cached">Whether this result comes from cache</param>
    public static bool CheckBurstReady(GameRuntime runtime, Avatar avatar, out bool cached)
    {
        using var frame = runtime.CaptureToRectArea();

        // Characters on the field do not read the cache and are re-tested every time to avoid hitting the expired status after being cut; the test results are written to the cache regardless of whether they are present or not.
        // (The ready state is monotonous before release. After the scene detects readiness, it can be directly hit by switching back to the background)
        // The presence path is determined using the ONNX classifier that is homologous to UseBurst (connected domain detection will misjudge "energy is not full" as ready);
        // Off-field paths are detected with sidebar Hough rings. The classifier returns Unknown with low confidence and is treated as not ready.
        var isActive = Bv.IsCharacterActive(frame, avatar.Index);
        cached = !isActive && avatar.IsBurstReady;

        var ready = cached || (isActive
            ? Avatar.IsBurstReadyByClassify(frame) == BurstReadyState.Ready
            : Bv.IsSkillReady(frame, avatar.Index, true));
        if (ready && !cached)
        {
            avatar.IsBurstReady = true;
        }

        return ready;
    }
}

/// <summary>
/// Use elemental combat skills (E)
/// If the target character is not present, switch to that character first and then release; after release, OCR will be automatically cooled and recorded.
/// </summary>
public partial class UseSkill : Behaviour
{
    private readonly Avatar _avatar;
    private readonly bool _hold;

    public UseSkill(string name, Avatar avatar, bool hold) : base(name)
    {
        _avatar = avatar;
        _hold = hold;
    }

    protected async override Task<Status> Update()
    {
        // Switch will first take a screenshot to determine whether it is already in the character, and then decide whether to press the button to try again. If it is already in the character, there will be no operation.
        _avatar.Switch();
        _avatar.UseSkill(_hold);
        return Status.Success;
    }
}

/// <summary>
/// Use Elemental Burst (Q)
/// If the target character is not present, switch to that character first and then release; if Q is not ready, it will be skipped internally (not considered a failure)
/// </summary>
public partial class UseBurst : Behaviour
{
    public UseBurst(string name, Avatar avatar) : base(name)
    {
        _avatar = avatar;
    }

    private readonly Avatar _avatar;

    protected async override Task<Status> Update()
    {
        // First reset the role's readiness cache, and then IsBurstReady will be re-detected.
        _avatar.IsBurstReady = false;

        // TODO: Avatar.UseBurst will still detect the readiness status internally; after it supports trusting the external readiness status,
        // Trusted IsBurstReady cached Ready skips this recheck
        _avatar.Switch();
        _avatar.UseBurst();

        return Status.Success;
    }
}

/// <summary>
/// Query whether E skill is ready (conditional node)
/// Judgment based on Avatar three-state cooling record: ready returns Success, cooling or unknown returns Failure.
/// When the cooling status is unknown (E has been used but CD has not been read), the user needs to refresh the OCR recognition and disambiguation before making a decision.
/// </summary>
public partial class IsSkillReady : Behaviour
{
    private readonly Avatar _avatar;

    private IsSkillReady(string name, Avatar avatar) : base(name)
    {
        _avatar = avatar;
    }

    /// <summary>
    /// Blackboard key (read-only): UseEQThenDoActions writes its own _avatar in the action process.
    /// Reading matches its own _avatar → in a certain UseEQ child node chain → judged 02/03 ready;
    /// Cannot read or does not match → default to original E 01.
    /// </summary>
    [BlackboardKey(Access = Access.Read)]
    public BehaviourKeyAccess<Avatar> LeadCastingAvatar { get; private set; } = null!;

    protected async override Task<Status> Update()
    {
        // Read the matching character → be in a certain UseEQ sub-node chain → relax the E skill icon judgment; otherwise only recognize 01
        var inLeadCast = LeadCastingAvatar.TryGet(out var lead) && ReferenceEquals(lead, _avatar);
        var state = _avatar.GetSkillCdState(!inLeadCast);
        if (state == SkillCdState.Unknown)
        {
            // E The cooldown icon only displays the current character on the field, and the visual judgment takes effect after killing someone (GetSkillCdState already contains OCR functions)
            _avatar.Switch();
            state = _avatar.GetSkillCdState(!inLeadCast);
        }

        return state == SkillCdState.Ready ? Status.Success : Status.Failure;
    }
}

/// <summary>
/// Query whether Q burst is ready (condition node)
/// On-field characters use the ONNX classifier to detect the bottom center icon (same source as UseBurst internal determination), and off-field characters detect the team bar icon on the right.
/// Cache only ready results (Avatar.IsBurstReady) - the ready state is monotonic until released,
/// It will be reset until UseBurst is released; it will not be cached if it is not ready, and will be rechecked every time.
/// The characters on the field do not read the cache (to avoid hitting the expired status after cutting people), and they are re-tested every time, but the test results are still written to the cache;
/// When an off-field character hits the ready cache, it will be returned directly. If it is not ready, it will not be cached and will be rechecked every time.
/// Returns Success when ready, Failure when not ready. No cutting, no blocking, no button side effects.
/// </summary>
public partial class IsBurstReady : Behaviour
{
    public IsBurstReady(string name, Avatar avatar) : base(name)
    {
        _avatar = avatar;
    }

    private readonly Avatar _avatar;

    protected async override Task<Status> Update()
    {
        return BehaviourHelper.CheckBurstReady(_avatar.Runtime, _avatar, out _)
            ? Status.Success
            : Status.Failure;
    }
}

/// <summary>
/// Check and release after Q burst is ready (condition + action node)
/// If it is not ready, it returns Failure, with no cutting, no button pressing, and no side effects; if it is ready, it switches to the target character and releases it, and returns Success after it is released.
/// Compared with the IsBurstReady+UseBurst combination, it will not succeed silently when it is not ready, which can prevent high-priority branches from blocking the Selector due to false successes.
/// </summary>
public partial class UseBurstIfReady : Behaviour
{
    public UseBurstIfReady(string name, Avatar avatar) : base(name)
    {
        _avatar = avatar;
    }

    private readonly Avatar _avatar;

    protected async override Task<Status> Update()
    {
        // If it is not ready, it will directly fail, and the upper Selector will naturally fall to the lower position to replace it; no interruption will occur, and no invalid keys will be generated.
        if (!BehaviourHelper.CheckBurstReady(_avatar.Runtime, _avatar, out _))
        {
            return Status.Failure;
        }

        // First reset the role's readiness cache, and then IsBurstReady will be re-detected.
        _avatar.IsBurstReady = false;

        // TODO: Avatar.UseBurst will still detect the readiness status internally; after it supports trusting the external readiness status,
        // The readiness result of CheckBurstReady can be trusted to skip this recheck.
        _avatar.Switch();
        _avatar.UseBurst();

        return Status.Success;
    }
}

/// <summary>
/// Check that the E combat skill is ready and then release it (condition + action integration node)
/// Judgment based on the Avatar cooling record: Failure is returned during cooling, without cutting people or pressing buttons; when ready, it switches to the target character and releases it, returning Success.
/// When the cooling status is unknown (E has been used but CD has not been read), the OCR recognition disambiguation is refreshed once: it is released only when it is still ready, otherwise Failure is returned.
/// Compared with the IsSkillReady+UseSkill combination, there will be no invalid key presses when not ready, nor will the Selector be blocked on false success.
/// </summary>
public partial class UseSkillIfReady : Behaviour
{
    private readonly Avatar _avatar;
    private readonly bool _hold;

    private UseSkillIfReady(string name, Avatar avatar, bool hold) : base(name)
    {
        _avatar = avatar;
        _hold = hold;
    }

    /// <summary>
    /// Blackboard key (read-only): UseEQThenDoActions writes its own _avatar in the action process.
    /// Reading matches its own _avatar → in a certain UseEQ child node chain → judged 02/03 ready;
    /// Cannot read or does not match → default to original E 01.
    /// </summary>
    [BlackboardKey(Access = Access.Read)]
    public BehaviourKeyAccess<Avatar> LeadCastingAvatar { get; private set; } = null!;

    protected async override Task<Status> Update()
    {
        // Read the matching character → be in a certain UseEQ sub-node chain → relax the E skill icon judgment; otherwise only recognize 01
        var inLeadCast = LeadCastingAvatar.TryGet(out var lead) && ReferenceEquals(lead, _avatar);
        var state = _avatar.GetSkillCdState(!inLeadCast);
        if (state == SkillCdState.Unknown)
        {
            // E The cooldown icon only displays the current character on the field, and the visual judgment takes effect after killing someone (GetSkillCdState already contains OCR functions)
            _avatar.Switch();
            state = _avatar.GetSkillCdState(!inLeadCast);
        }

        // Only Ready is released, Unknown/Cooldown are considered not ready.
        if (state != SkillCdState.Ready)
        {
            return Status.Failure;
        }

        _avatar.Switch();
        _avatar.UseSkill(_hold);
        return Status.Success;
    }
}

/// <summary>
/// Normal attack (non-blocking): Click the left button every 0.2 seconds for the specified time. During the period, it returns to Running, and when the time is up, it returns to Success.
/// If the target character is not present, switch to that character first
/// </summary>
public partial class Attack : Behaviour
{
    private readonly Avatar _avatar;
    private readonly double _seconds;
    private readonly TimeProvider _timeProvider;

    /// <summary>Click interval (milliseconds), consistent with the rhythm of Avatar.Attack </summary>
    private const int ClickIntervalMs = 200;

    /// <summary>The starting point of the window; null means it has not started yet (cut the person and click the first time on the first Tick) </summary>
    private DateTimeOffset? _startAt;

    private DateTimeOffset _lastClickAt;

    public Attack(string name, Avatar avatar, double seconds, TimeProvider? timeProvider = null) : base(name)
    {
        AssertUtils.IsTrue(seconds > 0, "The attack duration must be greater than 0");
        _avatar = avatar;
        _seconds = seconds;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    protected override void Initialize()
    {
        _startAt = null;
    }

    protected async override Task<Status> Update()
    {
        var now = _timeProvider.GetLocalNow();

        // First entry: cut people, record the starting point of the window
        if (_startAt == null)
        {
            _avatar.Switch();
            _startAt = now;
        }

        // Time is up: the window ends normally (first shot now - _startAt == 0, impossible to hit)
        if (now - _startAt >= TimeSpan.FromSeconds(_seconds))
        {
            return Status.Success;
        }

        // Click according to a fixed rhythm. If the interval between two clicks is insufficient, the camera will idle.
        if (now - _lastClickAt >= TimeSpan.FromMilliseconds(ClickIntervalMs))
        {
            InputHub.Foreground.SimulateAction(GIActions.NormalAttack);
            _lastClickAt = now;
        }

        return Status.Running;
    }
}

/// <summary>
/// Heavy hit (press and hold the left button) for a specified period of time
/// If the target character is not present, switch to that character first
/// </summary>
public partial class Charge : Behaviour
{
    private readonly Avatar _avatar;
    private readonly double _seconds;

    public Charge(string name, Avatar avatar, double seconds) : base(name)
    {
        AssertUtils.IsTrue(seconds > 0, "The charge duration must be greater than 0");
        _avatar = avatar;
        _seconds = seconds;
    }

    protected async override Task<Status> Update()
    {
        _avatar.Switch();
        _avatar.Charge((int)TimeSpan.FromSeconds(_seconds).TotalMilliseconds);
        return Status.Success;
    }
}

/// <summary>
/// Walk in the specified direction for the specified duration
/// direction is w/a/s/d (not case sensitive); if the target character is not present, switch to that character first
/// </summary>
public partial class Walk : Behaviour
{
    private readonly Avatar _avatar;
    private readonly string _direction;
    private readonly double _seconds;

    public Walk(string name, Avatar avatar, string direction, double seconds) : base(name)
    {
        direction = direction.Trim().ToLowerInvariant();
        AssertUtils.IsTrue(direction is "w" or "a" or "s" or "d", $"walk方向必须是w/a/s/d，当前是{direction}");
        AssertUtils.IsTrue(seconds > 0, "The walk duration must be greater than 0");
        _avatar = avatar;
        _direction = direction;
        _seconds = seconds;
    }

    protected async override Task<Status> Update()
    {
        _avatar.Switch();
        _avatar.Walk(_direction, (int)TimeSpan.FromSeconds(_seconds).TotalMilliseconds);
        return Status.Success;
    }
}

/// <summary>
/// Sprint for specified duration
/// If the target character is not present, switch to that character first
/// </summary>
public partial class Dash : Behaviour
{
    private readonly Avatar _avatar;
    private readonly double _seconds;

    public Dash(string name, Avatar avatar, double seconds) : base(name)
    {
        AssertUtils.IsTrue(seconds > 0, "dash duration must be greater than 0");
        _avatar = avatar;
        _seconds = seconds;
    }

    protected async override Task<Status> Update()
    {
        _avatar.Switch();
        _avatar.Dash((int)TimeSpan.FromSeconds(_seconds).TotalMilliseconds);
        return Status.Success;
    }
}

/// <summary>
/// jump
/// If the target character is not present, switch to that character first
/// </summary>
public partial class Jump : Behaviour
{
    private readonly Avatar _avatar;

    public Jump(string name, Avatar avatar) : base(name)
    {
        _avatar = avatar;
    }

    protected async override Task<Status> Update()
    {
        _avatar.Switch();
        _avatar.Jump();
        return Status.Success;
    }
}
