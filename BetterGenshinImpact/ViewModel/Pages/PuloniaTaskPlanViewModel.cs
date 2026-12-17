using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.Pulonia.Executors;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.Service.Instance;
using BetterGenshinImpact.View.Windows;
using BetterGenshinImpact.View.Windows.Pulonia;
using BetterGenshinImpact.ViewModel.Pages.Pulonia;
using BetterGenshinImpact.ViewModel.Windows.Pulonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GongSolutions.Wpf.DragDrop;
using Newtonsoft.Json.Linq;
using Wpf.Ui;

namespace BetterGenshinImpact.ViewModel.Pages;

/// <summary>
/// "Task Plan" page view model, organizes plan list selection, tree editing commands, cross-plan copy and drag.
/// Document collection, loading, auto-saving, resource checking and running submissions are handled by a shared editing session.
/// </summary>
public partial class PuloniaTaskPlanViewModel : ViewModel, IDropTarget
{
    /// <summary>Independent task registration form; new and editing pop-up windows will use the exclusive settings interface of independent tasks accordingly. If it is empty, only the general settings card will be used. </summary>
    private readonly SoloTaskRegistry? _soloTaskRegistry;

    /// <summary>Entry to the Shared Settings, Route CD, and Run Preview windows; these windows are unavailable when empty. </summary>
    private readonly IPuloniaTaskSettingsDialogs? _settingsDialogs;

    /// <summary>Whether the first-time loading results have been displayed, subsequent pages entered will no longer overwrite the results of recent operations. </summary>
    private bool _hasShownLoadMessage;

    /// <summary>
    /// An editing session shared with the new one-stop page.
    /// </summary>
    public PuloniaPlanEditingSession Session { get; }

    /// <summary>
    /// The currently selected planning document.
    /// </summary>
    [ObservableProperty]
    private PuloniaTaskPlanDocumentViewModel? _selectedDocument;

    /// <summary>
    /// Whether the editing session is performing file reads or writes; both pages share the same busy state.
    /// </summary>
    public bool IsBusy
    {
        get => Session.IsBusy;
        set => Session.IsBusy = value;
    }

    /// <summary> Allows the page to determine whether the loading is successful. If it fails, it is not allowed to create and overwrite configurations that have not yet been loaded. </summary>
    internal bool IsInitialized => Session.IsInitialized;

    /// <summary>
    /// Results of recent actions at the bottom of the page.
    /// </summary>
    [ObservableProperty]
    private string _statusMessage = "Use 'Add' on the toolbar or right-click on the task list to add a task; all modifications are automatically saved.";

    /// <summary>
    /// Common task plan list, that is, a collection of common plans in the editing session.
    /// </summary>
    public ObservableCollection<PuloniaTaskPlanDocumentViewModel> Documents => Session.Documents;

    /// <summary>
    /// Other plans that the current plan can reference.
    /// </summary>
    public ObservableCollection<PuloniaTaskPlanDocumentViewModel> ReferencePlans { get; } = [];

    /// <summary>
    /// Complete "Add Task" menu: "Independent Task" submenu plus resource classes and other task types.
    /// </summary>
    public IReadOnlyList<PuloniaTaskMenuItemViewModel> AddTaskMenu { get; }

    /// <summary>
    /// A one-level menu containing only independent tasks, with separated items inserted into groups; it is used in the "Add Independent Task" submenu of the task schedule page.
    /// </summary>
    public IReadOnlyList<PuloniaTaskMenuItemViewModel> SoloTaskMenu { get; }

    /// <summary>
    /// The current planned timing and shortcut key trigger configuration, the "Trigger Method" tab is bound to this view model.
    /// </summary>
    public PuloniaPlanTriggersViewModel TriggerSettings { get; }

    /// <summary>The current tab of the plan page, the trigger can directly access its recent execution record. </summary>
    [ObservableProperty] private int _selectedPlanTabIndex;

    /// <summary>
    /// Whether the clipboard already has a pasteable subtree.
    /// </summary>
    public bool CanPaste => Session.Clipboard.HasContent && SelectedDocument is not null;

    /// <summary>
    /// Whether other plans currently exist for reference.
    /// </summary>
    public bool CanAddPlanReference => !IsBusy && SelectedDocument is not null && ReferencePlans.Count > 0;

    /// <summary>
    /// Create a task planning page view model.
    /// </summary>
    /// <param name="session">Editing session shared with the one-stop page. </param>
    /// <param name="history">Planned execution records. </param>
    /// <param name="triggerHost">Scheduling host; when empty, only the trigger configuration is displayed. </param>
    /// <param name="soloTaskRegistry">Independent task registry. </param>
    /// <param name="settingsDialogs">Public settings, route CD and run preview window entrance. </param>
    /// <param name="accountsPage">Account page view model: "View Route CD" Note the account and plan you want to view before navigating; the entrance is unavailable when empty. </param>
    /// <param name="navigation">Page navigation, used to jump to the account page; it is empty when the test is constructed directly. </param>
    /// <param name="instances">Multi-instance service, "Run on" lists the online sub-instances; if it is empty, it will only run on this instance. </param>
    /// <param name="triggerInstances">Instance directory for trigger settings (execution instance options and cursors for other instances); empty when the test is constructed directly. </param>
    public PuloniaTaskPlanViewModel(PuloniaPlanEditingSession session, PuloniaTaskHistoryViewModel history,
        PuloniaTaskTriggerHost? triggerHost = null, SoloTaskRegistry? soloTaskRegistry = null,
        IPuloniaTaskSettingsDialogs? settingsDialogs = null, PuloniaAccountsPageViewModel? accountsPage = null,
        INavigationService? navigation = null, InstanceService? instances = null,
        PuloniaTriggerInstanceCatalog? triggerInstances = null)
    {
        Session = session;
        History = history;
        RunTargets = new PuloniaRunTargetsViewModel(session, instances);
        _soloTaskRegistry = soloTaskRegistry;
        _settingsDialogs = settingsDialogs;
        _accountsPage = accountsPage;
        _navigation = navigation;
        TriggerSettings = new PuloniaPlanTriggersViewModel(session, triggerHost, triggerInstances);
        // Capability definitions will not change after the service is established, and the menu only needs to be generated once
        AddTaskMenu = PuloniaTaskMenuBuilder.Build(session.TaskService.Definitions);
        SoloTaskMenu = PuloniaTaskMenuBuilder.BuildSoloTaskMenu(session.TaskService.Definitions);
        Session.StatusReported += (_, message) => StatusMessage = message;
        Session.DocumentChanged += OnSessionDocumentChanged;
        Session.PropertyChanged += OnSessionPropertyChanged;
        Session.Documents.CollectionChanged += (_, _) => RefreshReferencePlans();
        // Refresh the options and selected values ​​of "CD by Account" after changes to the account directory, current account, completed recording or temporarily viewed account
        Session.CooldownsChanged += OnSessionCooldownsChanged;
    }

    /// <summary>
    /// Load the plan when entering the page (for the first time) and set the record range of the current plan, and start checking resources regularly; enter the reserved memory draft again.
    /// </summary>
    public override async Task OnNavigatedToAsync()
    {
        // Register the resource check before the first asynchronous load to avoid starting background monitoring after leaving during the loading period.
        var ct = Session.StartResourceMonitor(this);
        // Mission tree route CD markers are only calculated while this page is visible and refreshed every minute
        Session.StartCooldownMonitor(this);
        // "Run on" subscribes to sub-instances going offline and account changes, and re-reads the current account of each instance (which may have just been modified in other instances)
        var runTargetsRefresh = RunTargets.ActivateAsync();
        try
        {
            await InitializeAsync();
            // Plans requested to be opened by other pages such as the account page: Select after loading is complete
            if (Session.TakeOpenPlanRequest(Session.Documents) is { } requested)
                SelectedDocument = requested;
            await runTargetsRefresh;
            ct.ThrowIfCancellationRequested();
            // Re-read the account directory every time you enter: the account may have just been modified on the account page or other instances
            await RefreshRunAccountsAsync();
            History.PlanFilterId = SelectedDocument?.Id;
            await History.RefreshAsync();
            // After the plan is loaded, the completion records of each account are read and the route CD mark of the task tree is calculated.
            await Session.ReloadCooldownsAsync();
            await Session.RefreshResourceVersionsAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Cancel the version check when leaving the page or closing the window, without popping up errors or re-creating the monitor.
        }
    }

    /// <summary>Stop the resource check of this page when you leave the page, and do not change the saved plan or history. </summary>
    public override Task OnNavigatedFromAsync()
    {
        Session.StopResourceMonitor(this);
        Session.StopCooldownMonitor(this);
        RunTargets.Deactivate();
        // The temporary selection of "CD by account" belongs to this page only; the session is shared with the new one-stop page, and the by plan setting is restored when leaving
        ResetCooldownViewAccount();
        return base.OnNavigatedFromAsync();
    }

    /// <summary>
    /// Page Loaded is the only entry point and is compatible with the navigation cache to re-enter the page.
    /// </summary>
    [RelayCommand]
    private Task OpenPageAsync() => OnNavigatedToAsync();

    /// <summary>Page Unloaded is the only exit entry and is compatible with navigation caching and window closing. </summary>
    [RelayCommand]
    private Task ClosePageAsync() => OnNavigatedFromAsync();

    /// <summary>
    /// Wait for the edit session to complete its first load (concurrent entries share the same load), then select the first plan.
    /// </summary>
    [RelayCommand]
    private async Task InitializeAsync()
    {
        await Session.InitializeAsync();
        if (!Session.IsInitialized)
            return;
        if (SelectedDocument is null || !Documents.Contains(SelectedDocument))
            SelectedDocument = Documents.FirstOrDefault();
        if (!_hasShownLoadMessage && Session.LoadMessage is { } message)
        {
            StatusMessage = message;
            _hasShownLoadMessage = true;
        }
        NotifyCommandStates();
    }

    /// <summary>
    /// Fill in the name in the pop-up window and select the setting plan to create a new plan and add it to the automatic save queue; it will not be created when canceling.
    /// </summary>
    [RelayCommand]
    private void NewPlan()
    {
        // 1. Pre-fill a non-overlapping default name, and the plan option takes the currently loaded setting plan.
        var baseName = "New mission plan";
        var suffix = 1;
        var name = baseName;
        while (Documents.Any(document => document.Name == name))
            name = baseName + " " + ++suffix;
        var viewModel = new PuloniaPlanCreationDialogViewModel(name, Session.Profiles);
        if (PuloniaPlanCreationDialog.Show(viewModel, Application.Current.MainWindow) is not { } creation)
            return;

        // 2. The selected plan is hung on the root node as a plan-level shared setting
        SelectedDocument = Session.CreatePlanDocument(creation.Name, creation.ProfileId);
        StatusMessage = $"New plan '{creation.Name}' has been created.";
    }

    /// <summary>
    /// Rename the specified plan via the input dialog; stable IDs, references, and historical positioning remain unchanged.
    /// </summary>
    [RelayCommand]
    private void RenamePlan(PuloniaTaskPlanDocumentViewModel? document)
    {
        if (document is null)
            return;
        var name = PromptDialog.Prompt("Please enter a new plan name.", "Rename task plan", document.Name).Trim();
        if (string.IsNullOrWhiteSpace(name) || name == document.Name)
            return;
        SelectedDocument = document;
        document.Name = name;
        StatusMessage = $"Plan has been renamed to '{name}'.";
    }

    /// <summary>
    /// After explicit user confirmation, the current plan is reread from disk and its in-memory draft is discarded.
    /// </summary>
    [RelayCommand]
    private async Task ReloadAsync()
    {
        if (SelectedDocument is { } document)
            await Session.ReloadDocumentAsync(document);
    }

    /// <summary>
    /// Added normal grouping at explicit right-click target location.
    /// </summary>
    [RelayCommand]
    private void AddGroup(PuloniaTaskNodeViewModel? targetNode)
    {
        if (!TryGetInsertionPoint(targetNode, out var document, out var parent, out var index))
            return;
        var name = PromptDialog.Prompt("Please fill in the group name first; canceling will not create a placeholder node.", "Add group", "new group").Trim();
        if (string.IsNullOrWhiteSpace(name))
            return;
        document.InsertNode(new PuloniaTask { Name = name, TaskType = "group" }, parent, index);
        StatusMessage = $"Group '{name}' has been added.";
    }

    /// <summary>
    /// Add an independent task at the specified node location. Parameters are assembled by XAML's MultiBinding as [target node, task type].
    /// Independent tasks without editable parameters are directly inserted with the display name; if there are parameters, a new pop-up window is opened, and the exclusive setting interface of the independent task is displayed first.
    /// </summary>
    /// <param name="parameters">The 0th item is the target node, and the 1st item is the task type of the independent task. </param>
    [RelayCommand]
    private void AddSoloTask(object[]? parameters)
    {
        // 1. Parse the target node and task type passed in by the menu; ignore it when the menu has not yet completed binding.
        if (parameters is not [PuloniaTaskNodeViewModel targetNode, string taskType, ..])
            return;
        var definition = Session.TaskService.Definitions.FirstOrDefault(item => item.TaskType == taskType);
        if (definition is null)
        {
            StatusMessage = $"Task type {taskType} is not registered.";
            return;
        }
        if (!TryGetInsertionPoint(targetNode, out var document, out var parent, out var index))
            return;

        // 2. Independent tasks without parameters do not pop up and are inserted directly; the parameters remain empty and the default value of the capability is used during runtime.
        var task = new PuloniaTask { Name = definition.DisplayName, TaskType = definition.TaskType };
        if (PuloniaSoloTaskExecutor.HasEditableParameters(definition))
        {
            // 3. For independent tasks with parameters, a new pop-up window will be opened based on the inherited value at the insertion position, and the plan will be written after confirmation.
            var viewModel = new PuloniaSoloTaskCreationDialogViewModel(definition, _soloTaskRegistry,
                document.PreviewEffectiveParameters(task, parent));
            if (PuloniaSoloTaskCreationDialog.Show(viewModel, Application.Current.MainWindow) is not { } created)
                return;
            task = created;
        }
        document.InsertNode(task, parent, index);
        StatusMessage = $"Task '{task.Name}' has been added.";
    }

    /// <summary>
    /// Add a new map tracking task at the specified node location.
    /// </summary>
    [RelayCommand]
    private Task AddPathingTask(PuloniaTaskNodeViewModel? targetNode)
        => AddTaskAsync(targetNode, "pathing");

    /// <summary>
    /// Add a JS script task at the specified node location.
    /// </summary>
    [RelayCommand]
    private Task AddJavascriptTask(PuloniaTaskNodeViewModel? targetNode)
        => AddTaskAsync(targetNode, "javascript");

    /// <summary>
    /// Add a recording and playback task at the specified node location.
    /// </summary>
    [RelayCommand]
    private Task AddKeyMouseTask(PuloniaTaskNodeViewModel? targetNode)
        => AddTaskAsync(targetNode, "keymouse");

    /// <summary>
    /// Add a new Shell task at the specified node location.
    /// </summary>
    [RelayCommand]
    private Task AddShellTask(PuloniaTaskNodeViewModel? targetNode)
        => AddTaskAsync(targetNode, "shell");

    /// <summary>
    /// Adds an in-process C# task at the specified node location.
    /// </summary>
    [RelayCommand]
    private Task AddCSharpTask(PuloniaTaskNodeViewModel? targetNode)
        => AddTaskAsync(targetNode, "csharp");

    /// <summary>
    /// Create leaf tasks at explicit target nodes by type.
    /// </summary>
    private async Task AddTaskAsync(PuloniaTaskNodeViewModel? targetNode, string taskType)
    {
        if (targetNode is null)
            return;
        // 1. Select resources and common run options
        var creation = PuloniaTaskCreationDialog.Show(Session.TaskService.Definitions, Session.ResourceCatalog, taskType,
            owner: Application.Current.MainWindow);
        if (creation is null)
            return;
        var task = creation.Task;

        // 2. When the JS project declares settings_html or settings_ui, the settings window will pop up after adding it, consistent with the independent task; if it is canceled, it will not be added.
        var resourceBaseDirectory = Session.TaskService.Definitions
            .FirstOrDefault(definition => definition.TaskType == task.TaskType)?.ResourceBaseDirectory;
        if (!await PuloniaJavaScriptTaskCreationSettings.EditAsync(creation, resourceBaseDirectory,
                basicFormEdited: false, Application.Current.MainWindow))
            return;

        // 3. Insert the task tree once after confirmation.
        if (!TryGetInsertionPoint(targetNode, out var document, out var parent, out var index))
            return;
        document.InsertNode(task, parent, index);
        StatusMessage = $"Task '{task.Name}' has been added.";
    }

    /// <summary>
    /// Edit any visible task node in the independent pop-up window; independent tasks display their exclusive setting interface first.
    /// </summary>
    [RelayCommand]
    private void EditNodeConfiguration(PuloniaTaskNodeViewModel? node)
    {
        if (node is null || node.IsRoot)
            return;
        // The edited node is selected before opening, and the task remains on the tree after closing.
        SelectedDocument = node.Document;
        node.Document.SelectedNode = node;
        var definition = Session.TaskService.Definitions.FirstOrDefault(item => item.TaskType == node.TaskType);
        var dialog = new PuloniaTaskNodeSettingsDialog(
            new PuloniaTaskNodeSettingsDialogViewModel(Session, node, definition, _soloTaskRegistry, _settingsDialogs))
        {
            Owner = Application.Current.MainWindow
        };
        if (dialog.ShowDialog() == true)
            StatusMessage = $"The configuration of '{node.Name}' has been saved.";
    }

    /// <summary>
    /// Open the shared settings window of the node (including the plan root); the modification takes effect immediately and is propagated downwards. Leaves that do not use the shared settings will not be opened.
    /// </summary>
    [RelayCommand]
    private void EditNodeSharedSettings(PuloniaTaskNodeViewModel? node)
    {
        if (node is null || _settingsDialogs is null)
            return;
        if (node.IsLeaf && node.Document.GetSharedSettingUsage(node).Keys is not { Count: > 0 })
        {
            StatusMessage = $"Tasks such as '{node.Name}' do not use shared settings. Please modify the task parameters in 'Edit Configuration'.";
            return;
        }
        SelectedDocument = node.Document;
        _settingsDialogs.EditSharedSettings(new PuloniaSharedSettingsEditorViewModel(
            new PuloniaNodeSharedSettingsTarget(node), Session, _settingsDialogs));
    }

    /// <summary>Open plan-level sharing settings (plan root node), which will be passed to all tasks in the plan. </summary>
    [RelayCommand]
    private void EditPlanSharedSettings(PuloniaTaskPlanDocumentViewModel? document)
    {
        if ((document ?? SelectedDocument) is not { } target)
            return;
        EditNodeSharedSettings(target.RootNode);
    }

    /// <summary>Open the setting plan management. </summary>
    [RelayCommand]
    private void ManageSettingsProfiles()
    {
        if (_settingsDialogs is null)
            return;
        _settingsDialogs.ManageProfiles(Session, null);
    }

    /// <summary>
    /// Adding reference nodes to other plans does not copy the contents of the target plan; subsequent modifications to the target plan will take effect simultaneously.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanAddPlanReference))]
    private async Task AddPlanReferenceAsync(PuloniaTaskNodeViewModel? targetNode)
    {
        if (targetNode is null)
            return;
        SelectedDocument = targetNode.Document;
        if (!CanAddPlanReference)
            return;

        // The reference target is low-frequency selection, and the selector pops up on demand to avoid long-term occupation of tree table space.
        var selector = new ComboBox
        {
            DisplayMemberPath = nameof(PuloniaTaskPlanDocumentViewModel.Name),
            ItemsSource = ReferencePlans,
            SelectedIndex = 0,
            MinWidth = 280
        };
        var dialog = new PromptDialog("Select the task plan to be referenced; subsequent modifications to the plan will affect this location simultaneously.", "Reference an existing task plan", selector, null);
        if (dialog.ShowDialog() != true
            || selector.SelectedItem is not PuloniaTaskPlanDocumentViewModel referencePlan)
            return;
        var sourceDocument = targetNode.Document;

        if (Session.WouldCreatePlanReferenceCycle(sourceDocument, referencePlan))
        {
            StatusMessage = $"Cannot reference '{referencePlan.Name}': the two plans would reference each other.";
            await ThemedMessageBox.ErrorAsync(StatusMessage, "Unable to reference task plan");
            return;
        }

        // The reference must point to the dropped version; if the target is still in the anti-shake window, its automatic saving will be completed immediately without user confirmation.
        if (referencePlan.IsDirty && !await Session.SaveDocumentAsync(referencePlan))
            return;

        // The user may still switch plans while saving the reference target; the insertion position is always based on the node where the right-click operation was initiated.
        if (!TryGetInsertionPoint(targetNode, out var document, out var parent, out var index))
            return;
        var reference = new PuloniaTask
        {
            Name = "Quote:" + referencePlan.Name,
            TaskType = "group",
            Source = new PuloniaTaskSource { Kind = "plan", PlanId = referencePlan.Id }
        };
        document.InsertNode(reference, parent, index);
        StatusMessage = $"Plan '{referencePlan.Name}' has been referenced.";
    }

    /// <summary>
    /// Pastes an in-process clipboard subtree to an explicit target location and asks what to do when inheriting changes.
    /// </summary>
    [RelayCommand]
    private async Task PasteAsync(PuloniaTaskNodeViewModel? targetNode)
    {
        var clipboard = Session.Clipboard;
        if (!TryGetInsertionPoint(targetNode, out var document, out var parent, out var index)
            || !clipboard.TryCreatePaste(out var source, out var pasted, out var effectiveParameters, out var outerSettings)
            || source is null || pasted is null)
            return;

        if (document.HasPasteInheritanceDifference(source, pasted, effectiveParameters, parent))
        {
            var result = await ThemedMessageBox.ShowAsync(
                $"The copied content is from '{clipboard.SourcePlanName}', and the shared settings inherited by the target location will change some of the effective settings. \n\n" +
                "Select 'Yes': the settings in effect at the time of copying are retained, and different items are written on the pasted node. \n" +
                "Select No: Use the inherited results from the target location. \nSelect “Cancel”: Do not paste.",
                "Setting differences found when pasting", MessageBoxButton.YesNoCancel,
                ThemedMessageBox.MessageBoxIcon.Question, MessageBoxResult.Cancel);
            if (result == MessageBoxResult.Cancel)
                return;
            if (result == MessageBoxResult.Yes)
                document.PreserveCopiedSettings(pasted, outerSettings, parent);
        }

        document.InsertNode(pasted, parent, index);
        StatusMessage = "Pasted; the pasted task is an independent copy, and modifications will not affect the original task.";
    }

    /// <summary>
    /// Reuse DragOver's complete legality judgment when dragging into the target.
    /// </summary>
    public void DragEnter(IDropInfo dropInfo) => DragOver(dropInfo);

    /// <summary>
    /// Check the tree drag target and disable root node movement, cross-document movement and dragging of its own descendants.
    /// </summary>
    public void DragOver(IDropInfo dropInfo)
    {
        dropInfo.Effects = DragDropEffects.None;
        if (dropInfo.Data is PuloniaTaskPlanDocumentViewModel sourceDocument)
        {
            if (Documents.Contains(sourceDocument)
                && (dropInfo.TargetItem is null or PuloniaTaskPlanDocumentViewModel))
            {
                dropInfo.Effects = DragDropEffects.Move;
                dropInfo.DropTargetAdorner = DropTargetAdorners.Insert;
            }
            return;
        }

        if (dropInfo.Data is not PuloniaTaskNodeViewModel source || source.IsRoot
            || dropInfo.TargetItem is not PuloniaTaskNodeViewModel target
            || !ReferenceEquals(source.Document, target.Document)
            || !TryResolveDropTarget(source, target, dropInfo.InsertPosition, out _, out _))
            return;

        dropInfo.Effects = DragDropEffects.Move;
        dropInfo.DropTargetAdorner = target.CanAcceptChildren
                                     && dropInfo.InsertPosition == RelativeInsertPosition.TargetItemCenter
            ? DropTargetAdorners.Highlight
            : DropTargetAdorners.Insert;
    }

    /// <summary>
    /// No need to retain extra drag state when leaving a potential target.
    /// </summary>
    public void DragLeave(IDropInfo dropInfo)
    {
    }

    /// <summary>
    /// Submit a legal drag as an undoable tree move, or adjust the plan list order.
    /// </summary>
    public void Drop(IDropInfo dropInfo)
    {
        if (dropInfo.Data is PuloniaTaskPlanDocumentViewModel document)
        {
            if (Session.MoveDocument(document, dropInfo.InsertIndex))
            {
                SelectedDocument = document;
                StatusMessage = $"The order of the plan list for '{document.Name}' has been adjusted.";
            }
            return;
        }

        if (dropInfo.Data is not PuloniaTaskNodeViewModel source
            || dropInfo.TargetItem is not PuloniaTaskNodeViewModel target
            || !TryResolveDropTarget(source, target, dropInfo.InsertPosition, out var parent, out var index))
            return;
        // Moving across parent nodes may change inherited sharing settings, and display a modeless prompt when there are changes.
        var settingsChange = source.Document.MoveNodeTrackingSettings(source, parent, index);
        ShowMoveSettingsNotice(settingsChange);
        StatusMessage = $"'{source.Name}' moved.";
    }

    /// <summary>
    /// Refreshing after switching the current plan can reference the plan list, record range, trigger configuration and command status.
    /// </summary>
    partial void OnSelectedDocumentChanged(PuloniaTaskPlanDocumentViewModel? oldValue,
        PuloniaTaskPlanDocumentViewModel? newValue)
    {
        RefreshReferencePlans();
        History.PlanFilterId = newValue?.Id;
        // The temporary selection of "CD by account" is only valid for the current plan. After switching plans, the by-plan setting will be restored.
        ResetCooldownViewAccount();
        NotifyCooldownAccountChanged();
        NotifyCommandStates();
        NotifyRunAccountChanged();
        TriggerSettings.Document = newValue;
        // The mobile prompt is only for the current plan and will not be retained after switching plans.
        ShowMoveSettingsNotice(null);
    }

    /// <summary>
    /// Paste and list commands are refreshed when documents within a session change; run account display is synchronized when the current plan is revoked or reread.
    /// </summary>
    private void OnSessionDocumentChanged(object? sender, EventArgs e)
    {
        NotifyCommandStates();
        if (ReferenceEquals(sender, SelectedDocument))
            NotifyRunAccountChanged();
    }

    /// <summary>
    /// Synchronize page properties and commands after session busy status changes.
    /// </summary>
    private void OnSessionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PuloniaPlanEditingSession.IsBusy))
            return;
        OnPropertyChanged(nameof(IsBusy));
        NotifyCommandStates();
    }

    /// <summary>
    /// The new position is determined based on the explicit target node: append within the group and insert after the leaf.
    /// </summary>
    private bool TryGetInsertionPoint(PuloniaTaskNodeViewModel? targetNode,
        out PuloniaTaskPlanDocumentViewModel document,
        out PuloniaTaskNodeViewModel parent, out int index)
    {
        document = null!;
        parent = null!;
        index = 0;
        if (targetNode is null || !Documents.Contains(targetNode.Document))
            return false;

        document = targetNode.Document;
        var root = document.RootNode;
        SelectedDocument = document;
        document.SelectedNode = targetNode;
        if (targetNode.CanAcceptChildren)
        {
            parent = targetNode;
            index = targetNode.Children.Count;
            return true;
        }
        if (targetNode.Parent is { } targetParent)
        {
            var targetIndex = targetParent.Children.IndexOf(targetNode);
            if (targetIndex < 0)
                return false;
            parent = targetParent;
            index = targetIndex + 1;
            return true;
        }
        parent = root;
        index = root.Children.Count;
        return true;
    }

    /// <summary>
    /// Resolve drag relative position into target parent node and insertion index.
    /// </summary>
    private static bool TryResolveDropTarget(PuloniaTaskNodeViewModel source, PuloniaTaskNodeViewModel target,
        RelativeInsertPosition position, out PuloniaTaskNodeViewModel parent, out int index)
    {
        parent = null!;
        index = 0;
        if (ReferenceEquals(source, target) || source.ContainsDescendant(target))
            return false;
        if (target.CanAcceptChildren && position == RelativeInsertPosition.TargetItemCenter)
        {
            parent = target;
            index = target.Children.Count;
            return true;
        }
        if (target.Parent is null)
            return false;
        parent = target.Parent;
        if (!parent.CanAcceptChildren && !ReferenceEquals(source.Parent, parent))
            return false;
        index = parent.Children.IndexOf(target);
        if (position is RelativeInsertPosition.AfterTargetItem or RelativeInsertPosition.TargetItemCenter)
            index++;
        return index >= 0;
    }

    /// <summary>
    /// Rebuild the list of referable plans and avoid referencing the current plan by default.
    /// </summary>
    private void RefreshReferencePlans()
    {
        ReferencePlans.Clear();
        foreach (var document in Documents.Where(document => !ReferenceEquals(document, SelectedDocument)))
            ReferencePlans.Add(document);
        OnPropertyChanged(nameof(CanAddPlanReference));
        AddPlanReferenceCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Notification source generation command recalculates executable status.
    /// </summary>
    private void NotifyCommandStates()
    {
        // The selected change of the document is also notified here, and the toolbar object is refreshed accordingly.
        NotifyToolbarTargets();
        OnPropertyChanged(nameof(CanPaste));
        OnPropertyChanged(nameof(CanAddPlanReference));
        OnPropertyChanged(nameof(CanRunPlan));
        AddPlanReferenceCommand.NotifyCanExecuteChanged();
        RunPlanCommand.NotifyCanExecuteChanged();
        PreviewRunCommand.NotifyCanExecuteChanged();
        ShowRouteCooldownsCommand.NotifyCanExecuteChanged();
        CopyPlanCommand.NotifyCanExecuteChanged();
        DeletePlanCommand.NotifyCanExecuteChanged();
    }
}
