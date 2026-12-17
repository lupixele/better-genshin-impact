using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.BgiVision;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.AutoFight.Config;
using BetterGenshinImpact.GameTask.AutoFight.Model;
using BetterGenshinImpact.GameTask.AutoTrackPath;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Common.Exceptions;
using BetterGenshinImpact.GameTask.Common.StateMachine;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Model.GameUI;
using BetterGenshinImpact.GameTask.Runtime;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.Common.Job;

/// <summary>
/// Switch the state machine state of the team role task.
/// </summary>
public enum SwitchCharacterState
{
    Unknown, //No processable interface identified
    MainUi, //Main interface
    PartyConfigUnavailablePrompt, //Prompt interface indicating that team configuration cannot be performed in the current status
    PartyConfigPage, //Team configuration interface
    FilterPanel, //Role filter panel
    SelectElementFilter, //Select element filters
    SelectWeaponFilter, //Select weapon filter
    ConfirmFilterPanel, //Confirm filter panel
    BuildSwitchPlan, //Construct this switching plan
    PrepareNextRole, //Prepare for your next target role
    OpenFilterPanel, //Open filter panel
    FindAndClickAvatar, //Find and click the target avatar
    ReturnMainUi, //Return to main interface
    Completed //Task completed
}

/// <summary>
/// Reorganize the state machine version of the current team character according to the specified slot.
/// </summary>
/// <remarks>
/// The state machine is responsible for interface flow and team business steps. The task entry only initializes the context and waits for the final state.
/// </remarks>
public sealed class SwitchCharacterStateMachineTask : StateMachineBase<SwitchCharacterState, BvPage>
{
    private const double MatchThreshold = 0.7;
    private const string TravelerAliasName = "traveler";
    private const string PlayerBoyName = "null";
    private const string PlayerGirlName = "fluorescent";
    private const string SwordWeaponType = "one handed sword";
    private const int EmptyCardDetectionRetryCount = 3;
    private const int MaxRoleSwitchAttempts = 3;
    private const int RemoveConfirmationTimeoutMilliseconds = 3000;
    private const int FriendshipSortSearchAttemptCount = 3;
    private static readonly Rect CharacterGridRoi1080 = new(24, 86, 766, 743);
    private static readonly Rect SortTypeRoi1080 = new(116, 29, 245, 38);
    private static readonly Rect SortOptionsRoi1080 = new(111, 80, 241, 372);

    private readonly ILogger<SwitchCharacterStateMachineTask> _logger = App.GetLogger<SwitchCharacterStateMachineTask>();

    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Configure root
    /// </summary>
    private readonly AllConfig _config;

    /// <summary>
    /// Return to main interface subtask
    /// </summary>
    private readonly ReturnMainUiTask _returnMainUiTask;

    /// <summary>
    /// Snapshot of asset scaling during construction
    /// </summary>
    private readonly double _assetScale;

    private SwitchCharacterState _workflowState;
    private AvatarGridIconRecognizer? _recognizer;
    private List<TargetRole> _targetRoles = [];
    private List<TargetRole> _requestedTargetRoles = [];
    private TargetRole? _currentRole;
    private bool _clearCombatScenesAfterReturn;
    private List<TeamSlotSnapshot> _currentTeamSlots = [];
    private bool _teamSnapshotDirty = true;
    private bool _needsFinalVerification;
    private Dictionary<int, int> _roleSwitchAttempts = [];
    private int _expectedTeamCount;
    private int? _rebuildStartSlot;
    private Queue<TargetRole> _rebuildRoles = [];
    private bool _isRebuildClearing;
    private bool _prepareSuffixRebuildAfterRemoval;
    private bool _isAppendingRole;
    private int _playerIndex;
    private int _multiGamePlayerCount = 1;
    private int _maxControlAvatarCount = 4;
    private Dictionary<int, int> _logicalToPhysicalSlot = Enumerable.Range(1, 4).ToDictionary(slot => slot);
    private bool _usePhysicalSlots = true;
    private string? _pendingFilterElementType;
    private string? _pendingFilterWeaponType;

    /// <summary>
    /// State machine log object.
    /// </summary>
    protected override ILogger Logger => _logger;

    private sealed record TargetRole(
        int Slot,
        string Name,
        string[] CandidateNames,
        string[] ConflictNames,
        bool SkipElementFilter,
        string? ForcedWeaponType,
        bool UseFriendshipSort)
    {
        /// <summary>
        /// The preferred actual role name for reading role configuration.
        /// </summary>
        public string PrimaryCandidateName => CandidateNames[0];

        /// <summary>
        /// Determine whether the recognized character name meets the current goal.
        /// </summary>
        /// <param name="characterName">The recognized character name. </param>
        /// <returns>Returns true when the character name belongs to the current target candidate. </returns>
        public bool Matches(string? characterName)
        {
            return characterName != null && CandidateNames.Contains(characterName, StringComparer.Ordinal);
        }
    }

    private sealed record TeamSlotSnapshot(int Slot, string? Name);

    private AvatarGridIconRecognizer Recognizer =>
        _recognizer ?? throw new InvalidOperationException("Switch character: avatar recognizer not initialized");

    /// <summary>
    /// Initialize the state machine version of the role switching task.
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    /// <param name="config">Configure root </param>
    public SwitchCharacterStateMachineTask(GameRuntime runtime, AllConfig config) : base(runtime)
    {
        _runtime = runtime;
        _config = config;
        _returnMainUiTask = new ReturnMainUiTask(runtime);
        _assetScale = runtime.SystemInfo.AssetScale;
        RegisterStateMethodsByAttribute();
        RegisterStateTransitions(
            (SwitchCharacterState.Unknown, [
                SwitchCharacterState.MainUi,
                SwitchCharacterState.PartyConfigUnavailablePrompt,
                SwitchCharacterState.PartyConfigPage,
                SwitchCharacterState.BuildSwitchPlan
            ]),
            (SwitchCharacterState.MainUi, [
                SwitchCharacterState.PartyConfigUnavailablePrompt,
                SwitchCharacterState.PartyConfigPage
            ]),
            (SwitchCharacterState.PartyConfigUnavailablePrompt, [
                SwitchCharacterState.MainUi,
                SwitchCharacterState.PartyConfigPage
            ]),
            (SwitchCharacterState.PartyConfigPage, [
                SwitchCharacterState.BuildSwitchPlan,
                SwitchCharacterState.PrepareNextRole
            ]),
            (SwitchCharacterState.BuildSwitchPlan, [
                SwitchCharacterState.PrepareNextRole,
                SwitchCharacterState.ReturnMainUi
            ]),
            (SwitchCharacterState.PrepareNextRole, [
                SwitchCharacterState.OpenFilterPanel,
                SwitchCharacterState.ReturnMainUi
            ]),
            (SwitchCharacterState.OpenFilterPanel, [
                SwitchCharacterState.ReturnMainUi,
                SwitchCharacterState.FilterPanel,
                SwitchCharacterState.PrepareNextRole
            ]),
            (SwitchCharacterState.FilterPanel, [
                SwitchCharacterState.ReturnMainUi,
                SwitchCharacterState.SelectElementFilter,
                SwitchCharacterState.SelectWeaponFilter,
                SwitchCharacterState.PrepareNextRole
            ]),
            (SwitchCharacterState.SelectElementFilter, [
                SwitchCharacterState.ReturnMainUi,
                SwitchCharacterState.SelectWeaponFilter
            ]),
            (SwitchCharacterState.SelectWeaponFilter, [
                SwitchCharacterState.ReturnMainUi,
                SwitchCharacterState.ConfirmFilterPanel
            ]),
            (SwitchCharacterState.ConfirmFilterPanel, [
                SwitchCharacterState.ReturnMainUi,
                SwitchCharacterState.FindAndClickAvatar
            ]),
            (SwitchCharacterState.FindAndClickAvatar, [
                SwitchCharacterState.PrepareNextRole
            ]),
            (SwitchCharacterState.ReturnMainUi, [
                SwitchCharacterState.Completed
            ])
        );
    }

    /// <summary>
    /// Switch current team roles by slot.
    /// </summary>
    /// <param name="slot1">1 slot character name. </param>
    /// The name of the character in slot <param name="slot2">2. </param>
    /// The name of the character in slot <param name="slot3">3. </param>
    /// The name of the character in slot <param name="slot4">4. </param>
    /// <param name="usePhysicalSlots"> Whether to interpret slot1-slot4 as the team’s physical slots; if false, interpret them in the order of the characters controllable by the current player. </param>
    /// <param name="ct">Cancel token. </param>
    /// <returns>Complete saving and returning to the main interface returns true; parameters are invalid, the target role is not found or the process fails and returns false. </returns>
    /// <remarks>
    /// When usePhysicalSlots is true, slot1-slot4 represent the physical slots in the team;
    /// When false, slot1-slot4 represents the 1-4 controllable characters of the current player. An empty string or blank string means skipping the corresponding slot.
    /// When 2 people are online, 1P can operate slots 1 and 2, and 2P can operate slots 3 and 4;
    /// When 3 people are online, 1P can operate slots 1 and 2, 2P can operate slot 3, and 3P can operate slot 4;
    /// When 4 people are online, each player can operate the slot with the same player number. Slot parameters that are inoperable by the current player will be ignored.
    /// </remarks>
    public async Task<bool> Start(
        string slot1,
        string slot2,
        string slot3,
        string slot4,
        bool usePhysicalSlots,
        CancellationToken ct)
    {
        Initialize(ct, SwitchCharacterState.Unknown);
        var page = new BvPage(_runtime, ct);
        string[] slots = [slot1, slot2, slot3, slot4];

        var roles = ParseRoles(slots);
        if (roles.Count == 0 || HasConflictingRoleTargets(roles))
        {
            throw new PartySetupFailedException("Switch roles: No role assigned or the same actual role is assigned to multiple slots");
        }

        ResetWorkflow(roles, usePhysicalSlots);
        using var recognizer = new AvatarGridIconRecognizer();
        _recognizer = recognizer;

        try
        {
            await RunStateMachineUntil(page, SwitchCharacterState.Completed);
            return true;
        }
        finally
        {
            _recognizer = null;
        }
    }

    /// <summary>
    /// Reset the workflow context for this run.
    /// </summary>
    /// <param name="roles">The parsed target character. </param>
    /// <param name="usePhysicalSlots">Whether to use the team’s physical slot to interpret the target. </param>
    private void ResetWorkflow(IReadOnlyList<TargetRole> roles, bool usePhysicalSlots)
    {
        _workflowState = SwitchCharacterState.BuildSwitchPlan;
        _targetRoles = roles.ToList();
        _requestedTargetRoles = [];
        _currentRole = null;
        _clearCombatScenesAfterReturn = false;
        _currentTeamSlots = [];
        _teamSnapshotDirty = true;
        _needsFinalVerification = false;
        _roleSwitchAttempts = [];
        _expectedTeamCount = 0;
        _rebuildStartSlot = null;
        _rebuildRoles = [];
        _isRebuildClearing = false;
        _prepareSuffixRebuildAfterRemoval = false;
        _isAppendingRole = false;
        _playerIndex = 0;
        _multiGamePlayerCount = 1;
        _maxControlAvatarCount = 4;
        _logicalToPhysicalSlot = Enumerable.Range(1, 4).ToDictionary(slot => slot);
        _usePhysicalSlots = usePhysicalSlots;
        _pendingFilterElementType = null;
        _pendingFilterWeaponType = null;
    }

    /// <summary>
    /// Set the current role to be processed and initialize the filtering conditions.
    /// </summary>
    /// <param name="role">Pending roles. </param>
    private void SetCurrentRole(TargetRole role)
    {
        _currentRole = role;
        SetCurrentRoleFilter(role);
    }

    /// <summary>
    /// Set the required filters for the current role.
    /// </summary>
    /// <param name="role">Pending roles. </param>
    private void SetCurrentRoleFilter(TargetRole role)
    {
        _pendingFilterElementType = role.SkipElementFilter ? null : Recognizer.GetElementType(role.PrimaryCandidateName);
        _pendingFilterWeaponType = role.ForcedWeaponType ?? Recognizer.GetWeaponType(role.PrimaryCandidateName);
        _logger.LogDebug("Switch character: {Slot}. {Name}, Weapon: {Weapon}, Element filter: {ElementFilter}",
            role.Slot,
            role.Name,
            _pendingFilterWeaponType,
            _pendingFilterElementType ?? "jump over");
    }

    #region 状态检测器

    /// <summary>
    /// Detect build switch plan status.
    /// </summary>
    /// <param name="capture">Current screenshot. </param>
    /// <returns>Return true when waiting to build the plan in the team configuration page. </returns>
    [StateDetector(SwitchCharacterState.BuildSwitchPlan, Order = 11)]
    private bool DetectBuildSwitchPlan(ImageRegion capture)
    {
        return _workflowState == SwitchCharacterState.BuildSwitchPlan && IsPartyConfigPage(capture);
    }

    /// <summary>
    /// Detect preparation target character status.
    /// </summary>
    /// <param name="capture">Current screenshot. </param>
    /// <returns>Return true when waiting to prepare the target character in the team configuration page. </returns>
    [StateDetector(SwitchCharacterState.PrepareNextRole, Order = 13)]
    private bool DetectPrepareNextRole(ImageRegion capture)
    {
        return _workflowState == SwitchCharacterState.PrepareNextRole && IsPartyConfigPage(capture);
    }

    /// <summary>
    /// Detects the status of the open filter panel.
    /// </summary>
    /// <param name="capture">Current screenshot. </param>
    /// <returns> Returns true when waiting to open the filter panel in the role list. </returns>
    [StateDetector(SwitchCharacterState.OpenFilterPanel, Order = 14)]
    private bool DetectOpenFilterPanel(ImageRegion capture)
    {
        return _workflowState == SwitchCharacterState.OpenFilterPanel && IsCharacterList(capture);
    }

    /// <summary>
    /// Check the avatar search status.
    /// </summary>
    /// <param name="capture">Current screenshot. </param>
    /// <returns> Returns true when waiting to find the avatar in the character list. </returns>
    [StateDetector(SwitchCharacterState.FindAndClickAvatar, Order = 15)]
    private bool DetectFindAndClickAvatar(ImageRegion capture)
    {
        return _workflowState == SwitchCharacterState.FindAndClickAvatar
               && IsCharacterList(capture)
               && !IsFilterPanel(capture);
    }

    /// <summary>
    /// Detection returns to the main interface state.
    /// </summary>
    /// <param name="capture">Current screenshot. </param>
    /// <returns>Return true when the current workflow needs to return to the main interface. </returns>
    [StateDetector(SwitchCharacterState.ReturnMainUi, Order = 21)]
    private bool DetectReturnMainUi(ImageRegion capture)
    {
        return _workflowState == SwitchCharacterState.ReturnMainUi
               && (IsCharacterList(capture) || IsFilterPanel(capture) || IsPartyConfigPage(capture) || Bv.IsInMainUi(capture));
    }

    /// <summary>
    /// Detect element filter item selection status.
    /// </summary>
    /// <param name="capture">Current screenshot. </param>
    /// <returns> Returns true when waiting for element filter items to be selected in the filter panel. </returns>
    [StateDetector(SwitchCharacterState.SelectElementFilter, Order = 22)]
    private bool DetectSelectElementFilter(ImageRegion capture)
    {
        return _workflowState == SwitchCharacterState.SelectElementFilter && IsFilterPanel(capture);
    }

    /// <summary>
    /// Check the weapon filter selection status.
    /// </summary>
    /// <param name="capture">Current screenshot. </param>
    /// <returns>Return true when waiting to select a weapon filter item in the filter panel. </returns>
    [StateDetector(SwitchCharacterState.SelectWeaponFilter, Order = 23)]
    private bool DetectSelectWeaponFilter(ImageRegion capture)
    {
        return _workflowState == SwitchCharacterState.SelectWeaponFilter && IsFilterPanel(capture);
    }

    /// <summary>
    /// Check the confirmation filter panel status.
    /// </summary>
    /// <param name="capture">Current screenshot. </param>
    /// <returns>Returns true when the weapon filter label has appeared, the filter panel is being confirmed, or the panel has not been closed after confirmation. </returns>
    [StateDetector(SwitchCharacterState.ConfirmFilterPanel, Order = 24)]
    private bool DetectConfirmFilterPanel(ImageRegion capture)
    {
        return (_workflowState == SwitchCharacterState.ConfirmFilterPanel
                || (CurrentState == SwitchCharacterState.ConfirmFilterPanel
                    && _workflowState == SwitchCharacterState.FindAndClickAvatar))
               && IsFilterPanel(capture);
    }

    /// <summary>
    /// Detect filter panel.
    /// </summary>
    /// <param name="capture">Current screenshot. </param>
    /// <returns>The confirmation filter button is recognized and returns true. </returns>
    [StateDetector(SwitchCharacterState.FilterPanel, Order = 30)]
    private bool DetectFilterPanel(ImageRegion capture)
    {
        return IsFilterPanel(capture);
    }

    /// <summary>
    /// It is detected that the team configuration prompt cannot be performed.
    /// </summary>
    /// <param name="capture">Current screenshot. </param>
    /// <returns>Return true if the prompt text is recognized. </returns>
    [StateDetector(SwitchCharacterState.PartyConfigUnavailablePrompt, Order = 50)]
    private bool DetectPartyConfigUnavailablePrompt(ImageRegion capture)
    {
        return ContainsText(capture, "Team configuration is not possible in the current state", Rect1080(806, 198, 314, 37));
    }

    /// <summary>
    /// Detection team configuration interface.
    /// </summary>
    /// <param name="capture">Current screenshot. </param>
    /// <returns>Return true when the team configuration title is recognized. </returns>
    [StateDetector(SwitchCharacterState.PartyConfigPage, Order = 60)]
    private bool DetectPartyConfigPage(ImageRegion capture)
    {
        return IsPartyConfigPage(capture);
    }

    /// <summary>
    /// Check task completion status.
    /// </summary>
    /// <param name="capture">Current screenshot. </param>
    /// <returns>Returns true when the workflow has been completed and is in the main interface. </returns>
    [StateDetector(SwitchCharacterState.Completed, Order = 80)]
    private bool DetectCompleted(ImageRegion capture)
    {
        return _workflowState == SwitchCharacterState.Completed && Bv.IsInMainUi(capture);
    }

    /// <summary>
    /// Check the main interface.
    /// </summary>
    /// <param name="capture">Current screenshot. </param>
    /// <returns> Returns true in the main interface. </returns>
    [StateDetector(SwitchCharacterState.MainUi, Order = 90)]
    private bool DetectMainUi(ImageRegion capture)
    {
        return Bv.IsInMainUi(capture);
    }

    /// <summary>
    /// Determine whether the screenshot is a character list.
    /// </summary>
    /// <param name="capture">Current screenshot. </param>
    /// <returns>Return true when the element resonance text is recognized. </returns>
    private bool IsCharacterList(ImageRegion capture)
    {
        return ContainsText(capture, "Elemental resonance", Rect1080(1655, 32, 106, 30));
    }

    /// <summary>
    /// Determine whether the screenshot is a filter panel.
    /// </summary>
    /// <param name="capture">Current screenshot. </param>
    /// <returns>The confirmation filter button is recognized and returns true. </returns>
    private bool IsFilterPanel(ImageRegion capture)
    {
        return ContainsText(capture, "Confirm filter", Rect1080(360, 999, 128, 40));
    }

    /// <summary>
    /// Determine whether the screenshot is the team configuration interface.
    /// </summary>
    /// <param name="capture">Current screenshot. </param>
    /// <returns>Return true when the team configuration title is recognized. </returns>
    private bool IsPartyConfigPage(ImageRegion capture)
    {
        return ContainsText(capture, "Team configuration", Rect1080(119, 30, 108, 37));
    }

    #endregion

    #region 状态处理器

    /// <summary>
    /// Handling unrecognized interfaces.
    /// </summary>
    /// <param name="page">Page operation object. </param>
    /// <returns> Return to the main interface and wait for status detection. </returns>
    [StateHandler(SwitchCharacterState.Unknown, RetryTimes = 3, RetryInterval = 500, TransitionTimeout = 6000)]
    private async Task<StateHandlerResult> HandleUnknownState(BvPage page)
    {
        _logger.LogWarning("Switch roles: The current interface is not recognized, try to return to the main interface");
        await _returnMainUiTask.Start(_ct);
        return StateHandlerResult.Success;
    }

    /// <summary>
    /// Handle the main interface.
    /// </summary>
    /// <param name="page">Page operation object. </param>
    /// <returns>Triggers opening of team configuration and returns Success. </returns>
    [StateHandler(SwitchCharacterState.MainUi, RetryTimeout = 15000, RetryInterval = 500, TransitionTimeout = 7000)]
    private async Task<StateHandlerResult> HandleMainUi(BvPage page)
    {
        await DetectPlayerIndexAndOpenPartyConfig(_ct);
        return StateHandlerResult.Success;
    }

    /// <summary>
    /// Handle the prompt that team configuration cannot be performed.
    /// </summary>
    /// <param name="page">Page operation object. </param>
    /// <returns>Return Success after teleporting to the Seven Heavens Statue. </returns>
    [StateHandler(SwitchCharacterState.PartyConfigUnavailablePrompt, RetryTimes = 2, TransitionTimeout = 30000)]
    private async Task<StateHandlerResult> HandlePartyConfigUnavailablePrompt(BvPage page)
    {
        _logger.LogWarning("Switch roles: Team configuration is not possible in the current state. Try again after teleporting to the Seven Heavens Statue.");
        await Pluggable.Get<ITpTaskFactory>().Create(_runtime, _config, _ct).TpToStatueOfTheSeven();
        return StateHandlerResult.Success;
    }

    /// <summary>
    /// Handle team configuration interface.
    /// </summary>
    /// <param name="page">Page operation object. </param>
    /// <returns>Return to Success directly after recognizing the team configuration interface, and build a switching plan from the subsequent status. </returns>
    [StateHandler(SwitchCharacterState.PartyConfigPage, RetryTimeout = 10000, RetryInterval = 500, TransitionTimeout = 6000)]
    private Task<StateHandlerResult> HandlePartyConfigPage(BvPage page)
    {
        return Task.FromResult(StateHandlerResult.Success);
    }

    /// <summary>
    /// Construct a plan for this switchover.
    /// </summary>
    /// <param name="page">Page operation object. </param>
    /// <returns>The plan construction is completed and returns Success. </returns>
    [StateHandler(SwitchCharacterState.BuildSwitchPlan, RetryTimeout = 12000, RetryInterval = 300, TransitionTimeout = 3000)]
    private async Task<StateHandlerResult> HandleBuildSwitchPlan(BvPage page)
    {
        if (_playerIndex == 0)
        {
            _logger.LogInformation("Switching roles: The number of people online and player numbers have not yet been identified. Return to the main interface to complete the identification first.");
            await _returnMainUiTask.Start(_ct);
            await DetectPlayerIndexAndOpenPartyConfig(_ct);
            return StateHandlerResult.Wait;
        }

        ConfigureOperableSlots();
        AdjustTargetsToOperableSlots();
        if (_targetRoles.Count == 0)
        {
            _logger.LogInformation("Switch roles: There is no online slot in the incoming target that the current account can operate, and the mission ends.");
            _workflowState = SwitchCharacterState.ReturnMainUi;
            return StateHandlerResult.Success;
        }

        _requestedTargetRoles = _targetRoles.ToList();
        _currentTeamSlots = await RecognizeTeamSlotsFromCharacterList(Recognizer, _maxControlAvatarCount, _ct);
        _expectedTeamCount = _currentTeamSlots.Count;
        _teamSnapshotDirty = false;
        _targetRoles = BuildDesiredTeamRoles(_targetRoles, _currentTeamSlots);
        var rolesToSelect = GetRolesToSelect(_targetRoles, _currentTeamSlots);
        if (rolesToSelect.Count == 0)
        {
            _logger.LogInformation("Switch characters: The target character is already in the specified slot");
            _clearCombatScenesAfterReturn = false;
            _workflowState = SwitchCharacterState.ReturnMainUi;
            return StateHandlerResult.Success;
        }

        _logger.LogInformation("Switch roles: Select plan {Plan}",
            string.Join(",", rolesToSelect.Select(role => $"{role.Slot}.{role.Name}")));

        _workflowState = SwitchCharacterState.PrepareNextRole;
        return StateHandlerResult.Success;
    }

    /// <summary>
    /// Prepare for your next target role.
    /// </summary>
    /// <param name="page">Page operation object. </param>
    /// <returns>Enter the replacement or screening process when there are unfinished goals; return to the main interface when all are completed. </returns>
    [StateHandler(SwitchCharacterState.PrepareNextRole, RetryTimeout = 12000, RetryInterval = 300, TransitionTimeout = 3000)]
    private async Task<StateHandlerResult> HandlePrepareNextRole(BvPage page)
    {
        if (_teamSnapshotDirty)
        {
            _currentTeamSlots = await RecognizeTeamSlotsFromCharacterList(Recognizer, _expectedTeamCount, _ct);
            _teamSnapshotDirty = false;
            if (_needsFinalVerification)
            {
                _logger.LogInformation("Switching roles: The final team identification has been completed. Continue to verify the target slot according to the actual team.");
                _needsFinalVerification = false;
            }
        }

        if (_prepareSuffixRebuildAfterRemoval)
        {
            var firstMismatchSlot = FindFirstMismatchSlot(_targetRoles, _currentTeamSlots);
            if (firstMismatchSlot == null)
            {
                throw new PartySetupFailedException("Switching characters: After replacing the misplaced character, it is impossible to determine the slot that needs to be filled.");
            }

            StartSuffixRebuild(firstMismatchSlot.Value);
            _prepareSuffixRebuildAfterRemoval = false;
        }

        if (_rebuildStartSlot is int rebuildStartSlot)
        {
            var minimumRetainedCount = Math.Max(1, rebuildStartSlot - 1);
            if (_isRebuildClearing && _currentTeamSlots.Count > minimumRetainedCount)
            {
                ClickFixedTeamSlot(rebuildStartSlot);
                await _runtime.Delay(500, _ct);
                if (!TryClickText(page, "Substitute", Rect1080(382, 994, 87, 51)))
                {
                    throw new PartySetupFailedException($"Switch roles: No substitution button found for position {rebuildStartSlot}");
                }

                await WaitForRoleRemoved(rebuildStartSlot, _ct);
                _expectedTeamCount--;
                _teamSnapshotDirty = true;
                return StateHandlerResult.Wait;
            }

            _isRebuildClearing = false;

            if (_rebuildRoles.Count > 0)
            {
                var refillRole = _rebuildRoles.Peek();
                if (_roleSwitchAttempts.GetValueOrDefault(refillRole.Slot) >= MaxRoleSwitchAttempts)
                {
                    throw new PartySetupFailedException(
                        $"Switch roles: Position {refillRole.Slot} failed to make up for {MaxRoleSwitchAttempts} times in a row {refillRole.Name}");
                }

                SetCurrentRole(refillRole);
                _isAppendingRole = refillRole.Slot > _currentTeamSlots.Count;
                ClickFixedTeamSlot(refillRole.Slot);
                _workflowState = SwitchCharacterState.OpenFilterPanel;
                return StateHandlerResult.Success;
            }

            _rebuildStartSlot = null;
        }

        if (_currentRole == null)
        {
            var currentNameBySlot = _currentTeamSlots.ToDictionary(slot => slot.Slot, slot => slot.Name);
            var nextRole = _requestedTargetRoles
                .OrderBy(role => role.Slot)
                .FirstOrDefault(role =>
                    !currentNameBySlot.TryGetValue(role.Slot, out var currentName) || !role.Matches(currentName))
                ?? _targetRoles
                .OrderBy(role => role.Slot)
                .FirstOrDefault(role =>
                    !currentNameBySlot.TryGetValue(role.Slot, out var currentName) || !role.Matches(currentName));
            if (nextRole != null)
            {
                if (_roleSwitchAttempts.GetValueOrDefault(nextRole.Slot) >= MaxRoleSwitchAttempts)
                {
                    throw new PartySetupFailedException(
                        $"Switching roles: Position {nextRole.Slot} failed to switch to {nextRole.Name} for {MaxRoleSwitchAttempts} times in a row");
                }

                SetCurrentRole(nextRole);
            }
        }

        if (_currentRole == null)
        {
            if (_needsFinalVerification)
            {
                _logger.LogDebug("Switch roles: All goals have been submitted, and unified identification and verification of the actual team has begun.");
                _teamSnapshotDirty = true;
                return StateHandlerResult.Wait;
            }

            _workflowState = SwitchCharacterState.ReturnMainUi;
            return StateHandlerResult.Success;
        }

        var misplaced = _currentTeamSlots.FirstOrDefault(slot => slot.Slot != _currentRole.Slot && _currentRole.Matches(slot.Name));
        if (misplaced != null)
        {
            if (_currentTeamSlots.Count == 1)
            {
                _logger.LogInformation("Switch roles: There is only one character left in the team, keep that role and rebuild the team by replacing it starting from position 1");
                StartSuffixRebuild(1);
                _currentRole = null;
                return StateHandlerResult.Wait;
            }

            ClickFixedTeamSlot(misplaced.Slot);
            await _runtime.Delay(500, _ct);
            if (!TryClickText(page, "Substitute", Rect1080(382, 994, 87, 51)))
            {
                throw new PartySetupFailedException($"Switch roles: No substitution button found for position {misplaced.Slot}");
            }

            await WaitForRoleRemoved(misplaced.Slot, _ct);
            _expectedTeamCount--;
            _teamSnapshotDirty = true;
            _prepareSuffixRebuildAfterRemoval = true;
            _currentRole = null;
            return StateHandlerResult.Wait;
        }

        EnsureSlotIsOperable(_currentRole.Slot);
        ClickFixedTeamSlot(_currentRole.Slot);
        _workflowState = SwitchCharacterState.OpenFilterPanel;
        return StateHandlerResult.Success;
    }

    /// <summary>
    /// Open the filter panel.
    /// </summary>
    /// <param name="page">Page operation object. </param>
    /// <returns>Click the filter entry and return Success. </returns>
    [StateHandler(SwitchCharacterState.OpenFilterPanel, RetryTimeout = 9000, RetryInterval = 300, TransitionTimeout = 4000)]
    private Task<StateHandlerResult> HandleOpenFilterPanel(BvPage page)
    {
        _runtime.GameRegion1080PPosClick(66, 46);
        return Task.FromResult(StateHandlerResult.Success);
    }

    /// <summary>
    /// Working with filter panels.
    /// </summary>
    /// <param name="page">Page operation object. </param>
    /// <returns>Enter the element or weapon screening state according to the current character screening requirements. </returns>
    [StateHandler(SwitchCharacterState.FilterPanel, RetryTimeout = 12000, RetryInterval = 300, TransitionTimeout = 6000)]
    private Task<StateHandlerResult> HandleFilterPanel(BvPage page)
    {
        if (string.IsNullOrWhiteSpace(_pendingFilterWeaponType))
        {
            throw new PartySetupFailedException("Switching characters: The filter panel is missing weapon filter items");
        }

        _workflowState = string.IsNullOrWhiteSpace(_pendingFilterElementType)
            ? SwitchCharacterState.SelectWeaponFilter
            : SwitchCharacterState.SelectElementFilter;
        return Task.FromResult(StateHandlerResult.Success);
    }

    /// <summary>
    /// Select element filters.
    /// </summary>
    /// <param name="page">Page operation object. </param>
    /// <returns>Click the element option to enter the weapon filter; return to Retry when the option cannot be found. </returns>
    [StateHandler(SwitchCharacterState.SelectElementFilter, RetryTimeout = 12000, RetryInterval = 300, TransitionTimeout = 3000)]
    private Task<StateHandlerResult> HandleSelectElementFilter(BvPage page)
    {
        if (string.IsNullOrWhiteSpace(_pendingFilterElementType))
        {
            _workflowState = SwitchCharacterState.SelectWeaponFilter;
            return Task.FromResult(StateHandlerResult.Success);
        }

        if (!TryClickText(page, _pendingFilterElementType, GetElementFilterOptionsRoi()))
        {
            // Click the scroll bar to scroll the filtering interface to the top, solving the problem that the program cannot recognize the filtering control after the user drags the filtering interface.
            if (CurrentStateRetryCount == 0)
            { 
                _runtime.GameRegion1080PPosClick(796, 125);
            }
            _logger.LogWarning("Switch roles: Element filter item not found {Text}", _pendingFilterElementType);
            return Task.FromResult(StateHandlerResult.Retry);
        }

        _workflowState = SwitchCharacterState.SelectWeaponFilter;
        return Task.FromResult(StateHandlerResult.Success);
    }

    /// <summary>
    /// Select a weapon filter.
    /// </summary>
    /// <param name="page">Page operation object. </param>
    /// <returns>Click on the weapon option to enter the confirmation filter; return to Retry when the option cannot be found. </returns>
    [StateHandler(SwitchCharacterState.SelectWeaponFilter, RetryTimeout = 12000, RetryInterval = 300, TransitionTimeout = 3000)]
    private Task<StateHandlerResult> HandleSelectWeaponFilter(BvPage page)
    {
        _workflowState = SwitchCharacterState.SelectWeaponFilter;
        if (string.IsNullOrWhiteSpace(_pendingFilterWeaponType))
        {
            throw new PartySetupFailedException("Switching characters: The filter panel is missing weapon filter items");
        }

        if (!TryClickText(page, _pendingFilterWeaponType, GetWeaponFilterOptionsRoi()))
        {
            // Click the scroll bar to scroll the filtering interface to the top, solving the problem that the program cannot recognize the filtering control after the user drags the filtering interface.
            if (CurrentStateRetryCount == 0)
            { 
                _runtime.GameRegion1080PPosClick(796, 125);
            }
            _logger.LogWarning("Switch character: No weapon filter found {Text}", _pendingFilterWeaponType);
            return Task.FromResult(StateHandlerResult.Retry);
        }

        _workflowState = SwitchCharacterState.ConfirmFilterPanel;
        return Task.FromResult(StateHandlerResult.Success);
    }

    /// <summary>
    /// Confirm the filter panel.
    /// </summary>
    /// <param name="page">Page operation object. </param>
    /// <returns>Click to confirm the filter and return Success; when the button cannot be found, it returns Retry. </returns>
    [StateHandler(SwitchCharacterState.ConfirmFilterPanel, RetryTimeout = 12000, RetryInterval = 300, TransitionTimeout = 6000)]
    private Task<StateHandlerResult> HandleConfirmFilterPanel(BvPage page)
    {
        _workflowState = SwitchCharacterState.ConfirmFilterPanel;
        if (!TryClickText(page, "Confirm filter", Rect1080(360, 999, 128, 40)))
        {
            _logger.LogWarning("Switch roles: Confirm filter button not found");
            return Task.FromResult(StateHandlerResult.Retry);
        }

        _pendingFilterElementType = null;
        _pendingFilterWeaponType = null;
        _workflowState = SwitchCharacterState.FindAndClickAvatar;
        return Task.FromResult(StateHandlerResult.Success);
    }

    /// <summary>
    /// Find and click on the current character's avatar.
    /// </summary>
    /// <param name="page">Page operation object. </param>
    /// <returns>After the avatar search and submission is completed, it enters the state of preparing for the next target character. </returns>
    [StateHandler(SwitchCharacterState.FindAndClickAvatar, RetryTimeout = 12000, RetryInterval = 300, TransitionTimeout = 3000)]
    private async Task<StateHandlerResult> HandleFindAndClickAvatar(BvPage page)
    {
        if (_currentRole == null)
        {
            throw new PartySetupFailedException("Switch roles: The current role status is empty");
        }

        var avatarFound = false;
        if (_currentRole.UseFriendshipSort)
        {
            await EnsureFriendshipSort(page);
            for (var attempt = 1; attempt <= FriendshipSortSearchAttemptCount; attempt++)
            {
                ClickSortDirectionButton();
                if (await FindAndClickAvatar(_currentRole, Recognizer, _ct))
                {
                    avatarFound = true;
                    break;
                }

                _logger.LogDebug(
                    "切换角色：好感排序第 {Attempt}/{AttemptCount} 次未找到 {Name}",
                    attempt,
                    FriendshipSortSearchAttemptCount,
                    _currentRole.Name);
            }
        }
        else
        {
            avatarFound = await FindAndClickAvatar(_currentRole, Recognizer, _ct);
        }

        if (!avatarFound)
        {
            throw new PartySetupFailedException($"Switch roles: Target role not found {_currentRole.Name}");
        }

        if (!TryClickAnyText(page, ["replace", "join in"], Rect1080(382, 994, 87, 51)))
        {
            _logger.LogWarning("Switch roles: 'Change' or 'Join' buttons not recognized");
            return StateHandlerResult.Retry;
        }

        if (_isAppendingRole)
        {
            _currentTeamSlots.Add(new TeamSlotSnapshot(_currentRole.Slot, _currentRole.PrimaryCandidateName));
            _currentTeamSlots = _currentTeamSlots.OrderBy(slot => slot.Slot).ToList();
            _expectedTeamCount++;
        }
        else
        {
            _currentTeamSlots = _currentTeamSlots
                .Select(slot => slot.Slot == _currentRole.Slot
                    ? slot with { Name = _currentRole.PrimaryCandidateName }
                    : slot)
                .ToList();
        }

        if (_rebuildStartSlot != null &&
            _rebuildRoles.Count > 0 &&
            _rebuildRoles.Peek().Slot == _currentRole.Slot)
        {
            _rebuildRoles.Dequeue();
            if (_rebuildRoles.Count == 0)
            {
                _rebuildStartSlot = null;
            }
        }

        _roleSwitchAttempts[_currentRole.Slot] = _roleSwitchAttempts.GetValueOrDefault(_currentRole.Slot) + 1;
        _needsFinalVerification = true;
        _logger.LogInformation("Switch roles: Submitted {Name} to {Slot}", _currentRole.Name, _currentRole.Slot);
        _clearCombatScenesAfterReturn = true;
        _currentRole = null;
        _isAppendingRole = false;
        _workflowState = SwitchCharacterState.PrepareNextRole;
        return StateHandlerResult.Success;
    }

    /// <summary>
    /// Return to the main interface and end the workflow.
    /// </summary>
    /// <param name="page">Page operation object. </param>
    /// <returns> Return to the main interface and enter the completion state. </returns>
    [StateHandler(SwitchCharacterState.ReturnMainUi, RetryTimeout = 15000, RetryInterval = 500, TransitionTimeout = 7000)]
    private async Task<StateHandlerResult> HandleReturnMainUi(BvPage page)
    {
        await _returnMainUiTask.Start(_ct);
        if (_clearCombatScenesAfterReturn)
        {
            RunnerContext.Instance.ClearCombatScenes();
        }

        _workflowState = SwitchCharacterState.Completed;
        return StateHandlerResult.Success;
    }

    #endregion

    /// <summary>
    /// Parses four slot parameters, skips empty string slots and converts character names.
    /// </summary>
    /// <param name="slots">1-4 slot character names. </param>
    /// <returns>Target slot character list. </returns>
    private static List<TargetRole> ParseRoles(IReadOnlyList<string> slots)
    {
        List<TargetRole> roles = [];
        for (int i = 0; i < slots.Count; i++)
        {
            var name = slots[i].Trim();
            if (string.IsNullOrEmpty(name))
            {
                continue;
            }

            roles.Add(CreateTargetRole(i + 1, name));
        }

        return roles;
    }

    /// <summary>
    /// Creates a target role definition based on the input name.
    /// </summary>
    /// <param name="slot">Target slot. </param>
    /// <param name="name">Enter the character name or alias. </param>
    /// <returns>Target role definition. </returns>
    private static TargetRole CreateTargetRole(int slot, string name)
    {
        var standardName = ToConfiguredAvatarName(name);
        if (standardName == TravelerAliasName)
        {
            return new TargetRole(
                slot,
                TravelerAliasName,
                [PlayerBoyName, PlayerGirlName],
                [PlayerBoyName, PlayerGirlName],
                true,
                SwordWeaponType,
                true);
        }

        if (standardName is PlayerBoyName or PlayerGirlName)
        {
            return new TargetRole(
                slot,
                standardName,
                [standardName],
                [PlayerBoyName, PlayerGirlName],
                true,
                SwordWeaponType,
                true);
        }

        var skipElementFilter = standardName.StartsWith("odd and even", StringComparison.Ordinal);
        return new TargetRole(
            slot,
            standardName,
            [standardName],
            [standardName],
            skipElementFilter,
            skipElementFilter ? SwordWeaponType : null,
            skipElementFilter);
    }

    /// <summary>
    /// Convert input names to fully qualified names in the configuration.
    /// </summary>
    /// <param name="name">Character name or alias. </param>
    /// <returns>The standard name in the configuration. </returns>
    private static string ToConfiguredAvatarName(string name)
    {
        if (DefaultAutoFightConfig.CombatAvatarMap.ContainsKey(name))
        {
            return name;
        }

        return DefaultAutoFightConfig.AvatarAliasToStandardName(name);
    }

    /// <summary>
    /// Determine whether there is a conflict with the same actual character in the target slot.
    /// </summary>
    /// <param name="roles">Target slot character list. </param>
    /// <returns> Returns true if there is a conflict. </returns>
    private static bool HasConflictingRoleTargets(IReadOnlyList<TargetRole> roles)
    {
        for (int i = 0; i < roles.Count; i++)
        {
            for (int j = i + 1; j < roles.Count; j++)
            {
                if (roles[i].ConflictNames.Intersect(roles[j].ConflictNames, StringComparer.Ordinal).Any())
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Merges the explicit target with the current team into the complete desired team, with unspecified characters taking priority in retaining their original physical positions.
    /// </summary>
    private static List<TargetRole> BuildDesiredTeamRoles(
        IReadOnlyCollection<TargetRole> requestedRoles,
        IReadOnlyList<TeamSlotSnapshot> currentSlots)
    {
        var desired = new TargetRole?[currentSlots.Count];
        var remaining = currentSlots
            .Select(slot => (slot.Slot, Name: slot.Name
                ?? throw new PartySetupFailedException($"Switch roles: {slot.Slot} role identification is empty")))
            .ToList();

        foreach (var role in requestedRoles.OrderBy(role => role.Slot))
        {
            desired[role.Slot - 1] = role;
            var currentIndex = remaining.FindIndex(item => role.Matches(item.Name));
            if (currentIndex >= 0)
            {
                remaining.RemoveAt(currentIndex);
            }
        }

        for (var index = 0; index < desired.Length; index++)
        {
            if (desired[index] != null)
            {
                continue;
            }

            var originalIndex = remaining.FindIndex(item => item.Slot == index + 1);
            if (originalIndex < 0)
            {
                continue;
            }

            desired[index] = CreateTargetRole(index + 1, remaining[originalIndex].Name);
            remaining.RemoveAt(originalIndex);
        }

        for (var index = 0; index < desired.Length; index++)
        {
            if (desired[index] != null)
            {
                continue;
            }

            if (remaining.Count == 0)
            {
                throw new PartySetupFailedException("Switching characters: Unable to generate filler characters for unspecified slots");
            }

            desired[index] = CreateTargetRole(index + 1, remaining[0].Name);
            remaining.RemoveAt(0);
        }

        return desired.Select(role => role!).ToList();
    }

    private static int? FindFirstMismatchSlot(
        IReadOnlyList<TargetRole> desiredRoles,
        IReadOnlyList<TeamSlotSnapshot> currentSlots)
    {
        return desiredRoles
            .OrderBy(role => role.Slot)
            .FirstOrDefault(role =>
                role.Slot > currentSlots.Count || !role.Matches(currentSlots[role.Slot - 1].Name))
            ?.Slot;
    }

    private void StartSuffixRebuild(int startSlot)
    {
        _rebuildStartSlot = startSlot;
        _isRebuildClearing = true;
        _rebuildRoles = new Queue<TargetRole>(_targetRoles
            .Where(role => role.Slot >= startSlot)
            .OrderBy(role => role.Slot));
        _logger.LogInformation(
            "Switch roles: Rebuild the team suffix from logical slot {StartSlot}, and then replace it with {Roles}",
            startSlot,
            string.Join(",", _rebuildRoles.Select(role => $"{role.Slot}.{role.Name}")));
    }

    /// <summary>
    /// Get the target character that is currently not in the target slot and needs to be reselected.
    /// </summary>
    /// <param name="roles">Target slot character list. </param>
    /// <param name="currentSlots">Snapshot of the currently selected character. </param>
    /// <returns>List of target characters that need to be reselected. </returns>
    private static List<TargetRole> GetRolesToSelect(IReadOnlyCollection<TargetRole> roles, IReadOnlyCollection<TeamSlotSnapshot> currentSlots)
    {
        var currentNameBySlot = currentSlots.ToDictionary(slot => slot.Slot, slot => slot.Name);
        return roles
            .Where(role => !currentNameBySlot.TryGetValue(role.Slot, out var currentName) || !role.Matches(currentName))
            .OrderBy(role => role.Slot)
            .ToList();
    }

    /// <summary>
    /// Identify the online identity on the main interface and open the team configuration page.
    /// </summary>
    /// <param name="ct">Cancel token. </param>
    private async Task DetectPlayerIndexAndOpenPartyConfig(CancellationToken ct)
    {
        await DetectPlayerIndex(ct);
        InputHub.Foreground.SimulateAction(GIActions.OpenPartySetupScreen);
        await _runtime.Delay(2000, ct);
    }

    /// <summary>
    /// Identify the number of people online and the current player number.
    /// </summary>
    /// <param name="ct">Cancel token. </param>
    private async Task DetectPlayerIndex(CancellationToken ct)
    {
        const int timeoutMilliseconds = 5000;
        const int retryIntervalMilliseconds = 300;
        var deadline = Environment.TickCount64 + timeoutMilliseconds;
        string lastResult = "none";

        do
        {
            ct.ThrowIfCancellationRequested();
            using var capture = _runtime.CaptureToRectArea();
            using var standAloneIcon = capture.Find(RecognitionAssets.Get(@"Common\Job\SwitchCharacter", "StandAloneIcon", capture));
            if (standAloneIcon.IsExist())
            {
                _multiGamePlayerCount = 1;
                _playerIndex = 1;
                _logger.LogInformation("Switch roles: Recognize the stand-alone icon and process it according to the 4 controllable slots");
                return;
            }

            MultiGameStatus multiGameStatus;
            try
            {
                multiGameStatus = PartyAvatarSideIndexHelper.DetectedMultiGameStatus(
                    capture,
                    logger: Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
            }
            catch (Exception ex)
            {
                lastResult = ex.Message;
                _logger.LogDebug(ex, "Switch roles: The number of people online has not been stably identified, continue to wait.");
                await _runtime.Delay(retryIntervalMilliseconds, ct);
                continue;
            }

            _multiGamePlayerCount = multiGameStatus.IsInMultiGame
                ? Math.Max(1, multiGameStatus.PlayerCount)
                : 1;
            if (_multiGamePlayerCount == 1)
            {
                if (multiGameStatus.IsInMultiGame)
                {
                    _playerIndex = 1;
                    _logger.LogInformation("Switch roles: Recognize the online status of 1 person and process it according to 4 controllable slots");
                    return;
                }

                lastResult = "The stand-alone icon was not hit, and the online status was not recognized.";
                var singlePlayerRemainingMilliseconds = deadline - Environment.TickCount64;
                if (singlePlayerRemainingMilliseconds <= 0)
                {
                    break;
                }

                await _runtime.Delay((int)Math.Min(retryIntervalMilliseconds, singlePlayerRemainingMilliseconds), ct);
                continue;
            }

            var matches = Enumerable.Range(1, 4)
                .SelectMany(playerIndex => capture
                    .FindMulti(RecognitionAssets.Get(@"Common\Job\SwitchCharacter", $"{playerIndex}PTopLeft", capture))
                    .Select(region => (PlayerIndex: playerIndex, Region: region)))
                .ToList();
            try
            {
                var matchedPlayers = matches
                    .Select(match => match.PlayerIndex)
                    .Distinct()
                    .OrderBy(playerIndex => playerIndex)
                    .ToArray();
                lastResult = matchedPlayers.Length == 0 ? "none" : string.Join(",", matchedPlayers.Select(index => $"{index}P"));

                if (matchedPlayers.Length == 1 && matchedPlayers[0] <= _multiGamePlayerCount)
                {
                    _playerIndex = matchedPlayers[0];
                    _logger.LogInformation("Switch roles: {PlayerCount} people are recognized online, and the current player is {PlayerIndex}P",
                        _multiGamePlayerCount, _playerIndex);
                    return;
                }

                _logger.LogDebug("Switch roles: top_left currently hits player {Players}, continue to wait for the only result", lastResult);
            }
            finally
            {
                foreach (var match in matches)
                {
                    match.Region.Dispose();
                }
            }

            var remainingMilliseconds = deadline - Environment.TickCount64;
            if (remainingMilliseconds <= 0)
            {
                break;
            }

            await _runtime.Delay((int)Math.Min(retryIntervalMilliseconds, remainingMilliseconds), ct);
        } while (Environment.TickCount64 < deadline);

        throw new PartySetupFailedException(
            $"Switch roles: Waiting for stand-alone icon, online status and top_left player mark timeout ({timeoutMilliseconds / 1000}seconds), final result:{lastResult}");
    }

    private void ConfigureOperableSlots()
    {
        int[] physicalSlots = (_multiGamePlayerCount, _playerIndex) switch
        {
            (1, _) => [1, 2, 3, 4],
            (2, 1) => [1, 2],
            (2, 2) => [3, 4],
            (3, 1) => [1, 2],
            (3, 2) => [3],
            (3, 3) => [4],
            (4, 1) => [1],
            (4, 2) => [2],
            (4, 3) => [3],
            (4, 4) => [4],
            _ => throw new PartySetupFailedException(
                $"Switch roles: Unable to generate controllable slots for {_playerIndex}P with {_multiGamePlayerCount} people online")
        };

        _maxControlAvatarCount = physicalSlots.Length;
        _logicalToPhysicalSlot = physicalSlots
            .Select((physical, index) => (Logical: index + 1, Physical: physical))
            .ToDictionary(pair => pair.Logical, pair => pair.Physical);

        _logger.LogInformation("Switch roles: {PlayerCount} team, {PlayerIndex}P controllable physical slot {Slots}",
            _multiGamePlayerCount, _playerIndex, string.Join(",", physicalSlots));
    }

    private void EnsureSlotIsOperable(int logicalSlot)
    {
        if (!_logicalToPhysicalSlot.ContainsKey(logicalSlot))
        {
            throw new PartySetupFailedException($"Switching characters: Number {logicalSlot} exceeds the number of operable characters in the current account {_maxControlAvatarCount}");
        }
    }

    private void AdjustTargetsToOperableSlots()
    {
        int[] ignoredSlots;
        if (_usePhysicalSlots)
        {
            var logicalByPhysicalSlot = _logicalToPhysicalSlot
                .ToDictionary(pair => pair.Value, pair => pair.Key);
            ignoredSlots = _targetRoles
                .Where(role => !logicalByPhysicalSlot.ContainsKey(role.Slot))
                .Select(role => role.Slot)
                .OrderBy(slot => slot)
                .ToArray();

            _targetRoles = _targetRoles
                .Where(role => logicalByPhysicalSlot.ContainsKey(role.Slot))
                .Select(role => role with { Slot = logicalByPhysicalSlot[role.Slot] })
                .OrderBy(role => role.Slot)
                .ToList();
        }
        else
        {
            ignoredSlots = _targetRoles
                .Where(role => role.Slot > _maxControlAvatarCount)
                .Select(role => role.Slot)
                .OrderBy(slot => slot)
                .ToArray();

            _targetRoles = _targetRoles
                .Where(role => role.Slot <= _maxControlAvatarCount)
                .OrderBy(role => role.Slot)
                .ToList();
        }

        _logger.LogDebug(
            "Switch roles: use {MappingMode}, keep {Targets}, ignore input slot {IgnoredSlots}",
            _usePhysicalSlots ? "Physical slot mapping" : "Controlled sequential mapping",
            string.Join(",", _targetRoles.Select(role =>
                $"logic{role.Slot}->Physics{_logicalToPhysicalSlot[role.Slot]}:{role.Name}")),
            ignoredSlots.Length == 0 ? "none" : string.Join(",", ignoredSlots));
    }

    private void ClickFixedTeamSlot(int logicalSlot)
    {
        EnsureSlotIsOperable(logicalSlot);
        var xs = new[] { 470, 800, 1130, 1460 };
        var physicalSlot = _logicalToPhysicalSlot[logicalSlot];
        _logger.LogDebug("Switch roles: Click on the logical slot {LogicalSlot} and the corresponding physical slot {PhysicalSlot}", logicalSlot, physicalSlot);
        _runtime.GameRegion1080PPosClick(xs[physicalSlot - 1], 550);
    }

    /// <summary>
    /// Wait for the "Swap" button to disappear twice in a row to confirm that the game has submitted the swap operation.
    /// </summary>
    private async Task WaitForRoleRemoved(int logicalSlot, CancellationToken ct)
    {
        var deadline = Environment.TickCount64 + RemoveConfirmationTimeoutMilliseconds;
        var consecutiveMissingCount = 0;
        while (Environment.TickCount64 < deadline)
        {
            ct.ThrowIfCancellationRequested();
            using var capture = _runtime.CaptureToRectArea();
            if (IsPartyConfigPage(capture) &&
                !ContainsText(capture, "Substitute", Rect1080(382, 994, 87, 51)))
            {
                consecutiveMissingCount++;
                if (consecutiveMissingCount >= 2)
                {
                    _logger.LogDebug("Switch roles: It is confirmed that the replacement operation of logical slot {Slot} takes effect", logicalSlot);
                    return;
                }
            }
            else
            {
                consecutiveMissingCount = 0;
            }

            await _runtime.Delay(150, ct);
        }

        throw new PartySetupFailedException(
            $"Switch roles: click on the logical slot{logicalSlot}After replacing the button, the{RemoveConfirmationTimeoutMilliseconds / 1000}Confirm that the operation takes effect within seconds");
    }

    private async Task<List<TeamSlotSnapshot>> RecognizeTeamSlotsFromCharacterList(
        AvatarGridIconRecognizer recognizer,
        int expectedTeamCount,
        CancellationToken ct)
    {
        ClickFixedTeamSlot(1);
        var listOpened = await NewRetry.WaitForAction(_runtime, () =>
        {
            using var capture = _runtime.CaptureToRectArea();
            return IsCharacterList(capture);
        }, ct, 10, 300);
        if (!listOpened)
        {
            throw new PartySetupFailedException("Switching characters: The character list does not open after clicking on the team slot");
        }

        List<string?> characterNames = [];
        var lastDetectedCardCount = 0;
        try
        {
            var gridRoi = Rect1080(
                CharacterGridRoi1080.X,
                CharacterGridRoi1080.Y,
                CharacterGridRoi1080.Width,
                CharacterGridRoi1080.Height);
            for (var attempt = 1; attempt <= EmptyCardDetectionRetryCount; attempt++)
            {
                using var capture = _runtime.CaptureToRectArea();
                using var gridRegion = capture.DeriveCrop(gridRoi);
                var cards = DetectCharacterCards(
                    gridRegion.SrcMat, out var rejectedCount, out var connectedComponentCount);
                lastDetectedCardCount = cards.Count;
                LogCardDetection(cards, rejectedCount, connectedComponentCount, attempt);
                if (cards.Count < expectedTeamCount)
                {
                    if (attempt < EmptyCardDetectionRetryCount)
                    {
                        await _runtime.Delay(200, ct);
                        continue;
                    }

                    if (cards.Count == 0)
                    {
                        throw new PartySetupFailedException("Switch characters: No legal character card is detected for 3 consecutive times");
                    }
                }

                foreach (var card in cards
                             .OrderBy(card => card.CardRect.Y)
                             .ThenBy(card => card.CardRect.X)
                             .Take(expectedTeamCount))
                {
                    using var avatar = gridRegion.SrcMat.SubMat(card.AvatarRect);
                    var candidate = recognizer.Recognize(avatar);
                    _logger.LogDebug(
                        "Switch roles: RECT({X},{Y},{Width},{Height}), role={CharacterName}, score={Score:0.000}",
                        card.CardRect.X,
                        card.CardRect.Y,
                        card.CardRect.Width,
                        card.CardRect.Height,
                        candidate.CharacterName,
                        candidate.Score);
                    characterNames.Add(candidate.Score >= MatchThreshold ? candidate.CharacterName : null);
                }

                break;
            }
        }
        finally
        {
            InputHub.Foreground.Keyboard.KeyPress(Vanara.PInvoke.User32.VK.VK_ESCAPE);
        }

        var returned = await NewRetry.WaitForAction(_runtime, () =>
        {
            using var capture = _runtime.CaptureToRectArea();
            return IsPartyConfigPage(capture);
        }, ct, 10, 300);
        if (!returned)
        {
            throw new PartySetupFailedException("Switching roles: The team configuration page is not returned after the role list is closed.");
        }

        if (characterNames.Count != expectedTeamCount || characterNames.Any(string.IsNullOrEmpty))
        {
            throw new PartySetupFailedException(
                $"Switching roles: The role list team identification is incomplete, expected {expectedTeamCount}," +
                $"The last time {lastDetectedCardCount} cards were detected and {characterNames.Count(name => name != null)} avatars were successfully identified.");
        }

        var result = characterNames
            .Select((name, index) => new TeamSlotSnapshot(index + 1, name))
            .ToList();
        _logger.LogDebug(
            "Switch roles: The current account can control {ControlCount} characters, generate {SnapshotCount} team snapshots, and map {SlotMapping}",
            _maxControlAvatarCount,
            result.Count,
            string.Join(",", _logicalToPhysicalSlot
                .OrderBy(pair => pair.Key)
                .Select(pair => $"Logical{pair.Key}->Physical{pair.Value}")));

        return result;
    }

    /// <summary>
    /// Gets the element options area in the filter panel.
    /// </summary>
    /// <returns>The element options area does not include the bottom filter label. </returns>
    private Rect GetElementFilterOptionsRoi()
    {
        return Rect1080(35, 150, 745, 360);
    }

    /// <summary>
    /// Gets the weapon options area in the filter panel.
    /// </summary>
    /// <returns>The weapon options area does not include the bottom filter label. </returns>
    private Rect GetWeaponFilterOptionsRoi()
    {
        return Rect1080(35, 560, 745, 280);
    }

    /// <summary>
    /// Make sure special characters use favorability ranking.
    /// </summary>
    private async Task EnsureFriendshipSort(BvPage page)
    {
        var sortTypeRoi = Rect1080(
            SortTypeRoi1080.X,
            SortTypeRoi1080.Y,
            SortTypeRoi1080.Width,
            SortTypeRoi1080.Height);
        using (var capture = _runtime.CaptureToRectArea())
        {
            if (ContainsText(capture, "good impression", sortTypeRoi))
            {
                return;
            }
        }

        var sortOptionsRoi = Rect1080(
            SortOptionsRoi1080.X,
            SortOptionsRoi1080.Y,
            SortOptionsRoi1080.Width,
            SortOptionsRoi1080.Height);
        try
        {
            await page.Flow()
                .WithDefaultTimeout(2000)
                .WithDefaultRetryInterval(200)
                .WaitUntilText("order", sortTypeRoi)
                .Click()
                .WaitUntilText("good impression", sortOptionsRoi)
                .Click()
                .WaitUntilText("good impression", sortTypeRoi)
                .Run();
        }
        catch (InvalidOperationException ex)
        {
            throw new PartySetupFailedException(
                $"Switching roles: Failed to set favorability sorting, {ex.GetBaseException().Message}");
        }
    }

    /// <summary>
    /// Try your best to click the sort direction button without verifying matches or clicking results.
    /// </summary>
    private void ClickSortDirectionButton()
    {
        using var capture = _runtime.CaptureToRectArea();
        using var sortButton = capture.Find(
            RecognitionAssets.Get(@"Common\Job\SwitchCharacter", "SortButton", capture));
        if (sortButton.IsExist())
        {
            sortButton.Click();
        }
    }

    /// <summary>
    /// Find the target character's avatar in the currently filtered character grid and click to join the team.
    /// </summary>
    /// <param name="role">Target character. </param>
    /// <param name="recognizer">Avatar model recognizer. </param>
    /// <param name="ct">Cancel token. </param>
    /// <returns>Find and click on the target character and return true; return false if the traversal is not found yet. </returns>
    private async Task<bool> FindAndClickAvatar(TargetRole role, AvatarGridIconRecognizer recognizer, CancellationToken ct)
    {
        var gridRoi = Rect1080(
            CharacterGridRoi1080.X,
            CharacterGridRoi1080.Y,
            CharacterGridRoi1080.Width,
            CharacterGridRoi1080.Height);

        ct.ThrowIfCancellationRequested();
        for (var attempt = 1; attempt <= EmptyCardDetectionRetryCount; attempt++)
        {
            using var capture = _runtime.CaptureToRectArea();
            using var gridRegion = capture.DeriveCrop(gridRoi);
            var cards = DetectCharacterCards(
                gridRegion.SrcMat, out var rejectedCount, out var connectedComponentCount);
            LogCardDetection(cards, rejectedCount, connectedComponentCount, attempt);
            if (cards.Count == 0)
            {
                if (attempt < EmptyCardDetectionRetryCount)
                {
                    await _runtime.Delay(200, ct);
                    continue;
                }

                throw new PartySetupFailedException("Switch characters: No legal character card is detected for 3 consecutive times");
            }

            foreach (var card in cards.OrderBy(card => card.CardRect.Y).ThenBy(card => card.CardRect.X))
            {
                using var avatar = gridRegion.SrcMat.SubMat(card.AvatarRect);
                var candidate = recognizer.Recognize(avatar);
                _logger.LogDebug(
                    "Switch roles: RECT({X},{Y},{Width},{Height}), role={CharacterName}, score={Score:0.000}",
                    card.CardRect.X,
                    card.CardRect.Y,
                    card.CardRect.Width,
                    card.CardRect.Height,
                    candidate.CharacterName,
                    candidate.Score);
                if (role.Matches(candidate.CharacterName) && candidate.Score >= MatchThreshold)
                {
                    using var cardRegion = gridRegion.DeriveCrop(card.CardRect);
                    cardRegion.Click();
                    await _runtime.Delay(300, ct);
                    return true;
                }
            }

            break;
        }

        return false;
    }

    private List<FixedSizeGridCard> DetectCharacterCards(
        Mat gridMat,
        out int rejectedCount,
        out int connectedComponentCount)
    {
        return FixedSizeGridCardDetector.Detect(
            gridMat,
            _assetScale,
            FixedSizeGridCardLayout.PartySetupCharacters,
            out rejectedCount,
            out connectedComponentCount);
    }

    private void LogCardDetection(
        IReadOnlyCollection<FixedSizeGridCard> cards,
        int rejectedCount,
        int connectedComponentCount,
        int attempt)
    {
        _logger.LogDebug(
            "切换角色：卡片检测：连通域={ConnectedComponentCount}，有效={CardCount}，丢弃={RejectedCount}，次数={Attempt}/{RetryCount}",
            connectedComponentCount,
            cards.Count,
            rejectedCount,
            attempt,
            EmptyCardDetectionRetryCount);
    }

    /// <summary>
    /// OCR find text in current screenshot with one click.
    /// </summary>
    /// <param name="page">Page operation object. </param>
    /// <param name="text">Target text. </param>
    /// <param name="roi">Identification area. </param>
    /// <returns> Returns true if text is found and clicked. </returns>
    private static bool TryClickText(BvPage page, string text, Rect roi)
    {
        var regions = page.GetByText(text, roi).FindAll();
        try
        {
            var region = regions
                .OrderBy(region => region.Y)
                .ThenBy(region => region.X)
                .FirstOrDefault();
            if (region == null)
            {
                return false;
            }

            region.Click();
            return true;
        }
        finally
        {
            foreach (var region in regions)
            {
                region.Dispose();
            }
        }
    }

    private static bool TryClickAnyText(BvPage page, IReadOnlyCollection<string> texts, Rect roi)
    {
        foreach (var text in texts)
        {
            if (TryClickText(page, text, roi))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Determine whether the specified area of ​​the screenshot contains the target text.
    /// </summary>
    /// <param name="capture">Current screenshot. </param>
    /// <param name="text">Target text. </param>
    /// <param name="roi">Identification area. </param>
    /// Returns true if <returns>contains the target text. </returns>
    private static bool ContainsText(ImageRegion capture, string text, Rect roi)
    {
        var regions = capture.FindMulti(RecognitionObject.Ocr(roi));
        try
        {
            return regions.Any(region => region.Text.Contains(text, StringComparison.Ordinal));
        }
        finally
        {
            foreach (var region in regions)
            {
                region.Dispose();
            }
        }
    }

    /// <summary>
    /// Convert the 1080P base area to the actual recognition area according to the current resource scaling.
    /// </summary>
    /// X in <param name="x">1080P coordinate system. </param>
    /// Y in <param name="y">1080P coordinate system. </param>
    /// <param name="width">1080P Width in coordinate system. </param>
    /// <param name="height">1080P height in coordinate system. </param>
    /// <returns>The zoomed recognition area. </returns>
    private Rect Rect1080(int x, int y, int width, int height)
    {
        return new Rect(
            (int)Math.Round(x * _assetScale),
            (int)Math.Round(y * _assetScale),
            (int)Math.Round(width * _assetScale),
            (int)Math.Round(height * _assetScale));
    }
}
