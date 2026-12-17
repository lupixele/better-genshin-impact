using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.BgiVision;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.Core.Recognition.OpenCv;
using BetterGenshinImpact.Core.Script;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.Common.StateMachine;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Model.GameUI;
using BetterGenshinImpact.GameTask.Runtime;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System;
using BetterGenshinImpact.Core.Script;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Vanara.PInvoke;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.CharacterDevelopment;

/// <summary>
/// Information identification results for a single role.
/// </summary>
public sealed class CharacterDevelopmentResult
{
    /// <summary>The role name passed in by the caller and normalized. </summary>
    public string CharacterName { get; set; } = string.Empty;

    /// <summary>Character element type; Traveler and Odd Couple are recognized by the model, the rest of the characters are from the avatar archetype table. </summary>
    public string? ElementType { get; set; }

    /// <summary>Current level of the character. </summary>
    public int? Level { get; set; }

    /// <summary>The current level limit of the character. </summary>
    public int? LevelLimit { get; set; }

    /// <summary>The standard weapon name after correcting the editing distance of the item prototype table. </summary>
    public string? WeaponName { get; set; }

    /// <summary>The current level of the weapon. </summary>
    public int? WeaponLevel { get; set; }

    /// <summary>The current level limit of the weapon. </summary>
    public int? WeaponLevelLimit { get; set; }

    /// <summary>The interface display level of normal attack. </summary>
    public int? AttackLevel { get; set; }

    /// <summary>Whether normal attacks display the fixed level bonus brought by the life throne. </summary>
    public bool? AttackHasBonus { get; set; }

    /// <summary>The interface display level of elemental combat skills. </summary>
    public int? SkillLevel { get; set; }

    /// <summary>Whether elemental combat skills display "Talent Level +3". </summary>
    public bool? SkillHasBonus { get; set; }

    /// <summary>The interface display level of Elemental Burst. </summary>
    public int? BurstLevel { get; set; }

    /// <summary> Whether Elemental Burst displays "Talent Level +3". </summary>
    public bool? BurstHasBonus { get; set; }
}

/// <summary>
/// Optional information classification. The result field corresponding to the unrequested classification remains <see langword="null"/>.
/// </summary>
[Flags]
internal enum CharacterDevelopmentCategory
{
    None = 0,
    Attribute = 1,
    Weapon = 1 << 1,
    Talent = 1 << 2,
    All = Attribute | Weapon | Talent
}

/// <summary>
/// Character development identification task entrance.
/// </summary>
public sealed class CharacterDevelopmentTask
{
    /// <summary>
    /// The running environment used to run this script.
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Cancellation token for the current script execution.
    /// </summary>
    private readonly CancellationToken _ct;

    /// <summary>
    /// Create a character development identification script entry.
    /// </summary>
    /// <param name="runtime">The running environment used to run this script. </param>
    /// <param name="ct">The cancellation token for the current script execution. </param>
    public CharacterDevelopmentTask(GameRuntime runtime, CancellationToken ct)
    {
        _runtime = runtime;
        _ct = ct;
    }

    /// <summary>
    /// Get information about a single role.
    /// </summary>
    /// <param name="characterName">The target character name may already have an alias. </param>
    /// <param name="categories">Categories separated by semicolons: attributes, weapons, talents; null means all. </param>
    public async Task<CharacterDevelopmentResult> GetCharacter(string characterName, string? categories = null)
    {
        // Register this round of JS host operations; after the script stops, you must wait for the business method to actually exit before releasing the game ownership.
        using var scriptOperation = ScriptHostOperations.Enter();
        var normalizedName = NormalizeCharacterName(characterName);
        var categoryFlags = ParseCategories(categories);
        var results = await new CharacterDevelopmentStateMachineTask(_runtime, [normalizedName], categoryFlags)
            .Start(_ct);
        return results.Single();
    }

    /// <summary>
    /// Get information about multiple roles. Compatible with C# string collections and ClearScript JS Array implementing <see cref="IList"/>.
    /// </summary>
    /// <param name="characterNames">A collection of target character names. </param>
    /// <param name="categories">Categories separated by semicolons: attributes, weapons, talents; null means all. </param>
    public async Task<List<CharacterDevelopmentResult>> GetMultiCharacters(object characterNames, string? categories = null)
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        var names = ParseCharacterNames(characterNames);
        var categoryFlags = ParseCategories(categories);
        return await new CharacterDevelopmentStateMachineTask(_runtime, names, categoryFlags)
            .Start(_ct);
    }

    internal static List<string> ParseCharacterNames(object characterNames)
    {
        ArgumentNullException.ThrowIfNull(characterNames);
        if (characterNames is string)
        {
            throw new ArgumentException("The multi-character interface requires a string collection or JS Array. Please use GetCharacter for a single string.", nameof(characterNames));
        }

        if (characterNames is not IEnumerable enumerable)
        {
            throw new ArgumentException("The role name parameter must be a collection of strings or a JS Array.", nameof(characterNames));
        }

        List<string> names = [];
        foreach (var item in enumerable)
        {
            if (item is not string name)
            {
                throw new ArgumentException("Each element in the rolenames collection must be a string.", nameof(characterNames));
            }

            names.Add(NormalizeCharacterName(name));
        }

        if (names.Count == 0)
        {
            throw new ArgumentException("The role name collection cannot be empty.", nameof(characterNames));
        }

        return names;
    }

    private static string NormalizeCharacterName(string characterName)
    {
        var name = characterName?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Role name cannot be empty.", nameof(characterName));
        }

        return name;
    }

    internal static CharacterDevelopmentCategory ParseCategories(string? categories)
    {
        if (categories == null)
        {
            return CharacterDevelopmentCategory.All;
        }

        if (string.IsNullOrWhiteSpace(categories))
        {
            throw new ArgumentException("Read classification cannot be an empty string.", nameof(categories));
        }

        CharacterDevelopmentCategory result = CharacterDevelopmentCategory.None;
        foreach (var rawCategory in categories.Split(';', StringSplitOptions.None))
        {
            var category = rawCategory.Trim();
            result |= category switch
            {
                "property" => CharacterDevelopmentCategory.Attribute,
                "arms" => CharacterDevelopmentCategory.Weapon,
                "talent" => CharacterDevelopmentCategory.Talent,
                _ => throw new ArgumentException($"Unknown character information classification: {rawCategory}", nameof(categories))
            };
        }

        return result;
    }
}

internal enum CharacterDevelopmentState
{
    Unknown,
    MainUi,
    OpenCharacterList,
    OpenFilterPanel,
    FilterPanel,
    SelectElementFilter,
    SelectWeaponFilter,
    ConfirmFilterPanel,
    FindAndClickAvatar,
    SelectedCharacter,
    SwitchCategory,
    PrepareNextCharacter,
    ReadCategory,
    FindTalentEntries,
    OpenTalent,
    ReadTalent,
    ReturnMainUi,
    Completed
}

/// <summary>
/// Complete the information reading of one or more characters in one character interface session, and return to the main interface at the end.
/// </summary>
/// <remarks>
/// The multi-role process will reuse the role interface and avatar list; you must return to the "Properties" page before switching to the next role.
/// Because the name confirmation area after successful role selection is only stably available in this page layout.
/// </remarks>
internal sealed class CharacterDevelopmentStateMachineTask : StateMachineBase<CharacterDevelopmentState, BvPage>
{
    private const string AttackTalentType = "Normal Attack";
    private const string SkillTalentType = "Elemental Skill";
    private const string BurstTalentType = "Elemental Burst";
    // The final returned data requires that the analysis results are consistent for three consecutive frames; if the sampling is still unstable after ten times, the current task will be terminated.
    private const int MaxOcrAttempts = 10;
    private const int RequiredStableOcrCount = 3;
    private const int OcrRetryDelayMilliseconds = 200;

    private static readonly Regex NumberRegex = new(@"\d+", RegexOptions.Compiled);
    private static readonly Regex TalentBonusRegex = new(@"天赋\s*等级\s*[+＋]\s*3", RegexOptions.Compiled);

    private readonly ILogger<CharacterDevelopmentStateMachineTask> _logger = App.GetLogger<CharacterDevelopmentStateMachineTask>();

    /// <summary>
    /// The operating environment used for this run.
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Return to the main interface subtask.
    /// </summary>
    private readonly ReturnMainUiTask _returnMainUiTask;
    private readonly CharacterDevelopmentCategory _categories;
    private readonly List<CharacterSelectionTarget> _targets;
    private readonly List<CharacterDevelopmentResult> _results = [];

    /// <summary>
    /// A snapshot of the asset's scale as it was constructed.
    /// </summary>
    private readonly double _assetScale;
    private readonly CharacterDevelopmentAssets _assets;

    private CharacterDevelopmentState _workflowState = CharacterDevelopmentState.OpenCharacterList;
    private AvatarGridIconRecognizer? _recognizer;
    private int _characterIndex;
    private CharacterSelectionTarget? _currentTarget;
    private CharacterDevelopmentResult? _currentResult;
    private Queue<CharacterDevelopmentCategory> _pendingCategories = new();
    private CharacterDevelopmentCategory _currentCategory;
    private string? _pendingElementType;
    private string? _pendingWeaponType;
    private List<Point> _talentPoints = [];
    private int _talentIndex;
    private readonly HashSet<string> _readTalentTypes = new(StringComparer.Ordinal);

    protected override ILogger Logger => _logger;

    private AvatarGridIconRecognizer Recognizer =>
        _recognizer ?? throw new InvalidOperationException("Character development recognition: The avatar recognizer has not been initialized yet.");

    private CharacterSelectionTarget CurrentTarget =>
        _currentTarget ?? throw new InvalidOperationException("Character development identification: The current character has not been initialized yet.");

    private CharacterDevelopmentResult CurrentResult =>
        _currentResult ?? throw new InvalidOperationException("Character development identification: The current result has not been initialized yet.");

    /// <summary>
    /// Create a character development recognition state machine.
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation. </param>
    /// <param name="characterNames">List of target character names. </param>
    /// <param name="categories">The category that needs to be read. </param>
    public CharacterDevelopmentStateMachineTask(GameRuntime runtime, IReadOnlyList<string> characterNames, CharacterDevelopmentCategory categories)
        : base(runtime)
    {
        _runtime = runtime;
        _returnMainUiTask = new ReturnMainUiTask(runtime);
        _assetScale = runtime.SystemInfo.AssetScale;
        if (characterNames.Count == 0)
        {
            throw new ArgumentException("At least one role needs to be specified.", nameof(characterNames));
        }

        if (categories == CharacterDevelopmentCategory.None)
        {
            throw new ArgumentException("At least one read category needs to be specified.", nameof(categories));
        }

        _categories = categories;
        _targets = characterNames.Select(CharacterSelectionHelper.CreateTarget).ToList();
        var captureRect = _runtime.SystemInfo.ScaleMax1080PCaptureRect;
        _assets = CharacterDevelopmentAssets.Get(captureRect.Width, captureRect.Height);

        RegisterStateMethodsByAttribute();
        RegisterStateTransitions(
            (CharacterDevelopmentState.Unknown, [CharacterDevelopmentState.MainUi, CharacterDevelopmentState.OpenCharacterList]),
            (CharacterDevelopmentState.MainUi, [CharacterDevelopmentState.OpenCharacterList]),
            (CharacterDevelopmentState.OpenCharacterList, [CharacterDevelopmentState.OpenFilterPanel]),
            (CharacterDevelopmentState.OpenFilterPanel, [CharacterDevelopmentState.FilterPanel]),
            (CharacterDevelopmentState.FilterPanel, [CharacterDevelopmentState.SelectElementFilter, CharacterDevelopmentState.SelectWeaponFilter]),
            (CharacterDevelopmentState.SelectElementFilter, [CharacterDevelopmentState.SelectWeaponFilter]),
            (CharacterDevelopmentState.SelectWeaponFilter, [CharacterDevelopmentState.ConfirmFilterPanel]),
            (CharacterDevelopmentState.ConfirmFilterPanel, [CharacterDevelopmentState.FindAndClickAvatar]),
            (CharacterDevelopmentState.FindAndClickAvatar, [CharacterDevelopmentState.SelectedCharacter]),
            (CharacterDevelopmentState.SelectedCharacter, [CharacterDevelopmentState.SwitchCategory]),
            (CharacterDevelopmentState.SwitchCategory, [
                CharacterDevelopmentState.ReadCategory,
                CharacterDevelopmentState.FindTalentEntries,
                CharacterDevelopmentState.PrepareNextCharacter,
                CharacterDevelopmentState.ReturnMainUi
            ]),
            (CharacterDevelopmentState.PrepareNextCharacter, [CharacterDevelopmentState.OpenCharacterList]),
            (CharacterDevelopmentState.ReadCategory, [CharacterDevelopmentState.SwitchCategory]),
            (CharacterDevelopmentState.FindTalentEntries, [CharacterDevelopmentState.OpenTalent]),
            (CharacterDevelopmentState.OpenTalent, [CharacterDevelopmentState.ReadTalent]),
            (CharacterDevelopmentState.ReadTalent, [CharacterDevelopmentState.OpenTalent, CharacterDevelopmentState.SwitchCategory]),
            (CharacterDevelopmentState.ReturnMainUi, [CharacterDevelopmentState.Completed])
        );
    }

    public async Task<List<CharacterDevelopmentResult>> Start(CancellationToken ct)
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        Initialize(ct, CharacterDevelopmentState.Unknown);
        using var recognizer = new AvatarGridIconRecognizer();
        _recognizer = recognizer;
        PrepareCharacter(0);

        try
        {
            await RunStateMachineUntil(new BvPage(_runtime, ct), CharacterDevelopmentState.Completed);
            return _results;
        }
        catch
        {
            if (!ct.IsCancellationRequested)
            {
                try
                {
                    await _returnMainUiTask.Start(ct);
                }
                catch (Exception cleanupException)
                {
                    _logger.LogWarning(cleanupException, "After the character development recognition fails, returning to the main interface also fails.");
                }
            }

            throw;
        }
        finally
        {
            _recognizer = null;
        }
    }

    private void PrepareCharacter(int index)
    {
        _characterIndex = index;
        _currentTarget = _targets[index];
        _currentResult = new CharacterDevelopmentResult { CharacterName = CurrentTarget.Name };
        _results.Add(CurrentResult);
        _pendingCategories = new Queue<CharacterDevelopmentCategory>(GetOrderedCategories(_categories));
        _currentCategory = CharacterDevelopmentCategory.None;
        _talentPoints = [];
        _talentIndex = 0;
        _readTalentTypes.Clear();

        (_pendingElementType, _pendingWeaponType) = CharacterSelectionHelper.GetFilterTypes(CurrentTarget, Recognizer);
        _logger.LogInformation(
            "Character development identification: prepare character {Name}, element screening={Element}, weapon screening={Weapon}",
            CurrentTarget.Name,
            _pendingElementType ?? "jump over",
            _pendingWeaponType);
    }

    private static IEnumerable<CharacterDevelopmentCategory> GetOrderedCategories(CharacterDevelopmentCategory categories)
    {
        if (categories.HasFlag(CharacterDevelopmentCategory.Attribute))
        {
            yield return CharacterDevelopmentCategory.Attribute;
        }

        if (categories.HasFlag(CharacterDevelopmentCategory.Weapon))
        {
            yield return CharacterDevelopmentCategory.Weapon;
        }

        if (categories.HasFlag(CharacterDevelopmentCategory.Talent))
        {
            yield return CharacterDevelopmentCategory.Talent;
        }
    }

    #region State detectors

    [StateDetector(CharacterDevelopmentState.OpenCharacterList, Order = 10)]
    private bool DetectOpenCharacterList(ImageRegion capture)
    {
        return _workflowState == CharacterDevelopmentState.OpenCharacterList && IsCharacterOverview(capture);
    }

    [StateDetector(CharacterDevelopmentState.OpenFilterPanel, Order = 11)]
    private bool DetectOpenFilterPanel(ImageRegion capture)
    {
        return _workflowState == CharacterDevelopmentState.OpenFilterPanel && IsCharacterList(capture);
    }

    [StateDetector(CharacterDevelopmentState.FindAndClickAvatar, Order = 12)]
    private bool DetectFindAndClickAvatar(ImageRegion capture)
    {
        return _workflowState == CharacterDevelopmentState.FindAndClickAvatar
               && IsCharacterList(capture)
               && !CharacterSelectionHelper.IsFilterPanel(capture, _assetScale);
    }

    [StateDetector(CharacterDevelopmentState.SelectedCharacter, Order = 13)]
    private bool DetectSelectedCharacter(ImageRegion capture)
    {
        if (_workflowState != CharacterDevelopmentState.SelectedCharacter)
        {
            return false;
        }

        if (CurrentTarget.SkipDisplayNameConfirmation)
        {
            return true;
        }

        var text = OcrText(capture, Rect1080(1466, 131, 244, 38));
        _logger.LogDebug("Character development identification: OCR character name ({name})", text);
        var matched = CurrentTarget.MatchesDisplayText(text);
        return matched;
    }

    [StateDetector(CharacterDevelopmentState.SwitchCategory, Order = 14)]
    private bool DetectSwitchCategory(ImageRegion capture)
    {
        return _workflowState == CharacterDevelopmentState.SwitchCategory && IsCharacterOverview(capture);
    }

    [StateDetector(CharacterDevelopmentState.ReturnMainUi, Order = 15)]
    private bool DetectReturnMainUi(ImageRegion capture)
    {
        return _workflowState == CharacterDevelopmentState.ReturnMainUi && IsCharacterOverview(capture);
    }

    [StateDetector(CharacterDevelopmentState.PrepareNextCharacter, Order = 16)]
    private bool DetectPrepareNextCharacter(ImageRegion capture)
    {
        return _workflowState == CharacterDevelopmentState.PrepareNextCharacter
               && IsCategoryActive(capture, CharacterDevelopmentCategory.Attribute);
    }

    [StateDetector(CharacterDevelopmentState.SelectElementFilter, Order = 20)]
    private bool DetectSelectElementFilter(ImageRegion capture)
    {
        return _workflowState == CharacterDevelopmentState.SelectElementFilter
               && CharacterSelectionHelper.IsFilterPanel(capture, _assetScale);
    }

    [StateDetector(CharacterDevelopmentState.SelectWeaponFilter, Order = 21)]
    private bool DetectSelectWeaponFilter(ImageRegion capture)
    {
        if (!CharacterSelectionHelper.IsFilterPanel(capture, _assetScale))
        {
            return false;
        }

        return _workflowState == CharacterDevelopmentState.SelectWeaponFilter
               || (_workflowState == CharacterDevelopmentState.SelectElementFilter
                   && CharacterSelectionHelper.IsFilterTagSelected(
                       capture,
                       _pendingElementType,
                       _assetScale));
    }

    [StateDetector(CharacterDevelopmentState.ConfirmFilterPanel, Order = 22)]
    private bool DetectConfirmFilterPanel(ImageRegion capture)
    {
        if (!CharacterSelectionHelper.IsFilterPanel(capture, _assetScale))
        {
            return false;
        }

        return _workflowState == CharacterDevelopmentState.ConfirmFilterPanel
               || (_workflowState == CharacterDevelopmentState.SelectWeaponFilter
                   && CharacterSelectionHelper.IsFilterTagSelected(
                       capture,
                       _pendingWeaponType,
                       _assetScale));
    }

    [StateDetector(CharacterDevelopmentState.FilterPanel, Order = 23)]
    private bool DetectFilterPanel(ImageRegion capture)
    {
        return _workflowState == CharacterDevelopmentState.FilterPanel
               && CharacterSelectionHelper.IsFilterPanel(capture, _assetScale);
    }

    [StateDetector(CharacterDevelopmentState.ReadCategory, Order = 30)]
    private bool DetectReadCategory(ImageRegion capture)
    {
        return _workflowState == CharacterDevelopmentState.ReadCategory
               && _currentCategory is not CharacterDevelopmentCategory.None and not CharacterDevelopmentCategory.Talent
               && IsCategoryActive(capture, _currentCategory);
    }

    [StateDetector(CharacterDevelopmentState.FindTalentEntries, Order = 31)]
    private bool DetectFindTalentEntries(ImageRegion capture)
    {
        return _workflowState == CharacterDevelopmentState.FindTalentEntries
               && IsCategoryActive(capture, CharacterDevelopmentCategory.Talent)
               && TryFindTalentPoints(capture, out _);
    }

    [StateDetector(CharacterDevelopmentState.OpenTalent, Order = 32)]
    private bool DetectOpenTalent(ImageRegion capture)
    {
        return _workflowState == CharacterDevelopmentState.OpenTalent
               && (IsTalentDetail(capture) || IsCategoryActive(capture, CharacterDevelopmentCategory.Talent));
    }

    [StateDetector(CharacterDevelopmentState.ReadTalent, Order = 33)]
    private bool DetectReadTalent(ImageRegion capture)
    {
        return _workflowState == CharacterDevelopmentState.ReadTalent
               && IsTalentDetail(capture);
    }

    [StateDetector(CharacterDevelopmentState.Completed, Order = 80)]
    private bool DetectCompleted(ImageRegion capture)
    {
        return _workflowState == CharacterDevelopmentState.Completed && Bv.IsInMainUi(capture);
    }

    [StateDetector(CharacterDevelopmentState.MainUi, Order = 90)]
    private bool DetectMainUi(ImageRegion capture)
    {
        return Bv.IsInMainUi(capture);
    }

    #endregion

    #region State handlers

    [StateHandler(CharacterDevelopmentState.Unknown, RetryTimes = 3, RetryInterval = 500, TransitionTimeout = 7000)]
    private async Task<StateHandlerResult> HandleUnknown(BvPage page)
    {
        _logger.LogWarning("Character development identification: The current interface is unknown, try to return to the main interface");
        await _returnMainUiTask.Start(_ct);
        _workflowState = CharacterDevelopmentState.OpenCharacterList;
        return StateHandlerResult.Success;
    }

    [StateHandler(CharacterDevelopmentState.MainUi, RetryTimeout = 15000, RetryInterval = 500, TransitionTimeout = 7000)]
    private async Task<StateHandlerResult> HandleMainUi(BvPage page)
    {
        InputHub.Foreground.SimulateAction(GIActions.OpenCharacterScreen);
        _workflowState = CharacterDevelopmentState.OpenCharacterList;
        await _runtime.Delay(500, _ct);
        return StateHandlerResult.Success;
    }

    [StateHandler(CharacterDevelopmentState.OpenCharacterList, RetryTimeout = 12000, RetryInterval = 300, TransitionTimeout = 5000)]
    private Task<StateHandlerResult> HandleOpenCharacterList(BvPage page)
    {
        if (!TryClickTemplate(_assets.MenuRo))
        {
            return Task.FromResult(StateHandlerResult.Retry);
        }

        _workflowState = CharacterDevelopmentState.OpenFilterPanel;
        return Task.FromResult(StateHandlerResult.Success);
    }

    [StateHandler(CharacterDevelopmentState.OpenFilterPanel, RetryTimeout = 12000, RetryInterval = 300, TransitionTimeout = 5000)]
    private Task<StateHandlerResult> HandleOpenFilterPanel(BvPage page)
    {
        if (!TryClickTemplate(_assets.FilterRo))
        {
            return Task.FromResult(StateHandlerResult.Retry);
        }

        _workflowState = CharacterDevelopmentState.FilterPanel;
        return Task.FromResult(StateHandlerResult.Success);
    }

    [StateHandler(CharacterDevelopmentState.FilterPanel, RetryTimeout = 12000, RetryInterval = 300, TransitionTimeout = 5000)]
    private Task<StateHandlerResult> HandleFilterPanel(BvPage page)
    {
        using var capture = _runtime.CaptureToRectArea();
        if (CharacterSelectionHelper.IsFilterApplied(capture, _assetScale))
        {
            CharacterSelectionHelper.ClearFilter(page, _assetScale, _logger);
            return Task.FromResult(StateHandlerResult.Wait);
        }

        if (string.IsNullOrWhiteSpace(_pendingWeaponType))
        {
            throw new InvalidOperationException($"Character {CurrentTarget.Name} Missing weapon filter type.");
        }

        _workflowState = string.IsNullOrWhiteSpace(_pendingElementType)
            ? CharacterDevelopmentState.SelectWeaponFilter
            : CharacterDevelopmentState.SelectElementFilter;
        return Task.FromResult(StateHandlerResult.Success);
    }

    [StateHandler(CharacterDevelopmentState.SelectElementFilter, RetryTimeout = 12000, RetryInterval = 300, TransitionTimeout = 3000)]
    private Task<StateHandlerResult> HandleSelectElementFilter(BvPage page)
    {
        if (string.IsNullOrWhiteSpace(_pendingElementType))
        {
            _workflowState = CharacterDevelopmentState.SelectWeaponFilter;
            return Task.FromResult(StateHandlerResult.Success);
        }

        using var capture = _runtime.CaptureToRectArea();
        if (CharacterSelectionHelper.IsFilterTagSelected(
                capture,
                _pendingElementType,
                _assetScale))
        {
            _workflowState = CharacterDevelopmentState.SelectWeaponFilter;
            return Task.FromResult(StateHandlerResult.Success);
        }

        if (!CharacterSelectionHelper.TryClickText(
                page,
                _pendingElementType,
                CharacterSelectionHelper.GetElementFilterOptionsRoi(_assetScale)))
        {
            _logger.LogDebug("Character development identification: element filter item not found {Element}", _pendingElementType);
            return Task.FromResult(StateHandlerResult.Retry);
        }

        return Task.FromResult(StateHandlerResult.Success);
    }

    [StateHandler(CharacterDevelopmentState.SelectWeaponFilter, RetryTimeout = 12000, RetryInterval = 300, TransitionTimeout = 3000)]
    private Task<StateHandlerResult> HandleSelectWeaponFilter(BvPage page)
    {
        _workflowState = CharacterDevelopmentState.SelectWeaponFilter;
        if (string.IsNullOrWhiteSpace(_pendingWeaponType))
        {
            throw new InvalidOperationException($"Character {CurrentTarget.Name} Missing weapon filter type.");
        }

        using var capture = _runtime.CaptureToRectArea();
        if (CharacterSelectionHelper.IsFilterTagSelected(
                capture,
                _pendingWeaponType,
                _assetScale))
        {
            _workflowState = CharacterDevelopmentState.ConfirmFilterPanel;
            return Task.FromResult(StateHandlerResult.Success);
        }

        if (!CharacterSelectionHelper.TryClickText(
                page,
                _pendingWeaponType,
                CharacterSelectionHelper.GetWeaponFilterOptionsRoi(_assetScale)))
        {
            _logger.LogDebug("Character development identification: Weapon filter item not found {Weapon}", _pendingWeaponType);
            return Task.FromResult(StateHandlerResult.Retry);
        }

        return Task.FromResult(StateHandlerResult.Success);
    }

    [StateHandler(CharacterDevelopmentState.ConfirmFilterPanel, RetryTimeout = 12000, RetryInterval = 300, TransitionTimeout = 6000)]
    private async Task<StateHandlerResult> HandleConfirmFilterPanel(BvPage page)
    {
        _workflowState = CharacterDevelopmentState.ConfirmFilterPanel;
        if (!CharacterSelectionHelper.TryClickText(
                page,
                "Confirm filter",
                CharacterSelectionHelper.GetConfirmFilterRoi(_assetScale)))
        {
            return StateHandlerResult.Retry;
        }

        await _runtime.Delay(500, _ct);
        _workflowState = CharacterDevelopmentState.FindAndClickAvatar;
        return StateHandlerResult.Success;
    }

    [StateHandler(CharacterDevelopmentState.FindAndClickAvatar, RetryTimeout = 30000, RetryInterval = 300, TransitionTimeout = 5000)]
    private async Task<StateHandlerResult> HandleFindAndClickAvatar(BvPage page)
    {
        var candidate = await CharacterSelectionHelper.FindAndClickAvatar(
            _runtime,
            CurrentTarget,
            Recognizer,
            _assetScale,
            _logger,
            _ct);
        if (candidate == null)
        {
            throw new InvalidOperationException($"Target character {CurrentTarget.Name} not found.");
        }

        CurrentResult.ElementType = candidate.ElementType;

        _workflowState = CharacterDevelopmentState.SelectedCharacter;
        return StateHandlerResult.Success;
    }

    [StateHandler(CharacterDevelopmentState.SelectedCharacter, RetryTimeout = 12000, RetryInterval = 300, TransitionTimeout = 5000)]
    private Task<StateHandlerResult> HandleSelectedCharacter(BvPage page)
    {
        InputHub.Foreground.Keyboard.KeyPress(User32.VK.VK_ESCAPE);
        _workflowState = CharacterDevelopmentState.SwitchCategory;
        return Task.FromResult(StateHandlerResult.Success);
    }

    [StateHandler(CharacterDevelopmentState.SwitchCategory, RetryTimeout = 12000, RetryInterval = 300, TransitionTimeout = 5000)]
    private Task<StateHandlerResult> HandleSwitchCategory(BvPage page)
    {
        if (_pendingCategories.Count == 0)
        {
            if (_characterIndex + 1 < _targets.Count)
            {
                if (!CharacterSelectionHelper.TryClickText(
                        page,
                        GetCategoryText(CharacterDevelopmentCategory.Attribute),
                        GetLeftTabsRoi()))
                {
                    _logger.LogDebug("Character development identification: Attribute tag not found before switching to next character");
                    return Task.FromResult(StateHandlerResult.Retry);
                }

                _workflowState = CharacterDevelopmentState.PrepareNextCharacter;
            }
            else
            {
                _workflowState = CharacterDevelopmentState.ReturnMainUi;
            }

            return Task.FromResult(StateHandlerResult.Success);
        }

        var category = _pendingCategories.Peek();
        if (!CharacterSelectionHelper.TryClickText(page, GetCategoryText(category), GetLeftTabsRoi()))
        {
            _logger.LogDebug("Character Development Identification: Tab not found {Category}", GetCategoryText(category));
            return Task.FromResult(StateHandlerResult.Retry);
        }

        _pendingCategories.Dequeue();
        _currentCategory = category;
        _workflowState = category == CharacterDevelopmentCategory.Talent
            ? CharacterDevelopmentState.FindTalentEntries
            : CharacterDevelopmentState.ReadCategory;
        return Task.FromResult(StateHandlerResult.Success);
    }

    [StateHandler(CharacterDevelopmentState.PrepareNextCharacter, RetryTimeout = 12000, RetryInterval = 300, TransitionTimeout = 5000)]
    private Task<StateHandlerResult> HandlePrepareNextCharacter(BvPage page)
    {
        PrepareCharacter(_characterIndex + 1);
        _workflowState = CharacterDevelopmentState.OpenCharacterList;
        return Task.FromResult(StateHandlerResult.Success);
    }

    [StateHandler(CharacterDevelopmentState.ReadCategory, RetryTimeout = 12000, RetryInterval = 300, TransitionTimeout = 3000)]
    private async Task<StateHandlerResult> HandleReadCategory(BvPage page)
    {
        switch (_currentCategory)
        {
            case CharacterDevelopmentCategory.Attribute:
                await ReadAttribute();
                break;
            case CharacterDevelopmentCategory.Weapon:
                await ReadWeapon();
                break;
            default:
                throw new InvalidOperationException($"Unable to read category {_currentCategory}.");
        }

        _workflowState = CharacterDevelopmentState.SwitchCategory;
        return StateHandlerResult.Success;
    }

    [StateHandler(CharacterDevelopmentState.FindTalentEntries, RetryTimeout = 12000, RetryInterval = 300, TransitionTimeout = 3000)]
    private Task<StateHandlerResult> HandleFindTalentEntries(BvPage page)
    {
        using var capture = _runtime.CaptureToRectArea();
        if (!TryFindTalentPoints(capture, out var points))
        {
            return Task.FromResult(StateHandlerResult.Retry);
        }

        _talentPoints = points;
        _talentIndex = 0;
        _readTalentTypes.Clear();
        _workflowState = CharacterDevelopmentState.OpenTalent;
        return Task.FromResult(StateHandlerResult.Success);
    }

    [StateHandler(CharacterDevelopmentState.OpenTalent, RetryTimeout = 12000, RetryInterval = 300, TransitionTimeout = 5000)]
    private Task<StateHandlerResult> HandleOpenTalent(BvPage page)
    {
        if (_talentIndex < 0 || _talentIndex >= _talentPoints.Count)
        {
            throw new InvalidOperationException("The talent click position index is out of bounds.");
        }

        using var capture = _runtime.CaptureToRectArea();
        var point = _talentPoints[_talentIndex];
        capture.ClickTo(point.X, point.Y);
        _workflowState = CharacterDevelopmentState.ReadTalent;
        return Task.FromResult(StateHandlerResult.Success);
    }

    [StateHandler(CharacterDevelopmentState.ReadTalent, RetryTimeout = 12000, RetryInterval = 300, TransitionTimeout = 5000)]
    private async Task<StateHandlerResult> HandleReadTalent(BvPage page)
    {
        var (type, level, hasBonus) = await ReadTalentDetailWithRetry();

        if (!_readTalentTypes.Add(type))
        {
            return StateHandlerResult.Retry;
        }

        ApplyTalentResult(CurrentResult, type, level, hasBonus);

        _talentIndex++;
        if (_talentIndex < _talentPoints.Count)
        {
            _workflowState = CharacterDevelopmentState.OpenTalent;
        }
        else
        {
            if (!_readTalentTypes.SetEquals([AttackTalentType, SkillTalentType, BurstTalentType]))
            {
                throw new InvalidOperationException("The three talents of normal attack, elemental combat skills and elemental burst cannot be fully identified.");
            }

            InputHub.Foreground.Keyboard.KeyPress(User32.VK.VK_ESCAPE);
            _workflowState = CharacterDevelopmentState.SwitchCategory;
        }

        return StateHandlerResult.Success;
    }

    [StateHandler(CharacterDevelopmentState.ReturnMainUi, RetryTimeout = 15000, RetryInterval = 500, TransitionTimeout = 7000)]
    private async Task<StateHandlerResult> HandleReturnMainUi(BvPage page)
    {
        await _returnMainUiTask.Start(_ct);
        _workflowState = CharacterDevelopmentState.Completed;
        return StateHandlerResult.Success;
    }

    #endregion

    private bool IsCharacterOverview(ImageRegion capture)
    {
        return HasTemplate(capture, _assets.MenuRo);
    }

    private bool IsCharacterList(ImageRegion capture)
    {
        return HasTemplate(capture, _assets.FilterRo);
    }

    private static bool HasTemplate(ImageRegion capture, RecognitionObject recognitionObject)
    {
        using var region = capture.Find(recognitionObject);
        return region.IsExist();
    }

    private bool TryClickTemplate(RecognitionObject recognitionObject)
    {
        using var capture = _runtime.CaptureToRectArea();
        return TryClickTemplate(capture, recognitionObject);
    }

    private static bool TryClickTemplate(ImageRegion capture, RecognitionObject recognitionObject)
    {
        using var region = capture.Find(recognitionObject);
        if (!region.IsExist())
        {
            return false;
        }

        region.Click();
        return true;
    }

    private bool IsCategoryActive(ImageRegion capture, CharacterDevelopmentCategory category)
    {
        using var leftRegion = capture.DeriveCrop(GetLeftTabsRoi());
        using var hsv = leftRegion.SrcMat.CvtColor(ColorConversionCodes.BGR2HSV);
        using var mask = new Mat();
        Cv2.InRange(hsv, new Scalar(0, 0, 243), new Scalar(30, 19, 249), mask);
        using var binary = mask.CvtColor(ColorConversionCodes.GRAY2BGR);
        var ocrResult = OcrFactory.Paddle.OcrResult(binary);
        var categoryText = GetCategoryText(category);
        var matched = ocrResult.Regions.Any(region => region.Text.Contains(categoryText, StringComparison.Ordinal));
        return matched;
    }

    private bool IsTalentDetail(ImageRegion capture)
    {
        var text = OcrText(capture, Rect1080(100, 219, 125, 33));
        var matched = text.Contains("Talent introduction", StringComparison.Ordinal);
        return matched;
    }

    private async Task ReadAttribute()
    {
        var (level, limit) = await ReadLevelPairWithRetry(Rect1080(1467, 207, 172, 35), "character level");
        CurrentResult.Level = level;
        CurrentResult.LevelLimit = limit;
    }

    private async Task ReadWeapon()
    {
        var weaponName = await ReadWeaponNameWithRetry();
        var (level, limit) = await ReadLevelPairWithRetry(Rect1080(1464, 319, 147, 73), "Weapon level");
        CurrentResult.WeaponName = weaponName;
        CurrentResult.WeaponLevel = level;
        CurrentResult.WeaponLevelLimit = limit;
    }

    /// <summary>
    /// Read the level text repeatedly until the parsed "current level/level upper limit" is consistent three times in a row.
    /// </summary>
    private async Task<(int Level, int Limit)> ReadLevelPairWithRetry(Rect roi, string fieldName)
    {
        var stableValues = new StableValueAccumulator<(int Level, int Limit)>(RequiredStableOcrCount);
        var lastText = string.Empty;
        for (var attempt = 1; attempt <= MaxOcrAttempts; attempt++)
        {
            using var capture = _runtime.CaptureToRectArea();
            lastText = OcrText(capture, roi);
            if (TryParseLevelPair(lastText, out var level, out var limit))
            {
                var isStable = stableValues.Add((level, limit));
                if (isStable)
                {
                    return (level, limit);
                }
            }
            else
            {
                stableValues.Reset();
                _logger.LogDebug("角色养成识别：{FieldName} OCR 第 {Attempt}/{MaxAttempts} 次解析失败，结果={Text}",
                    fieldName, attempt, MaxOcrAttempts, lastText);
            }

            if (attempt < MaxOcrAttempts)
            {
                await _runtime.Delay(OcrRetryDelayMilliseconds, _ct);
            }
        }

        throw new InvalidOperationException(
            $"{fieldName} OCR has not reached consistency for {RequiredStableOcrCount} consecutive times within {MaxOcrAttempts} times." +
            $"Maximum number of consecutive times={stableValues.MaxConsecutiveCount}, last result={lastText}");
    }

    /// <summary>
    /// Repeat the OCR weapon name, and first correct the error through the standard weapon table; the corrected name will be consistent for three consecutive times before returning.
    /// </summary>
    private async Task<string> ReadWeaponNameWithRetry()
    {
        var stableNames = new StableValueAccumulator<string>(RequiredStableOcrCount);
        var lastOcrText = string.Empty;
        var lastMatchedName = string.Empty;
        for (var attempt = 1; attempt <= MaxOcrAttempts; attempt++)
        {
            using var capture = _runtime.CaptureToRectArea();
            lastOcrText = OcrText(
                capture,
                Rect1080(1465, 132, 346, 42)).Trim();
            if (string.IsNullOrWhiteSpace(lastOcrText))
            {
                stableNames.Reset();
                _logger.LogDebug("角色养成识别：武器名称 OCR 第 {Attempt}/{MaxAttempts} 次结果为空",
                    attempt, MaxOcrAttempts);
            }
            else
            {
                var weaponType = _pendingWeaponType
                                 ?? throw new InvalidOperationException("Character development identification: The current character's weapon type has not been initialized yet.");
                var match = WeaponNameMatcher.Match(lastOcrText, weaponType);
                lastMatchedName = match.Name;
                _logger.LogDebug(
                    "角色养成识别：武器名称 OCR 第 {Attempt}/{MaxAttempts} 次原文={OcrText}，候选={MatchedName}，编辑距离={Distance}，可信={IsReliable}",
                    attempt, MaxOcrAttempts, lastOcrText, match.Name, match.Distance, match.IsReliable);
                if (!match.IsReliable)
                {
                    stableNames.Reset();
                }
                else
                {
                    var isStable = stableNames.Add(match.Name);
                    if (isStable)
                    {
                        return match.Name;
                    }
                }
            }

            if (attempt < MaxOcrAttempts)
            {
                await _runtime.Delay(OcrRetryDelayMilliseconds, _ct);
            }
        }

        throw new InvalidOperationException(
            $"The weapon name OCR has not been consistent for {RequiredStableOcrCount} consecutive times within {MaxOcrAttempts} times." +
            $"Maximum number of consecutive times={stableNames.MaxConsecutiveCount}, last original text={lastOcrText}, last match={lastMatchedName}");
    }

    private bool TryFindTalentPoints(ImageRegion capture, out List<Point> points)
    {
        var roi = GetTalentListRoi(capture);
        var regions = capture.FindMulti(RecognitionObject.Ocr(roi));
        try
        {
            var candidates = regions
                .Where(region => region.Text.Contains("Lv", StringComparison.OrdinalIgnoreCase))
                .OrderBy(region => region.Y + region.Height / 2)
                .ToList();
            var minDistance = Math.Max(1, (int)Math.Round(30 * _assetScale));
            points = [];
            foreach (var region in candidates)
            {
                var center = new Point(region.X + region.Width / 2, region.Y + region.Height / 2);
                if (points.All(existing => Math.Abs(existing.Y - center.Y) > minDistance))
                {
                    points.Add(center);
                }
            }

            if (points.Count != 3)
            {
                points = [];
                return false;
            }

            points = points.OrderBy(point => point.Y).ToList();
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

    /// <summary>
    /// Parse the talent type, display level and zodiac bonus mark from a frame of talent details page.
    /// </summary>
    /// <remarks>The three items form an indivisible stability comparison unit and cannot rely on the order of talent clicks. </remarks>
    private bool TryReadTalentDetail(ImageRegion capture, out string type, out int level, out bool hasBonus)
    {
        type = NormalizeTalentType(OcrText(capture, Rect1080(242, 13, 98, 36)));
        level = 0;
        hasBonus = false;
        if (string.IsNullOrEmpty(type))
        {
            return false;
        }

        var levelText = OcrText(capture, Rect1080(256, 168, 66, 25));
        if (!TryParseTalentLevel(levelText, out level))
        {
            return false;
        }

        var bonusText = OcrText(capture, Rect1080(35, 285, 146, 30));
        hasBonus = HasTalentBonus(bonusText);
        return true;
    }

    /// <summary>
    /// Read the talent details repeatedly until the type, level, and HasBonus triplet are consistent three times in a row.
    /// </summary>
    private async Task<(string Type, int Level, bool HasBonus)> ReadTalentDetailWithRetry()
    {
        var stableValues = new StableValueAccumulator<(string Type, int Level, bool HasBonus)>(RequiredStableOcrCount);
        var lastResult = "<解析失败>";
        for (var attempt = 1; attempt <= MaxOcrAttempts; attempt++)
        {
            using var capture = _runtime.CaptureToRectArea();
            if (TryReadTalentDetail(capture, out var type, out var level, out var hasBonus))
            {
                var value = (type, level, hasBonus);
                lastResult = $"{type}, Lv.{level}, HasBonus={hasBonus}";
                var isStable = stableValues.Add(value);
                if (isStable)
                {
                    return value;
                }
            }
            else
            {
                stableValues.Reset();
                lastResult = "<解析失败>";
                _logger.LogDebug("角色养成识别：天赋详情 OCR 第 {Attempt}/{MaxAttempts} 次解析失败",
                    attempt, MaxOcrAttempts);
            }

            if (attempt < MaxOcrAttempts)
            {
                await _runtime.Delay(OcrRetryDelayMilliseconds, _ct);
            }
        }

        throw new InvalidOperationException(
            $"Talent details OCR has not reached consistency for {RequiredStableOcrCount} consecutive times within {MaxOcrAttempts} times." +
            $"Maximum number of consecutive times={stableValues.MaxConsecutiveCount}, last result={lastResult}");
    }

    internal static string NormalizeTalentType(string text)
    {
        if (text.Contains(AttackTalentType, StringComparison.Ordinal))
        {
            return AttackTalentType;
        }

        if (text.Contains(SkillTalentType, StringComparison.Ordinal))
        {
            return SkillTalentType;
        }

        if (text.Contains(BurstTalentType, StringComparison.Ordinal))
        {
            return BurstTalentType;
        }

        return string.Empty;
    }

    internal static bool TryParseTalentLevel(string text, out int level)
    {
        level = 0;
        var match = NumberRegex.Match(text);
        return match.Success
               && int.TryParse(match.Value, out level)
               && level > 0;
    }

    internal static bool HasTalentBonus(string text)
    {
        return TalentBonusRegex.IsMatch(text);
    }

    internal static void ApplyTalentResult(CharacterDevelopmentResult result, string type, int level, bool hasBonus)
    {
        ArgumentNullException.ThrowIfNull(result);
        switch (type)
        {
            case AttackTalentType:
                result.AttackLevel = level;
                result.AttackHasBonus = hasBonus;
                break;
            case SkillTalentType:
                result.SkillLevel = level;
                result.SkillHasBonus = hasBonus;
                break;
            case BurstTalentType:
                result.BurstLevel = level;
                result.BurstHasBonus = hasBonus;
                break;
            default:
                throw new InvalidOperationException($"Unknown talent type: {type}");
        }
    }

    internal static (int Level, int Limit) ParseLevelPair(string text, string fieldName)
    {
        if (!TryParseLevelPair(text, out var level, out var limit))
        {
            throw new InvalidOperationException($"Unable to resolve grade: {text} from {fieldName} OCR result");
        }

        return (level, limit);
    }

    internal static bool TryParseLevelPair(string text, out int level, out int limit)
    {
        level = 0;
        limit = 0;
        var matches = NumberRegex.Matches(text);
        return matches.Count >= 2
               && int.TryParse(matches[0].Value, out level)
               && int.TryParse(matches[1].Value, out limit)
               && level > 0
               && limit > 0;
    }

    private static string OcrText(ImageRegion capture, Rect roi)
    {
        var safeRoi = roi.ClampTo(capture.Width, capture.Height);
        if (safeRoi.Width <= 0 || safeRoi.Height <= 0)
        {
            return string.Empty;
        }

        using var region = capture.DeriveCrop(safeRoi);
        return OcrFactory.Paddle.OcrResult(region.SrcMat).Text.Trim();
    }

    private Rect Rect1080(int x, int y, int width, int height)
    {
        return new Rect(
            (int)Math.Round(x * _assetScale),
            (int)Math.Round(y * _assetScale),
            (int)Math.Round(width * _assetScale),
            (int)Math.Round(height * _assetScale));
    }

    private Rect GetLeftTabsRoi()
    {
        var captureRect = _runtime.SystemInfo.ScaleMax1080PCaptureRect;
        return new Rect(0, 0, (int)(captureRect.Width * 0.2), captureRect.Height);
    }

    private static Rect GetTalentListRoi(ImageRegion capture)
    {
        var x = (int)(capture.Width * 0.8);
        return new Rect(x, 0, capture.Width - x, capture.Height);
    }

    private static string GetCategoryText(CharacterDevelopmentCategory category)
    {
        return category switch
        {
            CharacterDevelopmentCategory.Attribute => "property",
            CharacterDevelopmentCategory.Weapon => "arms",
            CharacterDevelopmentCategory.Talent => "talent",
            _ => throw new ArgumentOutOfRangeException(nameof(category), category, "Unknown role information classification.")
        };
    }
}
