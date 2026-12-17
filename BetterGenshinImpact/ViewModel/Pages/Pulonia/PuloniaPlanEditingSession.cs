using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Remote;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.Service.Instance;
using BetterGenshinImpact.View.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>
/// A single editing session shared by the task plan page and the new one-stop page: holds all plan documents and is responsible for loading, automatic saving, plan addition, deletion and import,
/// Resource version checking and running commits. Page selections, menus, and popup inputs stay in their respective page view models.
/// </summary>
public partial class PuloniaPlanEditingSession : ObservableObject
{
    /// <summary>
    /// The time to wait for disk writing after continuous editing is completed to avoid meaningless intermediate revisions caused by quick checking or dragging.
    /// </summary>
    private const int AutoSaveDelayMilliseconds = 350;

    /// <summary>
    /// File storage service for plans, settings, and editor metadata.
    /// </summary>
    private readonly PuloniaTaskStore _store;

    /// <summary>Pulonia storage for trigger settings to list instance directories when none are injected. </summary>
    internal PuloniaTaskStore Store => _store;

    /// <summary>
    /// Settings currently loaded from storage, sorted by name.
    /// </summary>
    private IReadOnlyList<PuloniaSettingsProfile> _profiles = [];

    /// <summary>
    /// An auto-save delay for each plan's current pending execution, used to consolidate consecutive operations over a short period of time.
    /// </summary>
    private readonly Dictionary<PuloniaTaskPlanDocumentViewModel, CancellationTokenSource> _autoSaveDelays = [];

    /// <summary>
    /// The first loading task; the entrance to the two pages reuses the same load. If it fails, it will be read again next time.
    /// </summary>
    private Task? _initialization;

    /// <summary>
    /// Whether the session is performing file reading and writing or batch operations; the two pages are shared, and other entire planned operations are prohibited during this period.
    /// </summary>
    [ObservableProperty]
    private bool _isBusy;

    /// <summary>
    /// Whether the first load has been successfully completed; on failure, configurations that have not yet been loaded must not be created and overwritten.
    /// </summary>
    [ObservableProperty]
    private bool _isInitialized;

    /// <summary>
    /// In-process clipboard used for cross-schedule copying.
    /// </summary>
    public PuloniaTaskClipboardService Clipboard { get; }

    /// <summary>
    /// Unified task submission, status query and cancellation services.
    /// </summary>
    public IPuloniaTaskService TaskService { get; }

    /// <summary>
    /// Resource index used by task creation pop-up window and resource check.
    /// </summary>
    public PuloniaTaskResourceCatalog ResourceCatalog { get; }

    /// <summary>
    /// The master instance delivers the entire run to the client instance ("Run on") and tracks its status; it is empty when not registered and can only run on this instance.
    /// </summary>
    public PuloniaRunDispatcher? RunDispatcher { get; }

    /// <summary>
    /// Application services for the account directory, the instance's current account, and account progress (completion records); route CD markers, overview, and clear records all pass through it.
    /// </summary>
    public IPuloniaAccountService AccountService { get; }

    /// <summary>
    /// For ordinary task plans, the list of task plan pages is directly bound to this collection.
    /// </summary>
    public ObservableCollection<PuloniaTaskPlanDocumentViewModel> Documents { get; } = [];

    /// <summary>
    /// It only belongs to the configuration of the one-stop entrance, which is separate from the ordinary task plan list.
    /// </summary>
    public ObservableCollection<PuloniaTaskPlanDocumentViewModel> OneDragonDocuments { get; } = [];

    /// <summary>
    /// Full editing session for saving, reference verification and resource checking.
    /// </summary>
    internal IEnumerable<PuloniaTaskPlanDocumentViewModel> AllDocuments => Documents.Concat(OneDragonDocuments);

    /// <summary>
    /// Other pages (such as "Specified plans for this account" in the account page overview) request the plan ID to be opened; it is taken and selected when the task plan page or new one-stop page is entered.
    /// The session is a singleton, and only the last request is retained.
    /// </summary>
    private string? _pendingOpenPlanId;

    /// <summary> Make a note of the plan you want to open, and the caller then navigates to the corresponding page. </summary>
    /// <param name="planId">Plan ID</param>
    internal void RequestOpenPlan(string planId) => _pendingOpenPlanId = planId;

    /// <summary>
    /// Take away the request that opened the plan: when the requested plan is in <paramref name="documents"/> return it and clear the request, otherwise keep the request (belonging to another page).
    /// </summary>
    /// <param name="documents">Call the plan collection </param> displayed on the page
    /// <returns>The plan to be selected; null if there is no request belonging to this page</returns>
    internal PuloniaTaskPlanDocumentViewModel? TakeOpenPlanRequest(IEnumerable<PuloniaTaskPlanDocumentViewModel> documents)
    {
        if (_pendingOpenPlanId is not { } planId || documents.FirstOrDefault(document => document.Id == planId) is not { } target)
            return null;
        _pendingOpenPlanId = null;
        return target;
    }

    /// <summary>
    /// The most recently loaded result description is displayed on the page you enter for the first time.
    /// </summary>
    public string? LoadMessage { get; private set; }

    /// <summary>
    /// The result or progress description of the session operation; displayed at the page's discretion.
    /// </summary>
    public event EventHandler<string>? StatusReported;

    /// <summary>
    /// Changes in the content, selection, or save state of a document within any session; sender is the document that changed.
    /// </summary>
    public event EventHandler? DocumentChanged;

    /// <summary>
    /// Establishes an editing session; the construction process does not read or write files.
    /// </summary>
    /// <param name="store">Plan and preset storage. </param>
    /// <param name="clipboard">Cross-plan clipboard. </param>
    /// <param name="taskService">Task service. </param>
    /// <param name="resourceCatalog">Resource Index. </param>
    /// <param name="accountService">Account directory, instance current account and account progress; if empty, create it using the same storage as the main instance (for testing). </param>
    /// <param name="runDispatcher">The main instance delivers the entire run to the client of the sub-instance; when it is empty, it can only be run in this instance (for testing). </param>
    public PuloniaPlanEditingSession(PuloniaTaskStore store, PuloniaTaskClipboardService clipboard,
        IPuloniaTaskService taskService, PuloniaTaskResourceCatalog resourceCatalog,
        IPuloniaAccountService? accountService = null, PuloniaRunDispatcher? runDispatcher = null)
    {
        _store = store;
        Clipboard = clipboard;
        TaskService = taskService;
        ResourceCatalog = resourceCatalog;
        RunDispatcher = runDispatcher;
        AccountService = accountService
                         ?? new PuloniaAccountService(store, new PuloniaInstanceKeyProvider(PuloniaInstanceKey.Primary));
        _repositoryManagementService = new PuloniaRepositoryManagementService(resourceCatalog.Repositories);
        _resourceVersionService = new PuloniaTaskResourceVersionService(resourceCatalog);
    }

    /// <summary>
    /// The plan, preset and expansion state are loaded for the first time; the same task is reused when loading or has been successful, and reloading is allowed after failure.
    /// </summary>
    public Task InitializeAsync()
    {
        if (_initialization is { IsCompleted: true } && !IsInitialized)
            _initialization = null;
        return _initialization ??= InitializeCoreAsync();
    }

    /// <summary>
    /// Read all documents; empty storage creates a new normal plan waiting for autosave.
    /// </summary>
    private async Task InitializeCoreAsync()
    {
        IsBusy = true;
        try
        {
            // 1. Read the setting scheme, plan and editor expansion status; damaged scheme and plan files are skipped and prompted, and the files remain on the disk
            var profiles = await _store.ListProfilesAsync();
            _profiles = profiles.Items;
            var plans = await _store.ListPlansWithFailuresAsync();
            var viewState = await LoadViewStateAsync();

            // 2. Create documents according to purpose; make a general plan when using it for the first time
            Documents.Clear();
            OneDragonDocuments.Clear();
            foreach (var plan in plans.Items)
            {
                viewState.CollapsedTaskIds.TryGetValue(plan.Id, out var collapsed);
                AddDocument(new PuloniaTaskPlanDocumentViewModel(plan, _profiles, Clipboard, isNew: false, collapsed));
            }
            IsInitialized = true;
            if (Documents.Count == 0)
                CreatePlanDocument("My mission plan");
            var failures = plans.Failures.Concat(profiles.Failures).ToArray();
            var failureNotice = failures.Length == 0 ? null
                : $"{failures.Length} plan or setup files could not be read and were skipped (the files were not deleted):" + string.Join("；", failures.Select(item => item.ToString()));
            LoadMessage = string.Join("\n", new[] { TaskService.RecoveryNotice, failureNotice }.OfType<string>()) is { Length: > 0 } notice
                ? notice
                : $"{Documents.Count} plans and {_profiles.Count} settings loaded.";
            if (failureNotice is not null)
            {
                ReportStatus(failureNotice);
                await ThemedMessageBox.WarningAsync(failureNotice, "Part of the task plan cannot be read");
            }
        }
        catch (Exception ex)
        {
            LoadMessage = "Loading failed:" + ex.Message;
            ReportStatus(LoadMessage);
            await ThemedMessageBox.ErrorAsync(LoadMessage, "Unable to load task schedule");
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Reports the results or progress of session operations.
    /// </summary>
    /// <param name="message">User-facing instructions. </param>
    internal void ReportStatus(string message) => StatusReported?.Invoke(this, message);

    /// <summary>
    /// Read the saved account directory (create "My Account" when using it for the first time) for use by the running account entrance of the page.
    /// </summary>
    /// <returns>A separate copy of the account directory. </returns>
    internal Task<PuloniaGenshinAccountSettings> LoadAccountDirectoryAsync() => _store.LoadAccountSettingsAsync();

    /// <summary>
    /// Create a new common plan with a root group and add it to the auto-save queue.
    /// </summary>
    /// <param name="name">Plan name. </param>
    /// <param name="profileId">The setting plan ID hanging on the plan root node; empty means no plan is used. </param>
    /// <returns>New planning document. </returns>
    internal PuloniaTaskPlanDocumentViewModel CreatePlanDocument(string name, string? profileId = null)
    {
        // The plan-level plan is hung on the root node and has the same effect as selecting the plan in "Plan Sharing Settings"
        var plan = new PuloniaTaskPlan
        {
            Name = name,
            RootTask = new PuloniaTask { Name = name, TaskType = "group", ProfileId = profileId }
        };
        var document = new PuloniaTaskPlanDocumentViewModel(plan, _profiles, Clipboard, isNew: true);
        AddDocument(document);
        ScheduleAutoSave(document);
        return document;
    }

    /// <summary>Create an independent one-stop plan, and each node will have a stable ID by default. </summary>
    /// <param name="name">Configuration name. </param>
    /// <returns>New one-stop configuration. </returns>
    internal PuloniaTaskPlanDocumentViewModel CreateOneDragonConfiguration(string name)
    {
        var document = new PuloniaTaskPlanDocumentViewModel(
            PuloniaOneDragonDefaults.CreatePlan(name, TaskService.Definitions), _profiles, Clipboard, isNew: true);
        AddDocument(document);
        ScheduleAutoSave(document);
        return document;
    }

    /// <summary>
    /// Add the document to the session and subscribe to its editing status changes.
    /// </summary>
    /// <param name="document">Plan document. </param>
    private void AddDocument(PuloniaTaskPlanDocumentViewModel document)
    {
        document.SetDefinitions(TaskService.Definitions);
        if (document.Purpose == PuloniaTaskPlanPurpose.OneDragon) OneDragonDocuments.Add(document);
        else Documents.Add(document);
        document.Changed += OnDocumentChanged;
        document.ContentChanged += OnDocumentContentChanged;
        document.ViewStateChanged += OnDocumentViewStateChanged;
    }

    /// <summary>
    /// Unsubscribe from document events, only called after file deletion is successful.
    /// </summary>
    /// <param name="document">Deleted planning document. </param>
    private void DetachDocument(PuloniaTaskPlanDocumentViewModel document)
    {
        document.Changed -= OnDocumentChanged;
        document.ContentChanged -= OnDocumentContentChanged;
        document.ViewStateChanged -= OnDocumentViewStateChanged;
        Documents.Remove(document);
        OneDragonDocuments.Remove(document);
    }

    /// <summary>
    /// When the document changes, it is forwarded to the page refresh command and trigger list.
    /// </summary>
    private void OnDocumentChanged(object? sender, EventArgs e) => DocumentChanged?.Invoke(sender, e);

    /// <summary>
    /// After the plan content changes, refresh the resource statistics and arrange automatic saving; if the saving fails, wait for the next real edit and try again.
    /// </summary>
    private void OnDocumentContentChanged(object? sender, EventArgs e)
    {
        // Invalidation statistics are removed immediately after deleting a node, modifying a path, or revoking; the disk version is reread by the page check loop.
        UpdateResourceSummaries(GetResourceDocuments());
        NotifyResourceCommands();
        // Structural or shared settings changes may change route CD rules, recalculating task tree markers after debounce.
        ScheduleCooldownRefresh();
        if (sender is PuloniaTaskPlanDocumentViewModel { IsDirty: true, LastSaveError: null } document)
            ScheduleAutoSave(document);
    }

    /// <summary>
    /// Rescheduling the automatic save of the specified schedule; only the last deferred task is retained for short consecutive operations.
    /// </summary>
    /// <param name="document">Plan document. </param>
    internal void ScheduleAutoSave(PuloniaTaskPlanDocumentViewModel document)
    {
        if (!AllDocuments.Contains(document) || document.IsDeleted
            || !document.IsDirty || document.LastSaveError is not null)
            return;

        CancelPendingAutoSave(document);
        var cancellation = new CancellationTokenSource();
        _autoSaveDelays[document] = cancellation;
        _ = AutoSaveAfterDelayAsync(document, cancellation);
    }

    /// <summary>
    /// Save the plan after waiting for the anti-shake time; canceling only terminates the delay that has not yet started and does not interrupt atomic file replacement.
    /// </summary>
    private async Task AutoSaveAfterDelayAsync(PuloniaTaskPlanDocumentViewModel document,
        CancellationTokenSource cancellation)
    {
        try
        {
            await Task.Delay(AutoSaveDelayMilliseconds, cancellation.Token);
            if (AllDocuments.Contains(document) && document.IsDirty)
                await SaveDocumentAsync(document);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // The new operation has been rescheduled and saved, and this delay ended normally.
        }
        finally
        {
            if (_autoSaveDelays.TryGetValue(document, out var current)
                && ReferenceEquals(current, cancellation))
                _autoSaveDelays.Remove(document);
            cancellation.Dispose();
        }
    }

    /// <summary>
    /// Cancel the automatic save of the specified plan that is still waiting for anti-shake.
    /// </summary>
    private void CancelPendingAutoSave(PuloniaTaskPlanDocumentViewModel document)
    {
        if (_autoSaveDelays.Remove(document, out var cancellation))
            cancellation.Cancel();
    }

    /// <summary>
    /// Save the specified plan document; automatic save, commit immediately before establishing a reference, and save before running share this serial entry.
    /// Saves of the same document are queued through the save gate that comes with the document. After deletion, saves in the queue are directly exited.
    /// </summary>
    /// <param name="document">Plan document. </param>
    /// <returns>Returns true when it has been saved or does not need to be saved. </returns>
    internal async Task<bool> SaveDocumentAsync(PuloniaTaskPlanDocumentViewModel document)
    {
        if (document.IsDeleted)
            return false;
        CancelPendingAutoSave(document);
        await document.SaveGate.WaitAsync();
        try
        {
            // The deletion may be completed while waiting for the save gate this time and must be checked again before actually writing to the disk.
            if (document.IsDeleted)
                return false;
            if (!document.IsDirty)
                return true;

            // Store copies the current model before yielding the thread for the first time; new edits that occur during the save remain in memory and are saved again after this completion.
            var saved = await _store.SavePlanAsync(document.Plan);
            document.AcceptAutoSaved(saved);
            if (saved.Revision == 1)
                _ = PersistPlanOrderAsync();
            return true;
        }
        catch (Exception ex)
        {
            document.SetSaveError(ex.Message);
            var message = $"'{document.Name}' failed to save, the modifications are still retained on the current page: {ex.Message}";
            ReportStatus(message);
            await ThemedMessageBox.ErrorAsync(message, "Failed to save task plan");
            return false;
        }
        finally
        {
            document.SaveGate.Release();
            NotifyResourceCommands();
        }
    }

    /// <summary>
    /// After explicit user confirmation, the plan is reread from disk and its in-memory draft discarded.
    /// </summary>
    /// <param name="document">Plan document. </param>
    internal async Task ReloadDocumentAsync(PuloniaTaskPlanDocumentViewModel document)
    {
        if (document.IsDeleted || IsBusy)
            return;
        if (document.IsDirty)
        {
            var result = await ThemedMessageBox.ShowAsync(
                "Reloading will discard unsaved edits from the current plan. Do you want to continue?",
                "Reload task plan", MessageBoxButton.YesNo, ThemedMessageBox.MessageBoxIcon.Warning,
                MessageBoxResult.No);
            if (result != MessageBoxResult.Yes)
                return;
        }

        CancelPendingAutoSave(document);
        IsBusy = true;
        await document.SaveGate.WaitAsync();
        try
        {
            if (document.IsDeleted)
                return;
            var diskPlan = await _store.LoadPlanAsync(document.Id);
            if (diskPlan is null)
            {
                ReportStatus("The plan has not been saved and there is no reloadable version on disk.");
                ScheduleAutoSave(document);
                return;
            }
            document.ReplaceFromDisk(diskPlan);
            ReportStatus($"'{diskPlan.Name}' has been reloaded from disk.");
        }
        catch (Exception ex)
        {
            var message = "Reload failed, current content remains unchanged:" + ex.Message;
            ReportStatus(message);
            await ThemedMessageBox.ErrorAsync(message, "Task schedule reload failed");
            ScheduleAutoSave(document);
        }
        finally
        {
            document.SaveGate.Release();
            IsBusy = false;
        }
    }

    /// <summary>
    /// The entire scheduled operation only applies to documents that are still in the session and cannot be operated when busy.
    /// </summary>
    /// <param name="document">Plan document. </param>
    internal bool CanManagePlan(PuloniaTaskPlanDocumentViewModel? document)
        => !IsBusy && document is not null && AllDocuments.Contains(document) && !document.IsDeleted;

    /// <summary>
    /// Copy the current draft of a plan, join it to the same list with a unique name and instantly save it as a standalone plan.
    /// </summary>
    /// <param name="document">Source Plan. </param>
    /// <returns>Copy document; returns null if copy fails. </returns>
    internal async Task<PuloniaTaskPlanDocumentViewModel?> CopyPlanAsync(PuloniaTaskPlanDocumentViewModel document)
    {
        if (!CanManagePlan(document))
            return null;
        IsBusy = true;
        try
        {
            var documents = document.Purpose == PuloniaTaskPlanPurpose.OneDragon ? OneDragonDocuments : Documents;
            var plan = PuloniaTaskJson.CopyPlan(document.Plan);
            var baseName = document.Name + "- Copy";
            var name = baseName;
            var suffix = 1;
            while (documents.Any(item => item.Name == name))
                name = baseName + " " + ++suffix;
            if (plan.RootTask.Name == plan.Name)
                plan.RootTask.Name = name;
            plan.Name = name;

            var copy = new PuloniaTaskPlanDocumentViewModel(plan, _profiles, Clipboard, isNew: true);
            AddDocument(copy);
            // Copies are placed next to the source plan to facilitate comparison of edits after successive copies.
            documents.Move(documents.IndexOf(copy), documents.IndexOf(document) + 1);
            if (await SaveDocumentAsync(copy))
                ReportStatus($"Copied as '{name}'. The timing and shortcut key triggers of the copy are turned off by default and can be enabled in the trigger mode.");
            return copy;
        }
        catch (Exception ex)
        {
            var message = "Replication plan failed:" + ex.Message;
            ReportStatus(message);
            await ThemedMessageBox.ErrorAsync(message, "Unable to copy task schedule");
            return null;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// After confirmation, wait for the current save to end before deleting the plan file and moving out of the editing session; retain the draft if it fails.
    /// </summary>
    /// <param name="document">The plan to be deleted. </param>
    /// <returns> Returns true if the deletion is successful. </returns>
    internal async Task<bool> DeletePlanAsync(PuloniaTaskPlanDocumentViewModel document)
    {
        if (!CanManagePlan(document))
            return false;
        var answer = await ThemedMessageBox.ShowAsync(
            $"Are you sure you want to delete task plan '{document.Name}' and all its tasks and trigger configurations? This action cannot be undone. \n"
            + "Existing execution records will be retained; manual runs that have been started will continue to be executed according to the content when submitted.",
            "Delete task plan", MessageBoxButton.YesNo, ThemedMessageBox.MessageBoxIcon.Warning,
            MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes || !CanManagePlan(document))
            return false;

        IsBusy = true;
        CancelPendingAutoSave(document);
        await document.SaveGate.WaitAsync();
        try
        {
            // In addition to disk check, unsaved drafts are also checked to avoid automatic saving failure of other documents after deletion.
            var reference = AllDocuments.FirstOrDefault(other => !ReferenceEquals(other, document)
                && EnumeratePlanReferenceIds(other.Plan.RootTask).Contains(document.Id));
            if (reference is not null)
                throw new InvalidOperationException($"Plan '{reference.Name}' still references this plan. Please remove the reference before deleting it.");
            await _store.DeletePlanAsync(document.Id, document.Revision);

            // The event subscription will be released only if the file is deleted successfully; the queued save will be exited through the deletion mark and will not be rewritten to the disk.
            var hadCollapsedNodes = document.GetCollapsedNodeIds().Count > 0;
            document.IsDeleted = true;
            DetachDocument(document);
            UpdateResourceSummaries(GetResourceDocuments());
            ReportStatus($"Task plan '{document.Name}' has been deleted and the execution record has been retained.");
            await PersistPlanOrderAsync();
            // The expanded status is only rewritten when the deleted plan has folded records. In other cases, there is no need to write to the disk.
            if (hadCollapsedNodes)
                ScheduleViewStateSave();
            return true;
        }
        catch (Exception ex)
        {
            var message = "Delete plan failed, current content has been retained:" + ex.Message;
            ReportStatus(message);
            await ThemedMessageBox.ErrorAsync(message, "Unable to delete task schedule");
            return false;
        }
        finally
        {
            document.SaveGate.Release();
            // When deletion fails, autosaves that were canceled while waiting need to be rescheduled.
            if (!document.IsDeleted)
                ScheduleAutoSave(document);
            IsBusy = false;
        }
    }

    /// <summary>
    /// Move documents in the normal schedule list and persist the current order as interface-independent metadata.
    /// </summary>
    /// <param name="document">Moved plan. </param>
    /// <param name="insertIndex">Drag the target insertion position. </param>
    /// <returns>Returns true when the order does change. </returns>
    internal bool MoveDocument(PuloniaTaskPlanDocumentViewModel document, int insertIndex)
    {
        var sourceIndex = Documents.IndexOf(document);
        if (sourceIndex < 0)
            return false;
        var targetIndex = Math.Clamp(insertIndex, 0, Documents.Count);
        if (sourceIndex < targetIndex)
            targetIndex--;
        if (sourceIndex == targetIndex)
            return false;

        Documents.Move(sourceIndex, targetIndex);
        _ = PersistPlanOrderAsync();
        return true;
    }

    /// <summary>
    /// Save the order of the plan list; failure only affects the display order for the next startup and does not roll back the current editing session.
    /// </summary>
    private async Task PersistPlanOrderAsync()
    {
        try
        {
            await _store.SavePlanOrderAsync(AllDocuments.Select(document => document.Id).ToArray());
        }
        catch (Exception ex)
        {
            var message = "The schedule content is not affected, but the list sequence fails to be saved:" + ex.Message;
            ReportStatus(message);
            await ThemedMessageBox.ErrorAsync(message, "Unable to save planning sequence");
        }
    }

    /// <summary>
    /// Determine whether the newly added reference will return to the source plan through the reference relationship between any open plans.
    /// </summary>
    /// <param name="source">Initiate a quoted plan. </param>
    /// <param name="target">Referenced plans. </param>
    internal bool WouldCreatePlanReferenceCycle(PuloniaTaskPlanDocumentViewModel source,
        PuloniaTaskPlanDocumentViewModel target)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        return ReachesSource(target);

        bool ReachesSource(PuloniaTaskPlanDocumentViewModel current)
        {
            if (!visited.Add(current.Id))
                return false;
            foreach (var referencedId in EnumeratePlanReferenceIds(current.Plan.RootTask))
            {
                if (referencedId == source.Id)
                    return true;
                var referencedDocument = AllDocuments.FirstOrDefault(document => document.Id == referencedId);
                if (referencedDocument is not null && ReachesSource(referencedDocument))
                    return true;
            }
            return false;
        }
    }

    /// <summary>
    /// Depth-first enumeration of plan reference IDs in the task tree.
    /// </summary>
    private static IEnumerable<string> EnumeratePlanReferenceIds(PuloniaTask task)
    {
        if (task.Source is { Kind: "plan", PlanId: { } planId })
            yield return planId;
        foreach (var child in task.Children)
        foreach (var referencedPlanId in EnumeratePlanReferenceIds(child))
            yield return referencedPlanId;
    }

    /// <summary>Write the complete task confirmed by the creation window at a clear node location; one-stop always inserts the root list. </summary>
    /// <param name="document">One-stop configuration. </param>
    /// <param name="selected">The currently selected list line, the new task is inserted after it; if it is empty, it is appended to the end. </param>
    /// <param name="task">Task to be inserted. </param>
    internal void InsertOneDragonTask(PuloniaTaskPlanDocumentViewModel document, PuloniaTaskNodeViewModel? selected, PuloniaTask task)
    {
        if (!OneDragonDocuments.Contains(document) || document.IsDeleted) return;
        var root = document.RootNode;
        var index = selected is not null && ReferenceEquals(selected.Parent, root)
            ? root.Children.IndexOf(selected) + 1 : root.Children.Count;
        document.InsertNode(task, root, index);
        ReportStatus($"'{task.Name}' added.");
    }

    /// <summary>Save the draft and check the cycle before referencing the normal plan; the target plan retains the original menu ownership. </summary>
    /// <param name="document">One-stop configuration. </param>
    /// <param name="selected">The currently selected list row. </param>
    /// <param name="target">Referenced common plan. </param>
    /// <exception cref="InvalidOperationException">The target cannot be referenced or will form a loop. </exception>
    internal async Task AddOneDragonReferenceAsync(PuloniaTaskPlanDocumentViewModel document,
        PuloniaTaskNodeViewModel? selected, PuloniaTaskPlanDocumentViewModel target)
    {
        if (!Documents.Contains(target) || WouldCreatePlanReferenceCycle(document, target))
            throw new InvalidOperationException("This plan cannot be referenced, or the reference relationship will form a cycle.");
        if (!await SaveDocumentAsync(target)) return;
        InsertOneDragonTask(document, selected, new PuloniaTask
        {
            Name = target.Name, TaskType = "group",
            Source = new PuloniaTaskSource { Kind = "plan", PlanId = target.Id }
        });
    }

    /// <summary>After the import is confirmed, the parts are saved atomically and added to the current session; if some parts fail, the completed plan is retained and fed back by the caller. </summary>
    /// <param name="result">Import the plan after preview confirmation. </param>
    internal async Task ImportPreparedAsync(PuloniaTaskImportResult result)
    {
        foreach (var plan in result.Plans)
        {
            var baseName = plan.Name; var suffix = 2;
            while (OneDragonDocuments.Any(d => d.Name == plan.Name)) plan.Name = baseName + $"(Import{suffix++}）";
            // Attribution is derived from the import entry and is not inferred by name, task type, or reference target.
            plan.Purpose = PuloniaTaskPlanPurpose.OneDragon;
            var saved = await _store.SavePlanAsync(plan);
            AddDocument(new PuloniaTaskPlanDocumentViewModel(saved, _profiles, Clipboard, isNew: false));
        }
        await PersistPlanOrderAsync();
        await RefreshResourceVersionsAsync();
    }

    /// <summary>
    /// Whether the current plan can be submitted for running.
    /// </summary>
    /// <param name="document">Plan document. </param>
    internal bool CanRunDocument(PuloniaTaskPlanDocumentViewModel? document) => !IsBusy && document is not null;

    /// <summary>
    /// After saving, press "Run on" to submit a run for each instance: Submit locally on this instance (runs submitted on the sub-instance interface are also executed on this instance);
    /// The child instance uses the saved revision number and delivers it to the instance in one step. It reads the shared plan, fixes the snapshot, and executes it in its own queue.
    /// The plan is only saved once, and the resources are only checked once. Multiple sub-instances share the same revision number; failure to submit an instance does not affect other instances, and the results are summarized and displayed by instance.
    /// The snapshot is fixed when submitting, and subsequent editing will not affect this run; the page execution entry is not limited by default.
    /// </summary>
    /// <param name="document">The plan to run. </param>
    /// <param name="targets">Execution instance: null indicates this instance, and the rest are online sub-instances. </param>
    /// <param name="allowDisplaceOnlineInstance">The user has confirmed that this instance can push other online instances offline when switching accounts (Overall Design 4.6); only for local submission. </param>
    /// <returns>Commit results for each instance; empty when saving or resource check fails. </returns>
    internal async Task<IReadOnlyList<PuloniaRunSubmitResult>> RunPlanOnTargetsAsync(PuloniaTaskPlanDocumentViewModel document,
        IReadOnlyList<InstanceEndpoint?> targets, bool allowDisplaceOnlineInstance = false)
    {
        if (!CanRunDocument(document) || targets.Count == 0)
            return [];
        // 1. Unsaved modifications are written to the disk first; distribution must be checked according to the revision number on the disk. Even if there are no modifications, go through the save door and wait for the ongoing automatic save to be completed.
        if ((targets.Any(target => target is not null) || document.IsDirty) && !await SaveDocumentAsync(document))
            return [];

        // 2. The resource check is only done once: if there are active resource updates that are not confirmed, they will not be submitted to any instance.
        try
        {
            await EnsureNoPendingResourceUpdatesAsync(document);
        }
        catch (Exception ex)
        {
            var message = "Submit run failed:" + ex.Message;
            ReportStatus(message);
            await ThemedMessageBox.ErrorAsync(message, "Unable to run task schedule");
            return [];
        }

        // 3. Submit instance by instance; sub-instances share the saved revision number and reject when the sub-instance discovers that the plan has changed.
        var revision = document.Revision;
        var results = new List<PuloniaRunSubmitResult>();
        foreach (var target in targets)
        {
            var instanceName = target is null
                ? PuloniaInstanceKey.Describe(AccountService.CurrentInstanceKey)
                : PuloniaRunDispatcher.Describe(target);
            try
            {
                var runId = target is null
                    // This instance: submit locally and enter the queue of this instance
                    ? await TaskService.EnqueueAsync(new PuloniaTaskRequest
                    {
                        PlanId = document.Id,
                        Source = "ui",
                        AllowDisplaceOnlineInstance = allowDisplaceOnlineInstance
                    })
                    : await (RunDispatcher ?? throw new InvalidOperationException("The current instance does not support distributing plans to sub-instances."))
                        .SubmitAsync(target, document.Id, revision);
                results.Add(new PuloniaRunSubmitResult(instanceName, target is null, runId, null));
            }
            catch (Exception ex)
            {
                results.Add(new PuloniaRunSubmitResult(instanceName, target is null, null, ex.Message));
            }
        }

        // 4. Summary: Only the status description will be updated for all successes; if there are failures, the results will be listed by instance.
        await ReportSubmitResultsAsync(document, results);
        return results;
    }

    /// <summary>
    /// Refresh the resource version of this plan before submission, and reject unconfirmed plans that still have active resources updated.
    /// </summary>
    /// <param name="document">The plan to run. </param>
    /// <exception cref="InvalidOperationException">There are resource updates enabled. </exception>
    private async Task EnsureNoPendingResourceUpdatesAsync(PuloniaTaskPlanDocumentViewModel document)
    {
        await RefreshResourceVersionsCoreAsync(null, CancellationToken.None, document);
        // Disabling a resource still displays the update label, but does not prevent other enabled tasks from executing.
        var pendingUpdates = GetReferencedDocuments(document, GetResourceDocuments(document), enabledOnly: true)
            .SelectMany(target => target.EnumerateNodes())
            .Count(node => node.IsEffectivelyEnabled && node.CanUpdateResourceVersion && node.HasResourceUpdate
                && node.Model.Resource is null && node.Model.Source?.Resource is null);
        if (pendingUpdates > 0)
            throw new InvalidOperationException($"'{document.Name}' has {pendingUpdates} active resource updates. Please click the Update Task Resource button of the plan card first.");
    }

    /// <summary>
    /// Report the submission results of each instance: only the status description is updated when all are successful; when there is only one instance and it fails, the original error message is used;
    /// Lists the results for each instance when there are failures in multiple instances.
    /// </summary>
    /// <param name="document">Running plan. </param>
    /// <param name="results">Commit results for each instance. </param>
    private async Task ReportSubmitResultsAsync(PuloniaTaskPlanDocumentViewModel document,
        IReadOnlyList<PuloniaRunSubmitResult> results)
    {
        var failed = results.Where(result => !result.IsSuccess).ToArray();
        if (failed.Length == 0)
        {
            ReportStatus(results is [{ IsLocal: true }]
                ? $"'{document.Name}' has been submitted and will be executed in the order of submission; subsequent modifications will not affect this run."
                : $"Submitted '{document.Name}' to {string.Join(", ", results.Select(result => "'" + result.InstanceName + "'"))}. It will run in submission order; later changes do not affect this run.");
            return;
        }
        if (results.Count == 1)
        {
            var message = "Submit run failed:" + failed[0].Error;
            ReportStatus(message);
            await ThemedMessageBox.ErrorAsync(message, "Unable to run task schedule");
            return;
        }
        var allFailed = failed.Length == results.Count;
        var summary = allFailed
            ? $"'{document.Name}' failed to commit to any instance:"
            : $"'{document.Name}' was only submitted to some instances:";
        var lines = results.Select(result => result.IsSuccess
            ? $"{result.InstanceName}：Submitted"
            : $"{result.InstanceName}: Not submitted, {result.Error}").ToArray();
        ReportStatus(summary + string.Join("；", lines));
        await ThemedMessageBox.WarningAsync(summary + "\n" + string.Join("\n", lines),
            allFailed ? "Unable to run task schedule" : "Some instances failed to submit");
    }



    /// <summary>
    /// Refresh resource-related commands after the busy status changes.
    /// </summary>
    partial void OnIsBusyChanged(bool value) => NotifyResourceCommands();

    /// <summary>
    /// A command that refreshes the dependent loading status after loading is complete.
    /// </summary>
    partial void OnIsInitializedChanged(bool value) => NotifyResourceCommands();
}
