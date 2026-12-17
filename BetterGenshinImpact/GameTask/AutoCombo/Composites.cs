using BetterGenshinImpact.GameTask.AutoFight.Model;
using CsTrees;
using CsTrees.Blackboard;
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace BetterGenshinImpact.GameTask.AutoCombo;

/// <summary>
/// Combination base class of starting skill + station window: first check and release the starting skill once (if it is not ready, the overall return is Failure),
/// When ready, the station will execute sub-actions in turn after release until the station duration or number of rounds is satisfied.
/// </summary>
public abstract class UseEQThenDoActions : Composite
{
    protected readonly Avatar _avatar;

    /// <summary>Station duration (seconds); 0</summary> in round mode
    private readonly double _seconds;

    /// <summary>The number of station rounds; in duration mode, it is 0</summary>
    private readonly int _times;

    /// <summary>The number of completed rounds (round mode) </summary>
    private int _completedLoops;

    /// <summary>Window start timestamp (Stopwatch); reset on overall restart (duration mode) </summary>
    private long _startTicks;

    /// <summary>The sub-action index of the current rotation; reserved across Ticks to support the continuation of non-blocking sub-actions </summary>
    private int _index;

    /// <summary>Whether the starting skill has been released; it will not be released repeatedly when the window is interrupted and re-entered, and will be reset when the whole restarts</summary>
    private bool _leadDone;

    /// <summary>
    /// Blackboard key: Mark "This role is in the UseEQ process".
    /// </summary>
    public abstract BehaviourKeyAccess<Avatar> LeadCastingAvatar { get; set; }

    protected UseEQThenDoActions(string name, Avatar avatar, double seconds, int times, IEnumerable<Behaviour> children) : base(name, children)
    {
        _avatar = avatar;
        _seconds = seconds;
        _times = times;

        FeedbackMessage = times > 0 ? $"Station{times} round" : $"Station{seconds} seconds";
    }

    /// <summary> Check and release the starting skill once; return false if not ready (overall Failure, no cutting, no button pressing) </summary>
    protected abstract bool CastUseEQ();

    protected override void Initialize()
    {
        // Overall restart (first run or run after complete completion): reset the starting skill stage and sub-action status, recheck and release the starting skill next time Tick
        _leadDone = false;
        _index = 0;
        _completedLoops = 0;
        _startTicks = Stopwatch.GetTimestamp();
        // Mark "This role is in the UseEQ process", and the child node chain reads a match and it will be judged as ready 02/03
        LeadCastingAvatar.Set(_avatar);
    }

    protected override void Terminate(Status newStatus)
    {
        LeadCastingAvatar.Unset();
    }

    public override async IAsyncEnumerable<Behaviour> Tick()
    {
        // Whether to continue the unfinished sub-action of the previous Tick (the current leaves are all completed in a blocking manner, and this path is reserved for non-blocking leaves)
        var resuming = false;
        if (Status != Status.Running)
        {
            foreach (var child in Children)
            {
                if (child.Status != Status.Invalid)
                    child.Stop(Status.Invalid);
            }
            Initialize();
        }
        else if (CurrentChild is { Status: Status.Running })
        {
            resuming = true;
        }

        if (!resuming)
        {
            if (!_leadDone)
            {
                if (!CastUseEQ())
                {
                    Stop(Status.Failure);
                    yield return this;
                    yield break;
                }
                _leadDone = true;
            }

            if (_times > 0)
            {
                FeedbackMessage = $"No.{Math.Min(_completedLoops + 1, _times)}/{_times}wheel";
            }
            else
            {
                // Time is up: the normal end exit of the window; the timeout is determined at the sub-action boundary and ends after the last action is completed.
                if (Stopwatch.GetTimestamp() - _startTicks > _seconds * Stopwatch.Frequency)
                {
                    Stop(Status.Success);
                    yield return this;
                    yield break;
                }

                FeedbackMessage = $"Remaining{Math.Max(0, _seconds - (Stopwatch.GetTimestamp() - _startTicks) / (double)Stopwatch.Frequency):F1}s";
            }
        }

        // Execute the current sub-action; blocking leaves run synchronously here, and non-blocking leaves may return to Running to continue running.
        var current = Children[_index];
        CurrentChild = current;
        await foreach (var node in current.Tick())
        {
            yield return node;
        }

        if (current.Status == Status.Running)
        {
            Status = Status.Running;
            yield return this;
            yield break;
        }

        // Sub-action Failure is considered skipped, and the window continues to rotate without being terminated.
        // Advance in rotation; Running allows the outer layer to remember the Selector next Tick continuation window.
        _index = (_index + 1) % Children.Count;
        if (_times > 0 && _index == 0)
        {
            // A complete round is completed; when the target number of rounds is reached, it ends normally.
            _completedLoops++;
            if (_completedLoops >= _times)
            {
                Stop(Status.Success);
                yield return this;
                yield break;
            }
        }
        Status = Status.Running;
        yield return this;
    }

    /// <summary>
    /// Unlock the currently running subtree, take <see cref="Composite.CurrentChild"/> as the target, and set it to Invalid after completion.
    /// When interrupting and re-entering, the entire game will be restarted (timer/round reset), and the starting skill will not be released repeatedly due to _leadDone.
    /// </summary>
    public async override IAsyncEnumerable<Behaviour> Handoff()
    {
        if (Status != Status.Running)
            yield break;

        if (CurrentChild is { Status: Status.Running } runner)
        {
            await foreach (var node in runner.Handoff())
                yield return node;
            if (runner.Status == Status.Running)
            {
                // The subtree is still in Handoff → hang up and run
                yield return this;
                yield break;
            }
        }

        Status = Status.Invalid;
        yield return this;
    }
}

/// <summary>
/// If the combat skill is ready, press and hold the position for a long time after starting the hand: E is released once and the sub-action will be looped for the specified seconds when the E is ready, and the overall return will be Failure during the cooling period.
/// Returns Running during the period, returns Success when the time is up.
/// </summary>
public partial class UseSkillIfReadyThenDoActionsByDuration : UseEQThenDoActions
{
    private readonly bool _hold;

    [BlackboardKey(Access = Access.Write)]
    public override BehaviourKeyAccess<Avatar> LeadCastingAvatar { get; set; } = null!;

    private UseSkillIfReadyThenDoActionsByDuration(string name, Avatar avatar, bool hold, double seconds, IEnumerable<Behaviour> children)
        : base(name, avatar, seconds, 0, children)
    {
        _hold = hold;
    }

    protected override bool CastUseEQ()
    {
        var state = _avatar.GetSkillCdState();
        if (state == SkillCdState.Unknown)
        {
            // E The cooldown icon only displays the current character on the field, and the visual judgment takes effect after killing someone (GetSkillCdState already contains OCR functions)
            _avatar.Switch();
            state = _avatar.GetSkillCdState();
        }

        // Only Ready is released, Unknown/Cooldown are considered not ready.
        if (state != SkillCdState.Ready)
        {
            return false;
        }

        _avatar.Switch();
        _avatar.UseSkill(_hold);
        return true;
    }
}

/// <summary>
/// If the combat skill is ready, it will be released according to the number of times after starting: E ​​is released once and the station will be cycled for the specified number of rounds of sub-actions, and the overall return will be Failure during cooling.
/// During the period, it returns Running, and when the round is completed, it returns Success.
/// </summary>
public partial class UseSkillIfReadyThenDoActionsByCount : UseEQThenDoActions
{
    private readonly bool _hold;

    [BlackboardKey(Access = Access.Write)]
    public override BehaviourKeyAccess<Avatar> LeadCastingAvatar { get; set; } = null!;

    private UseSkillIfReadyThenDoActionsByCount(string name, Avatar avatar, bool hold, int times, IEnumerable<Behaviour> children)
        : base(name, avatar, 0, times, children)
    {
        _hold = hold;
    }

    protected override bool CastUseEQ()
    {
        var state = _avatar.GetSkillCdState();
        if (state == SkillCdState.Unknown)
        {
            // E The cooldown icon only displays the current character on the field, and the visual judgment takes effect after killing someone (GetSkillCdState already contains OCR functions)
            _avatar.Switch();
            state = _avatar.GetSkillCdState();
        }

        // Only Ready is released, Unknown/Cooldown are considered not ready.
        if (state != SkillCdState.Ready)
        {
            return false;
        }

        _avatar.Switch();
        _avatar.UseSkill(_hold);
        return true;
    }
}

/// <summary>
/// If the burst is ready, press and hold the field for a long time after taking action: If the Q is ready, release it once and stand on the field for the specified number of seconds. If it is not ready, the overall return will be Failure.
/// Returns Running during the period, returns Success when the time is up.
/// </summary>
public partial class UseBurstIfReadyThenDoActionsByDuration : UseEQThenDoActions
{
    [BlackboardKey(Access = Access.Write)]
    public override BehaviourKeyAccess<Avatar> LeadCastingAvatar { get; set; } = null!;

    private UseBurstIfReadyThenDoActionsByDuration(string name, Avatar avatar, double seconds, IEnumerable<Behaviour> children)
        : base(name, avatar, seconds, 0, children)
    {
    }

    protected override bool CastUseEQ()
    {
        // If not ready, it will directly fail. No interruption or invalid keystrokes will be generated.
        if (!BehaviourHelper.CheckBurstReady(_avatar.Runtime, _avatar, out _))
        {
            return false;
        }

        // First reset the role's readiness cache, and then IsBurstReady will be re-detected.
        _avatar.IsBurstReady = false;

        // TODO: Avatar.UseBurst will still detect the readiness status internally; after it supports trusting the external readiness status,
        // The readiness result of CheckBurstReady can be trusted to skip this recheck.
        _avatar.Switch();
        _avatar.UseBurst();
        return true;
    }
}

/// <summary>
/// If the burst is ready, the player will start and stand for the specified number of times: if Q is ready, release it once and stand for the specified number of sub-action loops. If it is not ready, the overall return will be Failure.
/// During the period, it returns Running, and when the round is completed, it returns Success.
/// </summary>
public partial class UseBurstIfReadyThenDoActionsByCount : UseEQThenDoActions
{
    [BlackboardKey(Access = Access.Write)]
    public override BehaviourKeyAccess<Avatar> LeadCastingAvatar { get; set; } = null!;

    private UseBurstIfReadyThenDoActionsByCount(string name, Avatar avatar, int times, IEnumerable<Behaviour> children)
        : base(name, avatar, 0, times, children)
    {
    }

    protected override bool CastUseEQ()
    {
        // If not ready, it will directly fail. No interruption or invalid keystrokes will be generated.
        if (!BehaviourHelper.CheckBurstReady(_avatar.Runtime, _avatar, out _))
        {
            return false;
        }

        // First reset the role's readiness cache, and then IsBurstReady will be re-detected.
        _avatar.IsBurstReady = false;

        // TODO: Avatar.UseBurst will still detect the readiness status internally; after it supports trusting the external readiness status,
        // The readiness result of CheckBurstReady can be trusted to skip this recheck.
        _avatar.Switch();
        _avatar.UseBurst();
        return true;
    }
}
