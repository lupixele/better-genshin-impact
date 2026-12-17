using System;
using System.IO;
using System.ComponentModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.Pulonia.Executors;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.Service.Instance;
using BetterGenshinImpact.View.Windows;
using BetterGenshinImpact.View.Windows.Pulonia;
using BetterGenshinImpact.ViewModel.Pages.Pulonia;
using BetterGenshinImpact.ViewModel.SoloTaskSettings;
using BetterGenshinImpact.ViewModel.Windows.Pulonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Wpf.Ui;

using System.Collections.Generic;
using System.Collections.ObjectModel;
using BetterGenshinImpact.View.Controls;
using GongSolutions.Wpf.DragDrop;
namespace BetterGenshinImpact.ViewModel.Pages;

/// <summary>The plan packaging of the old one-stop layout is still used; saving and execution are still handled by the shared Pulonia editing session and task service. </summary>
public partial class PuloniaOneDragonViewModel : ViewModel, IDropTarget
{
    /// <summary>The editing session shared with the task planning portal. </summary>
    public PuloniaPlanEditingSession Session { get; }
    /// <summary>The only mission service. </summary>
    private readonly IPuloniaTaskService _service;
    /// <summary>Add the resource directory used by the new window. </summary>
    private readonly PuloniaTaskResourceCatalog _catalog;
    /// <summary>Scheduling and importing report storage. </summary>
    private readonly PuloniaTaskStore _store;
    /// <summary>Independent task registry; create exclusive settings VM according to the setting interface declared by the descriptor. </summary>
    private readonly SoloTaskRegistry _registry;
    /// <summary>Scheduling host, providing running feedback for the trigger setting window; empty when the test is constructed directly. </summary>
    private readonly PuloniaTaskTriggerHost? _triggerHost;
    /// <summary>Shared settings, plans and routes CD window entry; empty when the test is constructed directly. </summary>
    private readonly IPuloniaTaskSettingsDialogs? _settingsDialogs;
    /// <summary>The loading task of entering the page for the first time; reuse the same load when navigation and Loaded are entered concurrently. If it fails, try again next time. </summary>
    private Task? _pageLoad;
    /// <summary>Merge high-frequency progress query and read it again after receiving new events during the query. </summary>
    private readonly PuloniaCoalescedRefresh _statusRefresh;
    /// <summary>Disable list editing before loading successfully to avoid asynchronous disk reading from overwriting user operations. </summary>
    [ObservableProperty] private bool _isReady;
    /// <summary>Empty task list when no configuration is selected. </summary>
    private readonly ObservableCollection<PuloniaTaskNodeViewModel> _emptyTasks = [];
    /// <summary>Only belongs to the one-stop configuration list. </summary>
    public ObservableCollection<PuloniaTaskPlanDocumentViewModel> Configurations => Session.OneDragonDocuments;
    /// <summary>The currently configured list of flat roots, referenced and grouped as one line. </summary>
    public ObservableCollection<PuloniaTaskNodeViewModel> TaskList => SelectedConfiguration?.RootNode.Children ?? _emptyTasks;
    /// <summary> "Add Task" menu: "Independent Task" submenu plus resource classes and other task types. </summary>
    public IReadOnlyList<PuloniaTaskMenuItemViewModel> AddTaskMenu { get; }
    /// <summary>The current configuration does not affect the selection of the ordinary task plan menu. </summary>
    [ObservableProperty] private PuloniaTaskPlanDocumentViewModel? _selectedConfiguration;
    /// <summary>The task selected on the left. </summary>
    [ObservableProperty] private PuloniaTaskNodeViewModel? _selectedTask;
    /// <summary>Last imported report path. </summary>
    [ObservableProperty] private string? _importReportPath;
    /// <summary>Activity run ID for the current configuration, independent of historical selections. </summary>
    private string? _activeRunId;
    /// <summary> Whether the active run is issued from the main instance to the sub-instance; if it is, the stop request is sent to the client to stop the sub-instance. </summary>
    private bool _activeRunIsDispatched;
    /// <summary>Whether the page is receiving running events. </summary>
    private bool _isListening;
    /// <summary>A running summary of the current configuration. </summary>
    [ObservableProperty] private string _executionStatusText = "Not yet executed";
    /// <summary> Whether there is a request that can be stopped. </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StopCurrentRunCommand))]
    private bool _hasActiveRun;
    /// <summary>
    /// "Run on": The main instance adds an online sub-instance, sharing the same component with the task schedule page; when selecting a sub-instance, it is delivered in full, and the running status, history and completion records are saved by the instance according to its running account.
    /// Displayed only when there are master instances and there are online sub-instances.
    /// </summary>
    public PuloniaRunTargetsViewModel RunTargets { get; }
    /// <summary>Cross-instance run view: The latest status and node status of each row in the inventory are read from the merged run, including runs delivered to sub-instances. </summary>
    private readonly PuloniaRunOverview _runOverview;
    /// <summary>Triggers the setting of the instance directory of the window; it is empty when the test is constructed directly, and the window creates an instance directory containing only the local directory by session. </summary>
    private readonly PuloniaTriggerInstanceCatalog? _triggerInstances;
    // All instances can be submitted for running: runs submitted on the sub-instance interface are executed on this instance; only the main instance can be delivered to sub-instances through "Run on".
    /// <summary>Page navigation, used to jump to the account page; it is empty when the test is constructed directly. </summary>
    private readonly INavigationService? _navigation;

    /// <summary>Inject a shared editing session. The interface only maintains the selection and settings area on the right, and the settings and modifications are immediately written to the plan. </summary>
    /// <param name="session">Edit session shared with Task Scheduler Portal</param>
    /// <param name="service">Task Service</param>
    /// <param name="catalog">Resource Directory</param>
    /// <param name="store">Plan Storage</param>
    /// <param name="registry">Independent task registry</param>
    /// <param name="instances">Multi-instance service, providing running instance option </param>
    /// <param name="triggerHost">Scheduling host to provide running feedback for trigger setting window</param>
    /// <param name="settingsDialogs">Shared settings, plans and routes CD window entry; empty when testing direct construction </param>
    /// <param name="navigation">Page navigation, used to jump to the account page; empty when testing direct construction </param>
    /// <param name="accountsPage">Account page view model, "View route CD" write down the account and configuration you want to view before navigating; empty when testing direct construction </param>
    /// <param name="runOverview">Run the view across instances; when empty, create it according to this instance (for testing) </param>
    /// <param name="triggerInstances">Trigger the instance directory of the settings window (execution instance options and cursors for other instances); empty when the test is constructed directly </param>
    public PuloniaOneDragonViewModel(PuloniaPlanEditingSession session, IPuloniaTaskService service,
        PuloniaTaskResourceCatalog catalog, PuloniaTaskStore store, SoloTaskRegistry registry,
        InstanceService? instances = null, PuloniaTaskTriggerHost? triggerHost = null,
        IPuloniaTaskSettingsDialogs? settingsDialogs = null, INavigationService? navigation = null,
        PuloniaAccountsPageViewModel? accountsPage = null, PuloniaRunOverview? runOverview = null,
        PuloniaTriggerInstanceCatalog? triggerInstances = null)
    {
        Session = session; _service = service; _catalog = catalog; _store = store; _registry = registry;
        _triggerHost = triggerHost; _settingsDialogs = settingsDialogs; _navigation = navigation;
        _accountsPage = accountsPage; _triggerInstances = triggerInstances;
        RunTargets = new PuloniaRunTargetsViewModel(session, instances);
        _runOverview = runOverview ?? new PuloniaRunOverview(service, store, session.AccountService.CurrentInstanceKey);
        AddTaskMenu = PuloniaTaskMenuBuilder.Build(service.Definitions);
        _statusRefresh = new PuloniaCoalescedRefresh(async () =>
        {
            if (_isListening) await RefreshExecutionStatusAsync();
        });
    }

    /// <summary>Enter the page: receive running events and start resource inspection; load shared documents when entering for the first time, and establish default configuration for one-stop. </summary>
    public override async Task OnNavigatedToAsync()
    {
        if (!_isListening)
        {
            _isListening = true; _service.RunChanged += OnRunChanged;
            if (Session.RunDispatcher is { } dispatcher) dispatcher.Changed += OnDispatchedRunsChanged;
        }
        // "Run on" subscribes to sub-instances going offline and account changes, and re-reads the current account of each instance (which may have just been modified in other instances)
        var runTargetsRefresh = RunTargets.ActivateAsync();
        var ct = Session.StartResourceMonitor(this);
        // The cumulative number of leader expeditions and "View Route CD" are designed according to the overall design 5.6 Account selection: first ensure that the session has read the account directory and the current account of this instance
        await Session.EnsureCooldownAccountsAsync();
        await EnsurePageLoadedAsync();
        // Configuration requested to be opened by other pages such as the account page: Select after loading is complete
        if (Session.TakeOpenPlanRequest(Configurations) is { } requested)
            SelectedConfiguration = requested;
        await runTargetsRefresh;
        if (!_isListening || !IsReady) return;
        // Re-read the account directory every time you enter: the account may have just been modified on the account page or other instances
        try { await RefreshGenshinAccountsAsync(); }
        catch (Exception ex) { AccountMessage = "Failed to read the account directory, please fix it before running:" + ex.Message; }
        await RefreshExecutionStatusAsync();
        try { await Session.RefreshResourceVersionsAsync(ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Cancel version checking when leaving the page and no errors will pop up.
        }
    }

    /// <summary>Reuse the first loading task; allow reloading next time after the loading fails (the session is not initialized). </summary>
    private Task EnsurePageLoadedAsync()
    {
        if (_pageLoad is { IsCompleted: true } && !IsReady)
            _pageLoad = null;
        return _pageLoad ??= LoadPageCoreAsync();
    }

    /// <summary>Wait for the session to load, then fill in the default configuration and select the first configuration; the account directory is read every time you enter the page. </summary>
    private async Task LoadPageCoreAsync()
    {
        await Session.InitializeAsync();
        if (!Session.IsInitialized) return;
        if (Configurations.Count == 0) NewConfiguration();
        SelectedConfiguration ??= Configurations.FirstOrDefault();
        IsReady = true;
    }

    /// <summary>After leaving, the page event is released and the resource check of this page is stopped. The service continues to manage the submitted runs. </summary>
    public override Task OnNavigatedFromAsync()
    {
        _isListening = false; _service.RunChanged -= OnRunChanged;
        if (Session.RunDispatcher is { } dispatcher) dispatcher.Changed -= OnDispatchedRunsChanged;
        RunTargets.Deactivate();
        Session.StopResourceMonitor(this);
        return base.OnNavigatedFromAsync();
    }
    /// <summary>Running status or connection changes delivered to sub-instances: only one status query is scheduled, and the event may come from the pipeline background thread. </summary>
    private void OnDispatchedRunsChanged(object? sender, EventArgs e) => QueueStatusRefresh();
    /// <summary>Page Loaded is the only entry point, accessed through Behaviors. </summary>
    [RelayCommand] private Task OpenPageAsync() => OnNavigatedToAsync();
    /// <summary>Page Unloaded is the only exit, accessed through Behaviors. </summary>
    [RelayCommand] private Task ClosePageAsync() => OnNavigatedFromAsync();

    /// <summary>After selecting a configuration, only its root list will be displayed, and the current plan of the normal menu will not be touched. </summary>
    partial void OnSelectedConfigurationChanged(PuloniaTaskPlanDocumentViewModel? oldValue, PuloniaTaskPlanDocumentViewModel? value)
    {
        if (oldValue is not null)
        {
            oldValue.PropertyChanged -= OnConfigurationPropertyChanged;
            oldValue.ContentChanged -= OnConfigurationContentChanged;
        }
        if (value is not null)
        {
            value.PropertyChanged += OnConfigurationPropertyChanged;
            // After advanced settings, public settings or undoing the rewritten parameters, the settings area on the right will be rebuilt according to the latest effective values.
            value.ContentChanged += OnConfigurationContentChanged;
        }
        OnPropertyChanged(nameof(TaskList));
        IsAccountPreparationSelected = false;
        NotifyAccountBindingChanged();
        SelectedTask = value?.SelectedNode is { IsRoot: false } node && ReferenceEquals(node.Parent, value.RootNode)
            ? node : TaskList.FirstOrDefault();
        // When switching, the stop target of the old request is revoked immediately, and the previous configuration cannot be stopped before the asynchronous query returns.
        _activeRunId = null;
        _activeRunIsDispatched = false;
        HasActiveRun = false;
        ExecutionStatusText = value is null ? "No configuration selected yet" : "Reading running status...";
        QueueStatusRefresh();
    }
    /// <summary>Synchronize the plane list when undoing or reloading the reconstructed node to avoid holding nodes that have left the document. </summary>
    private void OnConfigurationPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PuloniaTaskPlanDocumentViewModel.RootNode))
        {
            OnPropertyChanged(nameof(TaskList));
            NotifyAccountBindingChanged();
            QueueStatusRefresh();
        }
        else if (e.PropertyName == nameof(PuloniaTaskPlanDocumentViewModel.SelectedNode))
        {
            var node = SelectedConfiguration?.SelectedNode;
            SelectedTask = node is not null && TaskList.Contains(node) ? node : TaskList.FirstOrDefault();
        }
    }
    /// <summary>After selecting a row, rebuild the setting area on the right according to the currently effective parameters of the task; fixed tasks use exclusive views, and the rest use common cards. </summary>
    partial void OnSelectedTaskChanged(PuloniaTaskNodeViewModel? value)
    {
        if (value is not null) IsAccountPreparationSelected = false;
        if (SelectedConfiguration is { } document) document.SelectedNode = value;
        if (value is null) ClearSettingsSurfaces();
        else RefreshSettingsSurfaces(value);
        SettingsMessage = "";
    }
    /// <summary>Create independent schedules and registry-declared default tasks on a per-configuration basis. </summary>
    [RelayCommand]
    private void NewConfiguration()
    {
        var name = "New one-stop configuration"; var suffix = 1;
        while (Configurations.Any(d => d.Name == name)) name = "New one-stop configuration" + ++suffix;
        SelectedConfiguration = Session.CreateOneDragonConfiguration(name);
    }
    /// <summary>Rename the current configuration to maintain the identity of the plan and task. </summary>
    [RelayCommand]
    private void RenameConfiguration()
    {
        if (SelectedConfiguration is not { } document) return;
        var name = PromptDialog.Prompt("Please enter a configuration name.", "Rename the one-stop configuration", document.Name).Trim();
        if (!string.IsNullOrWhiteSpace(name)) document.Name = name;
    }
    /// <summary>Reuse the serial deletion and reference check of the session, and select the remaining configuration after success. </summary>
    [RelayCommand]
    private async Task DeleteConfigurationAsync()
    {
        if (SelectedConfiguration is not { } document) return;
        await Session.DeletePlanAsync(document);
        if (document.IsDeleted && ReferenceEquals(SelectedConfiguration, document))
            SelectedConfiguration = Configurations.FirstOrDefault();
    }
    /// <summary>Add tasks from the capability creation window, allowing duplicates of the same type and resource. </summary>
    [RelayCommand]
    private async Task AddTask(string taskType)
    {
        if (SelectedConfiguration is not { } document) return;
        try
        {
            if (PuloniaSoloTaskExecutor.IsSoloTaskType(taskType)
                && _service.Definitions.FirstOrDefault(d => d.TaskType == taskType) is { } definition)
            {
                // Independent tasks without fillable parameters are directly inserted with the display name; if there are parameters, use independent tasks to add pop-up windows, and the exclusive setting interface will be displayed first.
                var task = new PuloniaTask { Name = definition.DisplayName, TaskType = taskType };
                if (PuloniaSoloTaskExecutor.HasEditableParameters(definition))
                {
                    var viewModel = CreateSoloTaskDialog(document, definition);
                    if (PuloniaSoloTaskCreationDialog.Show(viewModel, Application.Current.MainWindow) is not { } created) return;
                    task = created;
                }
                Session.InsertOneDragonTask(document, SelectedTask, task);
                SelectedTask = document.SelectedNode;
                return;
            }
            var dialog = new PuloniaOneDragonCreationDialog(_service.Definitions, _catalog, taskType) { Owner = Application.Current.MainWindow };
            if (dialog.ShowDialog() != true || dialog.ViewModel.Result is not { } result) return;
            // The basic form has been embedded in the add pop-up window; JS projects that declare an HTML settings page will open the settings page before inserting
            var resourceBaseDirectory = _service.Definitions.FirstOrDefault(d => d.TaskType == taskType)?.ResourceBaseDirectory;
            if (!await PuloniaJavaScriptTaskCreationSettings.EditAsync(result, resourceBaseDirectory,
                    basicFormEdited: true, Application.Current.MainWindow)) return;
            Session.InsertOneDragonTask(document, SelectedTask, result.Task);
            SelectedTask = document.SelectedNode;
        }
        catch (Exception ex) { ThemedMessageBox.Error("Unable to add task:" + ex.Message, "One Dragon"); }
    }

    /// <summary>
    /// Create a new independent task pop-up window view model for the one-stop configuration: the insertion position is the root list, and the independent task retains the built-in name.
    /// </summary>
    /// <param name="document">One-stop configuration. </param>
    /// <param name="definition">Definition of independent task capabilities. </param>
    /// <returns>Add pop-up view model. </returns>
    private PuloniaSoloTaskCreationDialogViewModel CreateSoloTaskDialog(PuloniaTaskPlanDocumentViewModel document,
        PuloniaTaskDefinition definition)
        => new(definition, _registry,
            document.PreviewEffectiveParameters(new PuloniaTask { TaskType = definition.TaskType }, document.RootNode),
            canEditName: false);

    /// <summary>There is already a common plan as a reference in the list. Repeated additions will not change the target ownership; subsequent modifications to the plan will take effect simultaneously. </summary>
    [RelayCommand]
    private async Task AddPlanReferenceAsync()
    {
        if (SelectedConfiguration is not { } document) return;
        var picker = new System.Windows.Controls.ComboBox { ItemsSource = Session.Documents, DisplayMemberPath = "Name", MinWidth = 260, SelectedIndex = 0 };
        var dialog = new PromptDialog("Select the task plan to be referenced; subsequent modifications to the plan will affect this location simultaneously.", "Reference an existing task plan", picker, null) { Owner = Application.Current.MainWindow };
        if (dialog.ShowDialog() != true || picker.SelectedItem is not PuloniaTaskPlanDocumentViewModel target) return;
        try
        {
            await Session.AddOneDragonReferenceAsync(document, SelectedTask, target);
            // The user may switch configurations while saving the target; only the source configuration that is still displayed is updated and its nodes cannot be selected to another plan.
            if (ReferenceEquals(SelectedConfiguration, document)) SelectedTask = document.SelectedNode;
        }
        catch (Exception ex) { await ThemedMessageBox.ErrorAsync(ex.Message, "Unable to reference task plan"); }
    }
    /// <summary>Delete the current line, and the original document is responsible for undoing and automatic saving. </summary>
    [RelayCommand]
    private void DeleteTask()
    {
        if (SelectedTask is not { } node) return;
        node.Document.RemoveNode(node);
        SelectedTask = TaskList.FirstOrDefault();
    }
    /// <summary>Undo the latest submitted edit (continuous input in the setting area is merged into one step), and re-read this configuration setting when rebuilding. </summary>
    [RelayCommand]
    private void UndoConfiguration()
    {
        SelectedConfiguration?.UndoCommand.Execute(null);
    }
    /// <summary>
    /// Run once on each instance selected in "Run on" with the current configuration: the master instance submits the fixed snapshot locally; the sub-instance delivers the entire snapshot, and the instance fixes the snapshot and executes it.
    /// Settings are written to the plan on the fly, and invalid input that does not take effect does not prevent the run. The child instance does not have the "Run on" option and is submitted to the queue of this instance.
    /// </summary>
    [RelayCommand]
    private async Task RunAsync()
    {
        if (SelectedConfiguration is not { } document) return;
        await RunTargets.SubmitAsync(document);
        await RefreshExecutionStatusAsync();
    }
    /// <summary>The secondary entrance displays the currently configured timing and shortcut key settings, and shares the same trigger configuration interface with the task planning page. </summary>
    [RelayCommand]
    private void ShowTriggers()
    {
        if (SelectedConfiguration is not { } document) return;
        // Window-specific trigger configuration view model edits shared documents directly and unsubscribes when closed; does not copy pages or edit sessions.
        using var triggers = new PuloniaPlanTriggersViewModel(Session, _triggerHost, _triggerInstances) { Document = document };
        new PromptDialog("", "One-stop trigger setting", new PuloniaTaskTriggerView { DataContext = triggers }, null)
        { Owner = Application.Current.MainWindow, Width = 1000, Height = 720, SizeToContent = SizeToContent.Manual }.ShowDialog();
    }
    /// <summary>The secondary entrance displays the running history of the current configuration; the window uses its own record instance and does not rewrite the record range of the task schedule page. </summary>
    [RelayCommand]
    private async Task ShowHistoryAsync()
    {
        // The window only displays running records and is unsubscribed when closed; the route CD can be viewed on the account page through "More → View Route CD"
        // The running of all instances is displayed like the execution record page; the running of the main instance can be stopped from the window
        using var history = new PuloniaTaskHistoryViewModel(_service, _store, _runOverview, Session.RunDispatcher)
        {
            PlanFilterId = SelectedConfiguration?.Id
        };
        await history.RefreshAsync();
        new PromptDialog("", "One-stop execution record", new PuloniaOneDragonHistoryView { DataContext = history }, null)
        { Owner = Application.Current.MainWindow, Width = 1100, Height = 750, SizeToContent = SizeToContent.Manual }.ShowDialog();
    }
    /// <summary>Advanced parameters and sources are retained as secondary windows, and the main configuration uses old-style cards. </summary>
    [RelayCommand]
    private void ConfigureNode(PuloniaTaskNodeViewModel? node)
    {
        if (node is null) return;
        SelectedTask = node;
        using var viewModel = new PuloniaOneDragonSettingsDialogViewModel(Session, node, _settingsDialogs);
        try { new PuloniaOneDragonSettingsDialog(viewModel) { Owner = Application.Current.MainWindow }.ShowDialog(); }
        finally
        {
            // The advanced window may override parameter JSON, resource location, or sharing settings; it is rebuilt with the latest valid parameters and is responsible for selection changes when the node has been replaced.
            if (ReferenceEquals(SelectedTask, node)) RefreshSettingsSurfaces(node);
        }
    }
    /// <summary>Edit the sharing settings of the selected step; the ability will not be opened if the sharing settings are not used. </summary>
    [RelayCommand]
    private void ConfigureNodeSharedSettings(PuloniaTaskNodeViewModel? node)
    {
        if (node is null || _settingsDialogs is null) return;
        if (node.IsLeaf && node.Document.GetSharedSettingUsage(node).Keys is not { Count: > 0 }) return;
        _settingsDialogs.EditSharedSettings(new PuloniaSharedSettingsEditorViewModel(
            new PuloniaNodeSharedSettingsTarget(node), Session, _settingsDialogs));
        if (ReferenceEquals(SelectedTask, node)) RefreshSettingsSurfaces(node);
    }
    /// <summary>Editing the configuration-level shared settings (root node) of the current one-stop configuration will be passed to all tasks in the configuration. </summary>
    [RelayCommand]
    private void ConfigurePlanSharedSettings()
    {
        if (SelectedConfiguration is not { } document || _settingsDialogs is null) return;
        _settingsDialogs.EditSharedSettings(new PuloniaSharedSettingsEditorViewModel(
            new PuloniaNodeSharedSettingsTarget(document.RootNode), Session, _settingsDialogs));
        if (SelectedTask is { } selected) RefreshSettingsSurfaces(selected);
    }
    /// <summary>Open the setting plan management. </summary>
    [RelayCommand]
    private void ManageSettingsProfiles()
    {
        if (_settingsDialogs is null) return;
        _settingsDialogs.ManageProfiles(Session, null);
    }
    /// <summary>Background status events only schedule UI queries and cannot directly modify bindings across threads. </summary>
    private void OnRunChanged(object? sender, PuloniaTaskRunChangedEventArgs e) => QueueStatusRefresh();
    /// <summary>Merge high-frequency progress events to avoid accumulation of repeated historical queries. </summary>
    private void QueueStatusRefresh() => _statusRefresh.Request();
    /// <summary>
    /// Only run states that are still part of the current configuration are applied. The operation is taken from the merged cross-instance view (memory operation of this instance, other instance running status and shared history),
    /// The operation delivered to the sub-instance also displays the latest status and the node status of each row of the list according to its running status; when the connection is disconnected, it prompts "Connection disconnected, status unknown".
    /// </summary>
    private async Task RefreshExecutionStatusAsync()
    {
        var planId = SelectedConfiguration?.Id;
        try
        {
            var runs = (await _runOverview.ListAsync()).Runs.Where(r => r.PlanId == planId)
                .OrderByDescending(r => r.SubmittedAt).ToArray();
            if (!_isListening || planId != SelectedConfiguration?.Id) return;
            var localKey = Session.AccountService.CurrentInstanceKey;
            // 1. Running of all instances: executing first, then queued, then most recent
            var active = runs.FirstOrDefault(r => r.Status is PuloniaTaskRunStatus.Running or PuloniaTaskRunStatus.Cancelling)
                ?? runs.FirstOrDefault(r => r.Status == PuloniaTaskRunStatus.Queued);
            var latest = active ?? runs.FirstOrDefault();
            // 2. The main instance delivers the runs to the sub-instances (the list is in reverse order of submission time): existing ones in the merge view are displayed in the merge view;
            //    Those that are not yet in the merged view (the running status of sub-instances cannot be read, etc.) are displayed on the launch tracker: unfinished ones take priority, and when they are all finished, compare the submission time with the latest one
            var dispatched = Session.RunDispatcher?.ListRuns().Where(r => r.PlanId == planId).ToArray() ?? [];
            var trackedOnly = dispatched.Where(r => runs.All(view => view.RunId != r.RunId)).ToArray();
            var remote = trackedOnly.FirstOrDefault(r => r.IsActive) ?? trackedOnly.FirstOrDefault();
            var showRemote = remote is not null && (active is not null
                ? remote.IsActive && remote.SubmittedAt > active.SubmittedAt
                : remote.IsActive || latest is null || remote.SubmittedAt > latest.SubmittedAt);
            if (showRemote)
            {
                // Only the status and messages in the tracker are delivered; when the connection is disconnected, the status is unknown and cannot be stopped remotely.
                _activeRunId = remote!.CanCancel ? remote.RunId : null;
                _activeRunIsDispatched = true;
                HasActiveRun = remote.CanCancel;
                foreach (var node in TaskList) node.UpdateOneDragonStatus(null);
                ExecutionStatusText = $"[{remote.InstanceName}] " + (remote.IsDisconnected
                    ? "Disconnected, status unknown"
                    : PuloniaTaskHistoryText.Status(remote.Status) + " · " + remote.Message);
            }
            else
            {
                // 3. Stop: The operation of this instance stops as usual; the normal operation of the main instance's distribution and connection is stopped by the client; other instances' own operations are stopped on the instance interface.
                var tracked = latest is { IsHistorical: false }
                    ? dispatched.FirstOrDefault(r => r.RunId == latest.RunId && r.Instance == latest.Instance)
                    : null;
                var isLocal = active is not null && active.Instance == localKey;
                var canStopRemote = active is not null && !isLocal && tracked is { CanCancel: true };
                _activeRunId = isLocal || canStopRemote ? active!.RunId : null;
                _activeRunIsDispatched = canStopRemote;
                HasActiveRun = _activeRunId is not null;
                foreach (var node in TaskList) node.UpdateOneDragonStatus(latest);
                // The history directory is shared by all instances: when the last run was executed by other instances, the status indicates which instance it was.
                var instancePrefix = latest is not null && latest.Instance != localKey
                    ? $"[{tracked?.InstanceName ?? PuloniaInstanceKey.Describe(latest.Instance)}] " : "";
                ExecutionStatusText = latest is null
                    ? "Not yet executed"
                    // Unarchived delivered runs may have changed after the connection was disconnected, and the read running status is for reference only.
                    : tracked is { IsDisconnected: true }
                        ? instancePrefix + "Disconnected, status unknown"
                        : instancePrefix + new PuloniaTaskRunItemViewModel(latest).StatusText + " · " + latest.Message;
            }
            // The leader accumulation is synchronized when the running status changes, and the results of sub-instance placement can also be seen on the current settings page.
            if (FixedSettings is AutoBossSettingsViewModel boss && boss.RefreshProgressCommand.CanExecute(null))
                await boss.RefreshProgressCommand.ExecuteAsync(null);
        }
        catch (Exception ex) { if (_isListening) ExecutionStatusText = "Status read failed:" + ex.Message; }
    }
    /// <summary>
    /// An explicit request to stop the current configuration: the running of this instance waits for the executor to release resources; the running request sent to the sub-instance stops the sub-instance, and the final status is subsequently reported.
    /// </summary>
    [RelayCommand(CanExecute = nameof(HasActiveRun))]
    private async Task StopCurrentRunAsync()
    {
        if (_activeRunId is not { } runId) return;
        try
        {
            if (_activeRunIsDispatched && Session.RunDispatcher is { } dispatcher)
                await dispatcher.CancelAsync(runId);
            else
                await _service.CancelAsync(runId);
            await RefreshExecutionStatusAsync();
        }
        catch (Exception ex) { await ThemedMessageBox.ErrorAsync("Stop failed:" + ex.Message, "One Dragon"); }
    }
    /// <summary>Drag and drop only allows tasks within the current root list to be sorted. </summary>
    public void DragOver(IDropInfo dropInfo)
    {
        dropInfo.Effects = DragDropEffects.None;
        if (dropInfo.Data is PuloniaTaskNodeViewModel node && TaskList.Contains(node))
        { dropInfo.Effects = DragDropEffects.Move; dropInfo.DropTargetAdorner = DropTargetAdorners.Insert; }
    }
    /// <summary>Reuse the same legality check when entering the target. </summary>
    public void DragEnter(IDropInfo dropInfo) => DragOver(dropInfo);
    /// <summary>Leaving the target does not retain the dragging state. </summary>
    public void DragLeave(IDropInfo dropInfo) { }
    /// <summary>Move the root list row with a single undoable change, dragging into groups is not allowed. </summary>
    public void Drop(IDropInfo dropInfo)
    {
        if (SelectedConfiguration is not { } document || dropInfo.Data is not PuloniaTaskNodeViewModel node || !TaskList.Contains(node)) return;
        document.MoveNode(node, document.RootNode, dropInfo.InsertIndex); SelectedTask = node;
    }

    /// <summary>Select and preview the old configuration, and only write the new storage and difference report after confirmation. </summary>
    [RelayCommand]
    private async Task ImportLegacyAsync()
    {
        var picker = new OpenFileDialog { Title = "Import old configuration group, one-stop or d-v3 plan", Filter = "JSON configuration|*.json", Multiselect = true, InitialDirectory = Global.Absolute("User") };
        if (picker.ShowDialog(Application.Current.MainWindow) != true) return;
        PuloniaTaskImportResult? result = null;
        try
        {
            // Freeze the current business configuration to prevent other pages from modifying the configuration during background import, resulting in inconsistent values ​​on different nodes.
            // The constructor is called directly by the test without adding configuration parameters and temporarily reading the configuration root (see section 5 of task-context-removal.md)
            var config = System.Text.Json.JsonSerializer.Deserialize<AllConfig>(System.Text.Json.JsonSerializer.Serialize(ConfigService.Config!, ConfigService.JsonOptions), ConfigService.JsonOptions)!;
            result = await Task.Run(() => new PuloniaTaskLegacyImporter(_service.Definitions, _catalog).PrepareAsync(picker.FileNames, config));
            var preview = new PuloniaOneDragonImportDialog(result) { Owner = Application.Current.MainWindow };
            if (preview.ShowDialog() != true || result.Plans.Count == 0) return;
            await Session.ImportPreparedAsync(result);
            SelectedConfiguration = Configurations.LastOrDefault();
            result.Differences.Add("Writing completed:" + DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz"));
            Session.ReportStatus($"{result.Plans.Count} plans have been imported; the original files are retained and the difference report can be opened next to the import button.");
        }
        catch (Exception ex)
        {
            result?.Differences.Add("The write is not all completed:" + ex.Message + ";The saved plan remains in the list and the original file remains unchanged.");
            await ThemedMessageBox.ErrorAsync("The import is not fully completed:" + ex.Message, "Import old data");
        }
        finally
        {
            if (result is not null)
            {
                try
                {
                    var directory = Path.Combine(_store.RootDirectory, "imports"); Directory.CreateDirectory(directory);
                    ImportReportPath = await WriteImportReportAsync(directory, result.Report);
                }
                catch (Exception ex) { Session.ReportStatus("Import report failed to save:" + ex.Message); ImportReportPath = null; }
            }
        }
    }

    /// <summary>
    /// Use <c>yyyyMMdd-HHmmss.txt</c> to create a new import report. If the name is the same, add <c>-2</c>, <c>-3</c> in sequence, and the existing report will not be overwritten.
    /// </summary>
    /// <param name="directory">imports directory</param>
    /// <param name="report">Report text</param>
    /// <returns>Full path to new report</returns>
    private static async Task<string> WriteImportReportAsync(string directory, string report)
    {
        var baseName = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var bytes = new UTF8Encoding(false).GetBytes(report);
        for (var index = 1; ; index++)
        {
            var path = Path.Combine(directory, (index == 1 ? baseName : baseName + "-" + index) + ".txt");
            FileStream stream;
            try { stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None); }
            catch (IOException) when (File.Exists(path)) { continue; }
            await using (stream)
                await stream.WriteAsync(bytes);
            return path;
        }
    }

    /// <summary>Open the copyable last import report without performing the import or modifying the source file. </summary>
    [RelayCommand]
    private void ShowImportReport()
    {
        if (ImportReportPath is null || !File.Exists(ImportReportPath)) return;
        var text = new System.Windows.Controls.TextBox { Text = File.ReadAllText(ImportReportPath), IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Auto };
        new PromptDialog("", "Import difference report", text, null) { Owner = Application.Current.MainWindow, Width = 850, Height = 650, SizeToContent = SizeToContent.Manual }.ShowDialog();
    }
}
