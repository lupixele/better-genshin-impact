using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.Common.Resin;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Resin;

/// <summary>Draft of award-winning resin settings; switching display does not lose value, and exhaustion confirmation is completed through replaceable asynchronous delegation. </summary>
public partial class ResinUsageEditorViewModel : ObservableObject, IResinSettingsDialogContent
{
    /// <summary>Mission capabilities. </summary>
    private readonly ResinUsageCapability _capability;
    /// <summary>The confirmation entrance provided by the view layer does not create a window in the VM. </summary>
    private readonly Func<ResinConfirmation, Task<bool>> _confirm;
    /// <summary>Keep the old gears that cannot be displayed in the options, and the invalid settings will not be silently changed when opening them. </summary>
    private readonly OriginalResinTier _initialTier;
    /// <summary>Edited version of each line switch to prevent old confirmations from overwriting subsequent edits by the user. </summary>
    private readonly Dictionary<ResinKind, int> _toggleVersions = new();
    /// Edit the version in <summary> mode to invalidate the confirmation issued before switching modes. </summary>
    private int _modeVersion;
    /// <summary>Suppress confirmation during rollback or recovery to avoid attribute notification reentry. </summary>
    private bool _restoring;
    /// <summary>The number of waiting confirmations; the draft cannot be submitted before confirmation is completed. </summary>
    private int _pendingConfirmations;
    /// <summary>Serial confirmation chain to avoid overlap of multiple asynchronous confirmation windows. </summary>
    private Task _confirmationTask = Task.CompletedTask;

    /// <summary>Current usage. </summary>
    [ObservableProperty] private ResinUsageMode _mode;
    /// <summary>Total number of successful reward claims; reserved when hidden. </summary>
    [ObservableProperty] private int _runCount;
    /// <summary>The current original gear option. </summary>
    [ObservableProperty] private ResinTierChoice? _selectedTier;

    /// <summary>Create four fixed lines after copying the current settings, and subscribe to the editing event only after all initialization is completed. </summary>
    public ResinUsageEditorViewModel(string taskName, ResinUsageCapability capability, ResinUsage current,
        Func<ResinConfirmation, Task<bool>> confirm)
    {
        _capability = capability;
        _confirm = confirm;
        Title = $"Resin usage · {taskName}";
        _mode = current.Mode;
        _runCount = current.RunCount;
        _initialTier = current.OriginalTier;
        TierChoices = capability.Tiers.Select(tier => new ResinTierChoice(tier, ResinUsageText.TierDisplayName(tier))).ToArray();
        _selectedTier = TierChoices.FirstOrDefault(choice => choice.Tier == current.OriginalTier);
        Kinds = ResinKinds.InOrder.Select(kind => new ResinKindRowViewModel(kind, current.Allowed[kind], current.Counts[kind])).ToArray();
        foreach (var row in Kinds)
        {
            _toggleVersions[row.Kind] = 0;
            row.PropertyChanged += OnKindChanged;
        }
        RefreshPresentation();
    }

    /// <inheritdoc />
    public string Title { get; }
    /// <summary>The four elements of concentration, originality, moment and fragility in fixed order. </summary>
    public IReadOnlyList<ResinKindRowViewModel> Kinds { get; }
    /// <summary>The gear options supported by the task. </summary>
    public IReadOnlyList<ResinTierChoice> TierChoices { get; }
    /// <summary>The gear level has only one option and cannot be edited. </summary>
    public bool IsTierEditable => _capability.Tiers.Count > 1;
    /// <summary>The mission-specific meaning of the default gear. This description is still retained when switching gears. </summary>
    public string TierDescription => _capability.Hints.DefaultTierDescription ?? "By default, the current level of the prize collection interface is used.";
    /// <summary>Swipe to the exhausted radio-select state; single-select cancellation does not reverse the switching mode. </summary>
    public bool IsExhaustMode { get => Mode == ResinUsageMode.Exhaust; set { if (value) Mode = ResinUsageMode.Exhaust; } }
    /// <summary>Specifies the single-select status of the number of times to claim the prize. </summary>
    public bool IsRunCountMode { get => Mode == ResinUsageMode.RunCount; set { if (value) Mode = ResinUsageMode.RunCount; } }
    /// <summary>Radio selection status specified separately by resin. </summary>
    public bool IsPerTypeMode { get => Mode == ResinUsageMode.PerType; set { if (value) Mode = ResinUsageMode.PerType; } }
    /// <summary>Whether the task supports refreshing until exhausted. </summary>
    public bool IsExhaustModeEnabled => _capability.Modes.Contains(ResinUsageMode.Exhaust);
    /// <summary>Whether the task supports a specified number of times to receive rewards. </summary>
    public bool IsRunCountModeEnabled => _capability.Modes.Contains(ResinUsageMode.RunCount);
    /// <summary>Whether the task supports specifying separately by resin. </summary>
    public bool IsPerTypeModeEnabled => _capability.Modes.Contains(ResinUsageMode.PerType);
    /// <summary>Depletion method description. </summary>
    public string ExhaustModeDescription => ResinUsageText.ModeDescription(ResinUsageMode.Exhaust, _capability);
    /// <summary>Total times mode description. </summary>
    public string RunCountModeDescription => ResinUsageText.ModeDescription(ResinUsageMode.RunCount, _capability);
    /// <summary> Specify method description or unavailability reasons respectively. </summary>
    public string PerTypeModeDescription => ResinUsageText.ModeDescription(ResinUsageMode.PerType, _capability);
    /// <summary>The total number of prizes received is only displayed in the specified number of times. </summary>
    public bool ShowRunCount => Mode == ResinUsageMode.RunCount;
    /// <summary>Current resin group title. </summary>
    public string KindsHeader => ResinUsageText.KindsHeader(Mode);
    /// <summary>Current resin group description. </summary>
    public string KindsDescription => ResinUsageText.KindsDescription(Mode);
    /// <inheritdoc />
    public string Summary => ResinUsageText.Summary(BuildValue(), _capability);
    /// <inheritdoc />
    public string? ValidationMessage => BuildValue().Validate(_capability);
    /// <inheritdoc />
    public bool CanConfirm => _pendingConfirmations == 0 && ValidationMessage is null;
    /// <summary>The current confirmation chain, for the host or test to wait for the asynchronous rollback to complete; no need to use it for normal binding. </summary>
    public Task PendingConfirmation => _confirmationTask;

    /// <summary>Construct the new value as a whole; switches, times, and hidden fields are retained as they are. </summary>
    public ResinUsage BuildValue()
    {
        var value = new ResinUsage { Mode = Mode, RunCount = RunCount, OriginalTier = SelectedTier?.Tier ?? _initialTier };
        foreach (var row in Kinds)
        {
            value.Allowed[row.Kind] = row.IsAllowed;
            value.Counts[row.Kind] = row.Count;
        }
        return value;
    }

    /// <summary>The switching mode only updates the display; when it is exhausted and there is replenished resin, a combination confirmation is performed. </summary>
    partial void OnModeChanged(ResinUsageMode value)
    {
        _modeVersion++;
        RefreshPresentation();
        if (value != ResinUsageMode.Exhaust || _restoring) return;
        var enabled = Kinds.Where(row => IsSupplement(row.Kind) && row.IsAllowed && _capability.IsSupported(row.Kind)).ToArray();
        if (enabled.Length > 0)
            QueueConfirmation(new("Brush until the resin is exhausted", ResinUsageText.SwitchToExhaustMessage(enabled.Select(row => row.Kind))), enabled);
    }

    /// <summary>Recheck and update the summary after the total number of times changes. </summary>
    partial void OnRunCountChanged(int value) => RefreshValue();
    /// <summary>Recheck and update the summary after the gear change. </summary>
    partial void OnSelectedTierChanged(ResinTierChoice? value) => RefreshValue();

    /// <summary>Only monitors switches and times of editing; displaying attribute notifications will not trigger confirmation. </summary>
    private void OnKindChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not ResinKindRowViewModel row || e.PropertyName is not (nameof(row.IsAllowed) or nameof(row.Count))) return;
        if (e.PropertyName == nameof(row.IsAllowed))
        {
            _toggleVersions[row.Kind]++;
            // The locked row cannot be closed by subsequent editing; the initialization is copied directly, the imported value is retained and its problems are prompted by unified verification.
            if (!_restoring && _capability.LockedKind == row.Kind && !row.IsAllowed)
            {
                RestoreAllowed(row, true);
            }
            else if (!_restoring && Mode == ResinUsageMode.Exhaust && IsSupplement(row.Kind)
                && row.IsAllowed && _capability.IsSupported(row.Kind))
            {
                QueueConfirmation(new($"Use {row.DisplayName}",
                    ResinUsageText.EnableSupplementMessage(row.Kind, _capability.Kinds[row.Kind])), [row]);
            }
        }
        RefreshValue();
    }

    /// <summary>Suppress recursive confirmation when restoring the switch, and still retain normal attribute notification and verification. </summary>
    private void RestoreAllowed(ResinKindRowViewModel row, bool allowed)
    {
        _restoring = true;
        try { row.IsAllowed = allowed; }
        finally { _restoring = false; }
    }

    /// <summary>Supplementary resin fixation for whiskers and brittleness. </summary>
    private static bool IsSupplement(ResinKind kind) => kind is ResinKind.Transient or ResinKind.Fragile;

    /// <summary>Confirm the serial queue and retain the edited version at that time; the switch is displayed as turned on first and cannot be submitted during the waiting period. </summary>
    private void QueueConfirmation(ResinConfirmation confirmation, IReadOnlyList<ResinKindRowViewModel> affected)
    {
        var snapshot = affected.Select(row => (Row: row, Version: _toggleVersions[row.Kind])).ToArray();
        _pendingConfirmations++;
        OnPropertyChanged(nameof(CanConfirm));
        _confirmationTask = ConfirmQueuedAsync(_confirmationTask, confirmation, snapshot, _modeVersion);
        OnPropertyChanged(nameof(PendingConfirmation));
    }

    /// <summary> Veto only rolls back the switches that still belong to this operation to prevent asynchronous results from overwriting subsequent switches; rolling back will not pop up the window again. </summary>
    private async Task ConfirmQueuedAsync(Task previous, ResinConfirmation confirmation,
        (ResinKindRowViewModel Row, int Version)[] snapshot, int modeVersion)
    {
        try
        {
            await previous;
            if (modeVersion != _modeVersion || Mode != ResinUsageMode.Exhaust) return;
            if (!snapshot.Any(item => item.Row.IsAllowed && _toggleVersions[item.Row.Kind] == item.Version)) return;
            if (await _confirm(confirmation)) return;
            if (modeVersion != _modeVersion || Mode != ResinUsageMode.Exhaust) return;
            foreach (var item in snapshot)
                if (item.Row.IsAllowed && _toggleVersions[item.Row.Kind] == item.Version)
                    RestoreAllowed(item.Row, false);
        }
        finally
        {
            _pendingConfirmations--;
            RefreshValue();
        }
    }

    /// <summary>Synchronize three groups of radio selections, conditional lines and four-line descriptions without changing any draft values. </summary>
    private void RefreshPresentation()
    {
        foreach (var row in Kinds) row.UpdatePresentation(Mode, _capability);
        OnPropertyChanged(nameof(IsExhaustMode));
        OnPropertyChanged(nameof(IsRunCountMode));
        OnPropertyChanged(nameof(IsPerTypeMode));
        OnPropertyChanged(nameof(ShowRunCount));
        OnPropertyChanged(nameof(KindsHeader));
        OnPropertyChanged(nameof(KindsDescription));
        RefreshValue();
    }

    /// <summary>All edits update status via the same task layer checksum text. </summary>
    private void RefreshValue()
    {
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(ValidationMessage));
        OnPropertyChanged(nameof(CanConfirm));
    }
}
