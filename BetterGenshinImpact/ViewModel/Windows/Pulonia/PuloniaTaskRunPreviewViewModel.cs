using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.ViewModel.Pages.Pulonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterGenshinImpact.ViewModel.Windows.Pulonia;

/// <summary>
/// Run preview window: predict this execution item by item according to the current configuration of the plan or skip it. You can clear the CD record of the selected route and start execution directly.
/// Prediction is completed by PreviewAsync of the task service, and the same snapshot rules and status determination are used as the submission run.
/// </summary>
public partial class PuloniaTaskRunPreviewViewModel : ObservableObject
{
    /// <summary>Edit session: Save drafts, forecasts and clear records. </summary>
    private readonly PuloniaPlanEditingSession _session;

    /// <summary>Plan to preview. </summary>
    private readonly PuloniaTaskPlanDocumentViewModel _document;

    /// <summary>Task type display name. </summary>
    private readonly IReadOnlyDictionary<string, string> _typeNames;

    /// <summary>All nodes in the latest prediction. </summary>
    private IReadOnlyList<PuloniaTaskRunPreviewItemViewModel> _allItems = [];

    /// <summary>The account ID selected according to the scheduled running account settings (Coordinated Design 5.6, excluding temporary selection); empty when the session has not read the account directory. </summary>
    private readonly string? _planAccountId;

    /// <summary>Account name selected according to plan settings, used for temporary viewing of other accounts. </summary>
    private readonly string? _planAccountName;

    /// <summary>The account ID currently selected in the "CD by Account" drop-down box; after the prediction is completed, it will be synchronized to the account actually read. </summary>
    private string? _selectedAccountId;

    /// <summary>Forecast version; when re-forecasting after changing the account selection, the earlier results will no longer be written into the list. </summary>
    private int _loadGeneration;

    /// <summary>Window title. </summary>
    public string Title => $"Preview this execution · {_document.Name}";

    /// <summary>The currently displayed node. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    private IReadOnlyList<PuloniaTaskRunPreviewItemViewModel> _items = [];

    /// <summary> Summary description. </summary>
    [ObservableProperty] private string _summaryText = "Preparing for preview with current configuration...";

    /// <summary>The reason why the preparation failed, for example, the resource needs to be confirmed and updated first. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _errorText;

    /// <summary>Preparing for preview. </summary>
    [ObservableProperty] private bool _isLoading;

    /// <summary>Only show nodes that will be skipped. </summary>
    [ObservableProperty] private bool _showSkippedOnly;

    /// <summary>Is there any preparation error? </summary>
    public bool HasError => !string.IsNullOrEmpty(ErrorText);

    /// <summary>The list is empty. </summary>
    public bool IsEmpty => Items.Count == 0;

    /// <summary>Whether the user chooses to start execution; it is read from the page after the window is closed. </summary>
    public bool StartRequested { get; private set; }

    /// <summary>
    /// Temporarily view the account ID of the route CD; when empty, select the scheduled run account setting (either the specified account or the current account of this instance). Only affects the display of this window.
    /// </summary>
    public string? PreviewAccountId { get; set; }

    /// <summary> "CD by Account" option: The order of each account in the account directory is consistent with the account list. </summary>
    public IReadOnlyList<PuloniaCooldownFilterOption> AccountOptions { get; }

    /// <summary> Whether to display “CD by account”: Displayed when the account directory has multiple accounts. </summary>
    public bool ShowAccountSelector => AccountOptions.Count > 1;

    /// <summary>
    /// This window predicts the route CD according to which account. Set <see cref="PreviewAccountId"/> after changing the selection and re-forecast; restore the default when selecting the account selected by plan settings.
    /// It only affects this window and does not modify the display, schedule and instance settings of the task schedule page.
    /// </summary>
    public string? SelectedAccountId
    {
        get => _selectedAccountId;
        set
        {
            // When the drop-down box rebuilds the options, null will be written back first, and the predicted account cannot be changed accordingly.
            if (value is null || value == _selectedAccountId)
                return;
            _selectedAccountId = value;
            PreviewAccountId = value == _planAccountId ? null : value;
            NotifyAccountChanged();
            // Re-prediction by command: When re-selecting in prediction, the last one shall prevail (see the version judgment of LoadAsync)
            LoadCommand.Execute(null);
        }
    }

    /// <summary>Instructions when temporarily viewing other accounts; null when setting forecasts on a schedule. </summary>
    public string? AccountNotice => PreviewAccountId is not null && _planAccountName is not null
        ? $"Only the display of this window is changed. After starting execution, still press '{_planAccountName}' to judge."
        : null;

    /// <summary>Whether to display instructions for temporary viewing. </summary>
    public bool HasAccountNotice => AccountNotice is not null;

    /// <summary>Request to close the window. </summary>
    public event EventHandler? CloseRequested;

    /// <summary>
    /// Create a preview; "CD by Account" defaults to the account where the route CD is currently displayed on the mission schedule page (including the temporary selection of the page).
    /// </summary>
    /// <param name="session">Edit session. </param>
    /// <param name="document">Plan to preview. </param>
    public PuloniaTaskRunPreviewViewModel(PuloniaPlanEditingSession session, PuloniaTaskPlanDocumentViewModel document)
    {
        _session = session;
        _document = document;
        _typeNames = session.TaskService.Definitions.ToDictionary(item => item.TaskType, item => item.DisplayName, StringComparer.Ordinal);
        // The account option takes the account directory recently read in the session; when the page temporarily views other accounts, this window also starts from that account.
        AccountOptions = session.CooldownAccountProfiles.Select(account => new PuloniaCooldownFilterOption(account.Id, account.Name))
            .ToArray();
        var planAccount = session.GetDefaultCooldownAccount(document);
        _planAccountId = planAccount?.Id;
        _planAccountName = planAccount?.Name;
        _selectedAccountId = session.GetCooldownAccount(document)?.Id;
        PreviewAccountId = _selectedAccountId == _planAccountId ? null : _selectedAccountId;
    }

    /// <summary>Save unsaved modifications and predict according to the saved configuration; when failure occurs, the reason is displayed and no pop-up window is displayed. </summary>
    [RelayCommand]
    private async Task LoadAsync()
    {
        var generation = ++_loadGeneration;
        IsLoading = true;
        ErrorText = null;
        try
        {
            // 1. To predict and read the saved plan, complete the automatic saving first.
            if (_document.IsDirty && !await _session.SaveDocumentAsync(_document))
            {
                if (generation != _loadGeneration) return;
                ErrorText = "The plan failed to save and cannot be previewed according to the current configuration.";
                return;
            }
            // 2. Prepare snapshots in the same way as submission and make judgments one by one
            var preview = await _session.TaskService.PreviewAsync(new PuloniaTaskRequest { PlanId = _document.Id, Source = "ui" },
                PreviewAccountId);
            // The account was changed during the forecast period: forecasts starting later will prevail.
            if (generation != _loadGeneration) return;
            // The drop-down box displays the accounts actually read (when the session has not read the account directory, the initial selected value may be empty)
            if (_selectedAccountId != preview.AccountId)
            {
                _selectedAccountId = preview.AccountId;
                NotifyAccountChanged();
            }
            var now = DateTimeOffset.UtcNow;
            _allItems = preview.Items.Select((item, index) => new PuloniaTaskRunPreviewItemViewModel(item, index + 1,
                _typeNames.GetValueOrDefault(item.TaskType) ?? item.TaskType, preview.AccountId, now)).ToArray();
            SummaryText = $"Expected to perform {preview.ExecuteCount} items · Skip {preview.CooldownSkipCount} items due to route CD"
                          + (preview.UnmatchedCount > 0 ? $"· {preview.UnmatchedCount} routes do not recognize refresh rules (will be executed)" : string.Empty)
                          + $"（{PuloniaCooldownText.Account(preview.AccountName)}）"
                          + (preview.AccountNotice is { } notice ? "\n" + notice : string.Empty);
            ApplyFilter();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (generation != _loadGeneration) return;
            // If the preparation fails (the resource needs to be updated, the reference is missing, the plan is invalid, the selected account has been deleted, etc.), the reason will only be displayed in the window without interrupting the page.
            _allItems = [];
            ApplyFilter();
            SummaryText = "Unable to preview.";
            ErrorText = ex.Message;
        }
        finally
        {
            if (generation == _loadGeneration) IsLoading = false;
        }
    }

    /// <summary>The selected value of "CD by account" or the notification interface after temporarily viewing the status change. </summary>
    private void NotifyAccountChanged()
    {
        OnPropertyChanged(nameof(SelectedAccountId));
        OnPropertyChanged(nameof(AccountNotice));
        OnPropertyChanged(nameof(HasAccountNotice));
    }

    /// <summary>Clear the route CD record of the selected node and re-predict. </summary>
    /// <param name="selected">The selected item in the list. </param>
    [RelayCommand]
    private async Task ClearSelectedAsync(IList? selected)
    {
        var keys = selected?.OfType<PuloniaTaskRunPreviewItemViewModel>().Select(item => item.CooldownKey)
            .OfType<PuloniaCooldownRecordKey>().Distinct().ToArray() ?? [];
        if (keys.Length == 0)
        {
            ErrorText = "The selected item has no route CD records.";
            return;
        }
        if (await _session.ClearCooldownRecordsAsync(keys, "Select route") > 0)
            await LoadAsync();
    }

    /// <summary>Close preview and start executing this plan. </summary>
    [RelayCommand]
    private void Start()
    {
        StartRequested = true;
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Update the list after filtering changes. </summary>
    partial void OnShowSkippedOnlyChanged(bool value) => ApplyFilter();

    /// <summary> Filter by "See only Skip". </summary>
    private void ApplyFilter()
        => Items = ShowSkippedOnly ? _allItems.Where(item => item.IsSkipped).ToArray() : _allItems;
}

/// <summary>
/// A row in the run preview: serial number, name, type, predicted result and reason.
/// </summary>
public sealed class PuloniaTaskRunPreviewItemViewModel
{
    /// <summary>The sequence number in the execution sequence. </summary>
    public int Index { get; }

    /// <summary>Node name. </summary>
    public string Name { get; }

    /// <summary>Task type display name. </summary>
    public string TypeText { get; }

    /// <summary>Prediction result text. </summary>
    public string OutcomeText { get; }

    /// <summary> Reasons and rules explained. </summary>
    public string DetailText { get; }

    /// <summary>Whether it is skipped due to route CD. </summary>
    public bool IsSkipped { get; }

    /// <summary>Whether prompt is needed (refresh rule not recognized). </summary>
    public bool IsCaution { get; }

    /// <summary>Is it closed? </summary>
    public bool IsDisabled { get; }

    /// <summary>Clearable completion record (preview account and route); empty when there is no record. </summary>
    public PuloniaCooldownRecordKey? CooldownKey { get; }

    /// <summary>Create a row. </summary>
    /// <param name="item">Prediction item. </param>
    /// <param name="index">The sequence number in the execution sequence. </param>
    /// <param name="typeText">Task type display name. </param>
    /// <param name="accountId">Preview the account ID of the completed record. </param>
    /// <param name="now">Prediction time. </param>
    public PuloniaTaskRunPreviewItemViewModel(PuloniaTaskRunPreviewItem item, int index, string typeText, string accountId,
        DateTimeOffset now)
    {
        Index = index;
        Name = item.Name;
        TypeText = typeText;
        IsDisabled = item.Outcome == PuloniaTaskPreviewOutcome.Disabled;
        IsSkipped = item.Outcome is PuloniaTaskPreviewOutcome.CoolingDown or PuloniaTaskPreviewOutcome.Completed
            or PuloniaTaskPreviewOutcome.RepeatedInRun;
        IsCaution = item.Outcome == PuloniaTaskPreviewOutcome.Execute
                    && item.Cooldown?.State == PuloniaRouteCooldownState.Unmatched;
        if (item.Rule is { } refreshRule && item.Cooldown?.Completion is not null)
            CooldownKey = new PuloniaCooldownRecordKey(accountId, refreshRule.FileIdentity);
        var rule = item.Rule is { } p ? $"{p.MaterialName ?? "Not recognized"} · {p.Description}" : string.Empty;
        (OutcomeText, DetailText) = item.Outcome switch
        {
            PuloniaTaskPreviewOutcome.Disabled => ("Closed", "The node itself or the parent group is closed."),
            PuloniaTaskPreviewOutcome.CoolingDown when item.Cooldown?.NextEligibleAt is { } next =>
                ("Skip · CD", $"Executable next time: {PuloniaCooldownText.Next(next, now)} · {rule}"),
            PuloniaTaskPreviewOutcome.Completed => ("Skip · Completed", "The one-time route was executed successfully and is no longer automatically executed."),
            PuloniaTaskPreviewOutcome.RepeatedInRun =>
                ("Skip · Repeat this time", $"It is the same route file as '{item.RepeatedTaskName}'. It will be skipped after the previous one is successful."),
            _ when item.Rule is null => ("implement", string.Empty),
            _ when IsCaution => ("implement", "Refresh rule not recognized: will not be skipped after success, you can select a custom cycle in the sharing settings."),
            _ when item.Cooldown?.LastSuccessAt is { } last => ("implement", $"Last successful {PuloniaCooldownText.Time(last)}, now executable · {rule}"),
            _ => ("implement", rule)
        };
    }
}
