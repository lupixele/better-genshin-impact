using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Remote;
using BetterGenshinImpact.Service.Instance;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>
/// "Run on" shared by the task plan page and the new one-stop page (Coordinated Design 9.4): It is only displayed when the main instance has online sub-instances. The option is the main instance plus each online sub-instance.
/// Each item displays "Instance Name - Current Account". If there are multiple accounts in the account directory, the current account of the instance can be modified on the spot.
/// When planning to specify an account, you can only select a single one. By default, the current account selected is the instance of that account, and if there is no account, the main instance is selected. When following the current account, you can select multiple times, and by default, only the main instance is selected.
/// When submitting, each selected instance is submitted once: the main instance is added to the queue locally, and the sub-instances are issued in one step (sharing the saved revision number). The sub-instance does not display this component, and the operation is submitted to this instance.
/// </summary>
public sealed partial class PuloniaRunTargetsViewModel : ObservableObject
{
    /// <summary>Prompt when no instance is selected. </summary>
    private const string NoSelectionMessage = "Please select at least one instance.";

    /// <summary>Edit Session: Account Services and Run Submit. </summary>
    private readonly PuloniaPlanEditingSession _session;

    /// <summary>The multi-instance service of the main instance, used to subscribe to the online and offline sub-instances; it is empty in sub-instances or tests. </summary>
    private readonly InstanceService? _instances;

    /// <summary>Lists online sub-instances; only the main instance can be delivered, and it is empty when sub-instances and tests are constructed directly. </summary>
    private readonly Func<IReadOnlyList<InstanceEndpoint>>? _listChildren;

    /// <summary>Merge refresh requests from background threads (sub-instances go online and offline, account directory or current account changes). </summary>
    private readonly PuloniaCoalescedRefresh _refresh;

    /// <summary>The most recently read account directory. </summary>
    private IReadOnlyList<PuloniaGenshinAccountProfile> _accounts = [];

    /// <summary>The currently displayed plan ID; restore the default selection after changing plans. </summary>
    private string? _planId;

    /// <summary>The running account setting of the current plan: If empty, it means following the current account (multiple selections are possible), otherwise it is the specified account (single selection only). </summary>
    private string? _planAccountId;

    /// <summary>Whether the user has changed the selection; if it has not been changed, refresh and reselect according to the default rules (for example, the current account of the instance has changed). </summary>
    private bool _hasUserSelection;

    /// <summary> is being selected by this type of batch setting, and option change callbacks are not counted as user operations. </summary>
    private bool _isApplyingSelection;

    /// <summary>Refresh the version number; read results initiated earlier and completed later are discarded. </summary>
    private int _refreshVersion;

    /// <summary> Whether the page is visible and subscribed to changes. </summary>
    private bool _isActive;

    /// <summary>Option: This instance comes first, followed by online sub-instances. </summary>
    public ObservableCollection<PuloniaRunTargetOptionViewModel> Options { get; } = [];

    /// <summary>Whether the popup layer is expanded. </summary>
    [ObservableProperty] private bool _isOpen;

    /// <summary>Whether "Run on" is displayed: the main instance and there are online sub-instances. </summary>
    [ObservableProperty] private bool _isChoiceVisible;

    /// <summary>Failed to read or modify the account, no instance was selected, etc.; empty if not. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    private string _message = string.Empty;

    /// <summary>Whether there are any prompts that need to be displayed. </summary>
    public bool HasMessage => Message.Length > 0;

    /// <summary>Whether multiple selections are allowed: Multiple instances can be selected when planning to follow the current account, but only one can be selected when specifying an account. </summary>
    public bool IsMultiSelect => _planAccountId is null;

    /// <summary>The description at the top of the pop-up layer changes with the plan’s running account settings. </summary>
    public string HintText => IsMultiSelect
        ? "Plan to follow the current account: You can select multiple instances and run each instance once for the current account of the instance."
        : "The plan specifies a running account: the same account cannot run on multiple instances at the same time, only one instance can be selected.";

    /// <summary>Summary on the button when collapsed, such as "Run on: Master Instance, Yuanyuanshen · A". </summary>
    public string SummaryText => Options.Where(option => option.IsSelected).Select(option => option.InstanceName).ToArray()
        is { Length: > 0 } names
        ? "Runs on:" + string.Join("、", names)
        : "Runs on: Please select an instance";

    /// <summary>
    /// Confirmation before submission: The parameters are the plan to be run and the selected instance. Do not submit when null is returned.
    /// By default, check according to overall design 4.5 and 4.6 (<see cref="PuloniaRunTargetCheck"/>): Duplicate account, account has been occupied, current account is not determined, Yunyuan Shen cannot be switched,
    /// Switching will push other online instances offline; expand this component when the user chooses to return to modification. The test can be replaced with an implementation that does not pop up the box.
    /// </summary>
    public Func<PuloniaTaskPlanDocumentViewModel, IReadOnlyList<PuloniaRunTargetOptionViewModel>, Task<PuloniaRunTargetConfirmation?>>
        ConfirmTargetsAsync { get; set; }

    /// <summary>
    /// Created by the page: the main instance lists online sub-instances and subscribes to the online and offline sub-instances, and the sub-instances are only submitted to this instance.
    /// </summary>
    /// <param name="session">Edit session</param>
    /// <param name="instances">Multi-instance service; when empty, only submit to this instance </param>
    public PuloniaRunTargetsViewModel(PuloniaPlanEditingSession session, InstanceService? instances)
        : this(session, CreateChildSource(instances))
    {
        _instances = instances is { Context.IsRoot: true } ? instances : null;
    }

    /// <summary>
    /// Creates from the specified online subinstance source; tests use this to provide the subinstance endpoint.
    /// </summary>
    /// <param name="session">Edit session</param>
    /// <param name="listChildren">Lists online sub-instances; empty means it is not the main instance and is only submitted to this instance </param>
    internal PuloniaRunTargetsViewModel(PuloniaPlanEditingSession session, Func<IReadOnlyList<InstanceEndpoint>>? listChildren)
    {
        _session = session;
        _listChildren = listChildren;
        _refresh = new PuloniaCoalescedRefresh(RefreshAsync);
        // Pre-submit check: When there is a problem and the user chooses to return, the component will be visible and expanded, and the current account of each instance will be modified in place here.
        var check = new PuloniaRunTargetCheck(session.AccountService, session.TaskService.Definitions);
        ConfirmTargetsAsync = (document, targets) => check.ConfirmAsync(document, targets, () =>
        {
            if (IsChoiceVisible)
                IsOpen = true;
        });
        // Before reading for the first time, there is only one item for this instance and it is selected: Run and submit to this instance when the component is hidden.
        Options.Add(CreateOption(LocalKey, PuloniaInstanceKey.Describe(LocalKey), null));
        ApplyDefaultSelection();
    }

    /// <summary>The instance key of this instance. </summary>
    private string LocalKey => _session.AccountService.CurrentInstanceKey;

    /// <summary>The main instance is listed with online sub-instances; it is empty when there are sub-instances or no multi-instance service. </summary>
    /// <param name="instances">Multi-instance service</param>
    private static Func<IReadOnlyList<InstanceEndpoint>>? CreateChildSource(InstanceService? instances)
        => instances is { Context.IsRoot: true } ? () => instances.GetConnectedChildInstances() : null;

    /// <summary>
    /// Called when the page is entered: subscribe to changes in sub-instances going online and offline, account directory and current account, and re-read (get the current account written by other instances).
    /// </summary>
    public Task ActivateAsync()
    {
        if (!_isActive)
        {
            _isActive = true;
            _session.AccountService.AccountsChanged += OnAccountsChanged;
            _session.AccountService.CurrentAccountChanged += OnCurrentAccountChanged;
            if (_instances is not null)
                _instances.ConnectedInstancesChanged += OnConnectedInstancesChanged;
        }
        return RefreshAsync();
    }

    /// <summary> Called when leaving the page: Unsubscribe and close the popup layer, retaining the current selection. </summary>
    public void Deactivate()
    {
        IsOpen = false;
        if (!_isActive)
            return;
        _isActive = false;
        _session.AccountService.AccountsChanged -= OnAccountsChanged;
        _session.AccountService.CurrentAccountChanged -= OnCurrentAccountChanged;
        if (_instances is not null)
            _instances.ConnectedInstancesChanged -= OnConnectedInstancesChanged;
    }

    /// <summary>
    /// Called when the plan displayed on the page or its running account settings change: switch single selection or multi-selection, and restore the default selection according to the rules.
    /// </summary>
    /// <param name="planId">Current plan ID; empty if there is no plan</param>
    /// <param name="planAccountId">Planned running account settings; empty means following the current account </param>
    public void SetPlan(string? planId, string? planAccountId)
    {
        if (planId == _planId && planAccountId == _planAccountId)
            return;
        _planId = planId;
        _planAccountId = planAccountId;
        foreach (var option in Options)
            option.IsMultiSelect = IsMultiSelect;
        ApplyDefaultSelection();
        OnPropertyChanged(nameof(IsMultiSelect));
        OnPropertyChanged(nameof(HintText));
        if (Message == NoSelectionMessage)
            Message = string.Empty;
        OnPropertyChanged(nameof(SummaryText));
    }

    /// <summary>
    /// Reread the online sub-instances, account directories, and current accounts of each instance, and rebuild or update the options; offline selected items are removed with the options, and the defaults are restored if the selection is invalid or has not been changed by the user.
    /// </summary>
    public async Task RefreshAsync()
    {
        var version = ++_refreshVersion;

        // 1. Instance: This instance adds online sub-instances; only the main instance can be listed and delivered to sub-instances. Sub-instances that cannot recognize the instance key cannot run plans.
        var rows = new List<(string Key, string Name, InstanceEndpoint? Endpoint)>
            { (LocalKey, PuloniaInstanceKey.Describe(LocalKey), null) };
        foreach (var endpoint in _listChildren?.Invoke() ?? [])
        {
            if (endpoint.InstanceType == BetterGiInstanceType.Primary
                || PuloniaRunDispatcher.TryGetInstanceKey(endpoint) is not { } key
                || rows.Any(row => row.Key == key))
                continue;
            rows.Add((key, PuloniaRunDispatcher.Describe(endpoint), endpoint));
        }

        // 2. Account directory and current account of each instance: re-read from the shared setting file each time to obtain the latest value written by other instances; items that cannot be read are displayed as "Undetermined" and explained.
        var problems = new List<string>();
        var accounts = _accounts;
        try
        {
            accounts = (await _session.AccountService.LoadAccountsAsync()).Accounts;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            problems.Add("Failed to read account directory:" + ex.Message);
        }
        var currents = new string?[rows.Count];
        for (var index = 0; index < rows.Count; index++)
        {
            try
            {
                currents[index] = await _session.AccountService.GetCurrentAccountIdAsync(rows[index].Key);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                problems.Add($"Failed to read the current account for '{rows[index].Name}': {ex.Message}");
            }
        }
        if (version != _refreshVersion)
            return;

        // 3. Rebuild options when the instance collection changes (press the instance key to retain the selection), otherwise update the account on the spot to avoid the drop-down box in the pop-up layer from flashing
        _accounts = accounts;
        if (!Options.Select(option => option.Identity)
                .SequenceEqual(rows.Select(row => PuloniaRunTargetOptionViewModel.CreateIdentity(row.Key, row.Endpoint))))
        {
            var selectedKeys = Options.Where(option => option.IsSelected).Select(option => option.InstanceKey)
                .ToHashSet(StringComparer.Ordinal);
            _isApplyingSelection = true;
            try
            {
                Options.Clear();
                foreach (var row in rows)
                {
                    var option = CreateOption(row.Key, row.Name, row.Endpoint);
                    option.IsSelected = selectedKeys.Contains(row.Key);
                    Options.Add(option);
                }
            }
            finally
            {
                _isApplyingSelection = false;
            }
        }
        for (var index = 0; index < rows.Count; index++)
            Options[index].UpdateAccount(currents[index], accounts);

        // 4. Display and selection: Hide when there is only this instance; the selection is invalid (for example, the selected instance has been offline) or the user has not changed the selection according to the default rules.
        IsChoiceVisible = _listChildren is not null && Options.Count > 1;
        EnsureSelection();
        Message = string.Join("\n", problems);
        OnPropertyChanged(nameof(SummaryText));
    }

    /// <summary>
    /// Submit a run one instance at a time according to the selection: Confirm before submission first, then save the plan in the editing session, check the resources and submit them one by one, and the results are summarized by instance.
    /// When the component is hidden, it will only be submitted to this instance; when no instance is selected, the pop-up layer prompt will be expanded and will not be submitted.
    /// </summary>
    /// <param name="document">Plan to run</param>
    /// <returns>The submission result of each instance; empty when not submitted </returns>
    public async Task<IReadOnlyList<PuloniaRunSubmitResult>> SubmitAsync(PuloniaTaskPlanDocumentViewModel document)
    {
        var targets = GetTargets(document);
        if (targets.Count == 0)
        {
            Message = NoSelectionMessage;
            IsOpen = true;
            return [];
        }
        if (await ConfirmTargetsAsync(document, targets) is not { } confirmation)
            return [];
        return await _session.RunPlanOnTargetsAsync(document, targets.Select(target => target.Endpoint).ToArray(),
            confirmation.AllowDisplaceOnlineInstance);
    }

    /// <summary>
    /// The target instance of this submission: this instance when the component is hidden; when it is not the currently displayed plan (for example, running directly from the plan card), the default instance is taken according to the running account settings of the plan;
    /// Otherwise it is the selected instance.
    /// </summary>
    /// <param name="document">Plan to run</param>
    internal IReadOnlyList<PuloniaRunTargetOptionViewModel> GetTargets(PuloniaTaskPlanDocumentViewModel document)
    {
        var local = Options.First(option => option.IsLocal);
        if (!IsChoiceVisible)
            return [local];
        if (document.Id != _planId)
        {
            var key = GetDefaultTargetKey(document.Plan.AccountId, Snapshot(), LocalKey);
            return Options.Where(option => option.InstanceKey == key).ToArray();
        }
        return Options.Where(option => option.IsSelected).ToArray();
    }

    /// <summary>
    /// The instance selected by default: when planning to specify an account, it is the current account, which is the first instance of the account (this instance is at the first place), if not, it is this instance; when following the current account, it is this instance.
    /// </summary>
    /// <param name="planAccountId">Planned running account settings; empty means following the current account </param>
    /// <param name="instances">The instance key and current account of each instance, in order of options </param>
    /// <param name="localKey">The instance key of this instance</param>
    /// <returns>The instance key of the default instance </returns>
    internal static string GetDefaultTargetKey(string? planAccountId,
        IReadOnlyList<(string InstanceKey, string? CurrentAccountId)> instances, string localKey)
        => planAccountId is not null
           && instances.FirstOrDefault(instance => instance.CurrentAccountId == planAccountId) is { InstanceKey: { } key }
            ? key
            : localKey;

    /// <summary>Expand the popup layer and reread the current account written by other instances. </summary>
    [RelayCommand]
    private async Task OpenAsync()
    {
        IsOpen = true;
        await RefreshAsync();
    }

    /// <summary>Creation options, selection changes and in-place account modifications all return to this category of processing. </summary>
    /// <param name="instanceKey">Instance Key</param>
    /// <param name="instanceName">Instance display name</param>
    /// <param name="endpoint">On the online sub-instance endpoint; this instance is null</param>
    private PuloniaRunTargetOptionViewModel CreateOption(string instanceKey, string instanceName, InstanceEndpoint? endpoint)
        => new(instanceKey, instanceName, endpoint, OnOptionSelectionChanged, ChangeAccountAsync) { IsMultiSelect = IsMultiSelect };

    /// <summary>The instance key and current account of each option. </summary>
    private (string InstanceKey, string? CurrentAccountId)[] Snapshot()
        => Options.Select(option => (option.InstanceKey, option.CurrentAccountId)).ToArray();

    /// <summary>The selections that have been modified by the user and are still valid are retained; otherwise, the selections are made according to the default rules. </summary>
    private void EnsureSelection()
    {
        var selectedCount = Options.Count(option => option.IsSelected);
        if (_hasUserSelection && (IsMultiSelect ? selectedCount > 0 : selectedCount == 1))
            return;
        ApplyDefaultSelection();
    }

    /// <summary>The default instance is selected according to the planned running account settings, and it is deemed that the user has not changed the selection. </summary>
    private void ApplyDefaultSelection()
    {
        var key = GetDefaultTargetKey(_planAccountId, Snapshot(), LocalKey);
        SetSelection(option => option.InstanceKey == key);
        _hasUserSelection = false;
    }

    /// <summary>Batch setting selection; option callbacks during the period are not counted as user operations. </summary>
    /// <param name="isSelected"> Whether each option is selected </param>
    private void SetSelection(Func<PuloniaRunTargetOptionViewModel, bool> isSelected)
    {
        _isApplyingSelection = true;
        try
        {
            foreach (var option in Options)
                option.IsSelected = isSelected(option);
        }
        finally
        {
            _isApplyingSelection = false;
        }
    }

    /// <summary>The user selects or cancels an instance: only one plan can be selected for the specified account. Selecting one will cancel the others. </summary>
    /// <param name="option">Changing options</param>
    private void OnOptionSelectionChanged(PuloniaRunTargetOptionViewModel option)
    {
        if (_isApplyingSelection)
            return;
        _hasUserSelection = true;
        if (!IsMultiSelect && option.IsSelected)
            SetSelection(other => ReferenceEquals(other, option));
        if (Message == NoSelectionMessage)
            Message = string.Empty;
        OnPropertyChanged(nameof(SummaryText));
    }

    /// <summary>
    /// Modify the current account of an instance in place and save it immediately (write the shared instance settings directly, without going through IPC); running tasks are not affected and will take effect when the next run starts.
    /// </summary>
    /// <param name="option">Instance Options</param>
    /// <param name="accountId">New current account ID</param>
    private async Task ChangeAccountAsync(PuloniaRunTargetOptionViewModel option, string accountId)
    {
        string? error = null;
        try
        {
            await _session.AccountService.SetCurrentAccountAsync(option.InstanceKey, accountId);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            error = $"Failed to modify current account of '{option.InstanceName}': {ex.Message}";
        }
        await RefreshAsync();
        if (error is not null)
            Message = error;
    }

    /// <summary>The account directory is refreshed after this process is saved. </summary>
    private void OnAccountsChanged(object? sender, EventArgs e) => _refresh.Request();

    /// <summary>The current account of any instance is refreshed after this process is modified. </summary>
    private void OnCurrentAccountChanged(object? sender, PuloniaCurrentAccountChangedEventArgs e) => _refresh.Request();

    /// <summary>The child instance is refreshed after it goes online or offline; the event comes from the pipeline background thread, and the refresh is merged into the UI thread. </summary>
    private void OnConnectedInstancesChanged(object? sender, EventArgs e) => _refresh.Request();
}
