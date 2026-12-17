using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using BetterGenshinImpact.Core.Script.Repositories;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.View.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>Plan resource update check, tree label and card batch confirmation; disk changes will not automatically overwrite the fixed version. </summary>
public partial class PuloniaPlanEditingSession
{
    /// <summary>Repository synchronization service reused on the task schedule page; the subscription and installation process of the old configuration group does not go through this service. </summary>
    private readonly PuloniaRepositoryManagementService _repositoryManagementService;
    /// <summary>Uniform resource version reading service, JS only checks the root directory manifest.json and main.js during creation, preparation and continuation. </summary>
    private readonly PuloniaTaskResourceVersionService _resourceVersionService;
    /// <summary>Serialize asynchronous checking and batch confirmation to prevent expired results from overwriting the version just confirmed by the user. </summary>
    private readonly SemaphoreSlim _resourceCheckGate = new(1, 1);
    /// <summary>Pages that are currently visible and require regular resource checks; stop checking after all are left. </summary>
    private readonly HashSet<object> _resourceMonitorOwners = [];
    /// <summary>Check loop cancellation source when the page is visible; terminated when all pages are left or the software is closed. </summary>
    private CancellationTokenSource? _resourceMonitorCancellation;
    /// <summary>Whether the resource check is in progress, preventing the user from confirming the results of the unfinished check. </summary>
    [ObservableProperty] private bool _isCheckingResources;

    /// <summary>Read current resources before page load, manual refresh, and run submission; errors are displayed as tree labels. </summary>
    [RelayCommand]
    public async Task RefreshResourceVersionsAsync(CancellationToken ct = default)
        => await RefreshResourceVersionsCoreAsync(null, ct);

    /// <summary>
    /// Repository events only check nodes referencing that source, a full refresh still overwrites old paths with other sources.
    /// One round of checking is handed over to the service for batch reading: each warehouse only opens the current snapshot once, and the statement information of the confirmed version is first checked in the cache.
    /// </summary>
    /// <param name="repositoryId">Only checks nodes that reference this repository; empty means all. </param>
    /// <param name="ct">Cancel token. </param>
    /// <param name="extra">Documents that have not yet joined the session but need to be checked together this time (such as directly submitting a plan for running). </param>
    private async Task RefreshResourceVersionsCoreAsync(string? repositoryId, CancellationToken ct,
        PuloniaTaskPlanDocumentViewModel? extra = null)
    {
        await _resourceCheckGate.WaitAsync(ct);
        IsCheckingResources = true;
        try
        {
            var documents = GetResourceDocuments(extra);
            var nodes = documents.SelectMany(document => document.EnumerateNodes()).Where(item => item.CanUpdateResourceVersion
                && (repositoryId is null || (item.Model.Resource ?? item.Model.Source?.Resource)?.RepositoryId == repositoryId)).ToArray();
            // The service reads the node copy, and interface editing during background IO will not change the tasks read in this round.
            var keys = nodes.Select(node => ResourceCheckKey(node.Model)).ToArray();
            var snapshots = nodes.Select(node => PuloniaTaskJson.Read<PuloniaTask>(PuloniaTaskJson.Write(node.Model))).ToArray();
            var results = await _resourceVersionService.ReadCurrentStatesAsync(snapshots, TaskService.Definitions, ct);
            for (var index = 0; index < nodes.Length; index++)
            {
                var node = nodes[index];
                var snapshot = snapshots[index];
                // When the path, directory source or fixed version changes during IO, the old check results cannot be posted to the new node; wait for the next round of checks.
                if (keys[index] != ResourceCheckKey(node.Model)) continue;
                if (results[index].State is { } state)
                {
                    node.ResourceCheckError = null;
                    node.CurrentResourceVersion = state.CurrentContentVersion;
                    node.CurrentRepositoryRevision = state.CurrentRepositoryRevision;
                    node.ApprovedDeclaredVersion = state.ApprovedDeclaredVersion;
                    node.CurrentDeclaredVersion = state.CurrentDeclaredVersion;
                    continue;
                }
                var ex = results[index].Error!;
                node.CurrentResourceVersion = null;
                node.CurrentRepositoryRevision = null;
                node.ApprovedDeclaredVersion = null;
                node.CurrentDeclaredVersion = null;
                node.ResourceCheckError = snapshot.Resource is not null || snapshot.Source?.Resource is not null
                    ? (ex is FileNotFoundException or DirectoryNotFoundException ? "Removed from source:" : "Check failed:")
                        + ex.Message + ";Confirmed cache can still be used." : ex.Message;
            }
            UpdateResourceSummaries(documents);
        }
        finally
        {
            IsCheckingResources = false;
            _resourceCheckGate.Release();
            ConfirmResourceUpdatesCommand.NotifyCanExecuteChanged();
        }
    }

    /// <summary>
    /// Re-read the local warehouse and update the task version after user confirmation. Resource changes will not silently affect the operation.
    /// </summary>
    /// <param name="node">The node whose resource is to be updated. </param>
    [RelayCommand]
    private async Task UpdateResourceVersionAsync(PuloniaTaskNodeViewModel? node)
    {
        if (node is null || !node.CanUpdateResourceVersion)
            return;
        try
        {
            var model = node.Model;
            var key = ResourceCheckKey(model);
            var snapshot = PuloniaTaskJson.Read<PuloniaTask>(PuloniaTaskJson.Write(model));
            string newVersion;
            ScriptResourceReference? updatedReference;
            // The resource version service's cache is not thread-safe and shares the same gate serial call as the page check; the background check is suspended during the dialog box.
            await _resourceCheckGate.WaitAsync();
            try
            {
                var reviewed = await _resourceVersionService.ReadCurrentStateAsync(snapshot, TaskService.Definitions);
                newVersion = reviewed.CurrentContentVersion
                             ?? throw new InvalidOperationException("The current node has no identifiable resources.");
                var oldVersion = model.Source?.Kind == "directory" ? model.Source.Version : model.ResourceVersion;

                if (oldVersion == newVersion)
                {
                    ReportStatus($"The resource version of '{node.Name}' has not changed.");
                    return;
                }
                var result = await ThemedMessageBox.ShowAsync(
                    $"The resource '{node.Name}' has changed. \n\n{FormatVersionChange(reviewed)}\n\nAfter confirmation, it will only affect subsequent operations, and existing execution records will remain unchanged.",
                    "Update task resources", MessageBoxButton.YesNo,
                    ThemedMessageBox.MessageBoxIcon.Question, MessageBoxResult.No);
                if (result != MessageBoxResult.Yes)
                    return;

                if (newVersion != await _resourceVersionService.ReadCurrentVersionAsync(snapshot, TaskService.Definitions)
                    || key != ResourceCheckKey(model) || !node.Document.EnumerateNodes().Contains(node))
                    throw new InvalidOperationException("The resources changed again during the confirmation period, please check again and confirm.");

                updatedReference = await _resourceVersionService.PrepareUpdateAsync(snapshot, reviewed);
            }
            finally
            {
                _resourceCheckGate.Release();
            }
            if (key != ResourceCheckKey(model))
                throw new InvalidOperationException("The task configuration changes during extraction, please reconfirm.");
            node.Document.ApplyMutation(() =>
            {
                if (model.Source?.Kind == "directory")
                {
                    model.Source.Version = newVersion;
                    if (updatedReference is not null) model.Source.Resource = updatedReference;
                }
                else
                {
                    model.ResourceVersion = newVersion;
                    if (updatedReference is not null) model.Resource = updatedReference;
                }
            }, node);
            node.NotifyResourceVersionChanged();
            if (!await SaveDocumentAsync(node.Document)) return;
            await RefreshResourceVersionsAsync();
            ReportStatus($"The task usage version for '{node.Name}' has been updated.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException
            or LibGit2Sharp.LibGit2SharpException or System.Text.Json.JsonException or Newtonsoft.Json.JsonException)
        {
            var message = "Failed to update task resources:" + ex.Message;
            ReportStatus(message);
            await ThemedMessageBox.ErrorAsync(message, "Unable to update task resources");
        }
    }

    /// <summary>Priority is given to displaying resource declaration version changes; if a readable version is missing, it only indicates that the content has changed. </summary>
    private static string FormatVersionChange(PuloniaTaskResourceVersionState state)
    {
        if (!string.IsNullOrWhiteSpace(state.ApprovedDeclaredVersion)
            && !string.IsNullOrWhiteSpace(state.CurrentDeclaredVersion)
            && state.ApprovedDeclaredVersion != state.CurrentDeclaredVersion)
            return $"Version: {state.ApprovedDeclaredVersion} → {state.CurrentDeclaredVersion}";
        return "The content has changed, but the resource has no visible version number changes.";
    }

    /// <summary>The card target must have checked updates and no resource read errors, independent of the currently selected plan. </summary>
    private bool CanConfirmResourceUpdates(PuloniaTaskPlanDocumentViewModel? document)
        => !IsBusy && !IsCheckingResources && document?.HasResourceUpdates == true;

    /// <summary>All planned batch updates require at least one resource to be updated that has completed the check. </summary>
    private bool CanUpdateAllResourceVersions()
        => !IsBusy && !IsCheckingResources && GetResourceDocuments().Any(document => document.ResourceUpdateCount > 0);

    /// <summary>One-click synchronization and update are always available after the plan is loaded, and can also handle compatible local resources that have not yet established warehouse references. </summary>
    private bool CanSyncAndUpdateResources()
        => !IsBusy && !IsCheckingResources && IsInitialized && GetResourceDocuments().Length > 0;

    /// <summary>After the user confirms, all resource updates in the plan and its referenced plans are accepted at once and saved locally immediately. </summary>
    [RelayCommand(CanExecute = nameof(CanConfirmResourceUpdates))]
    private async Task ConfirmResourceUpdatesAsync(PuloniaTaskPlanDocumentViewModel? document)
    {
        if (document is null) return;
        try
        {
            var targets = GetReferencedDocuments(document, GetResourceDocuments()).ToArray();
            await UpdateResourceBatchAsync(targets, $"“{document.Name}”", true);
        }
        catch (Exception ex)
        {
            var message = "Failed to update task resources:" + ex.Message;
            ReportStatus(message);
            await ThemedMessageBox.ErrorAsync(message, "Unable to update this planning resource");
        }
    }

    /// <summary>Update all available resources in normal plans and one-stop; failed items retain the old version and continue processing other items. </summary>
    [RelayCommand(CanExecute = nameof(CanUpdateAllResourceVersions))]
    private async Task UpdateAllResourceVersionsAsync()
    {
        try
        {
            await UpdateResourceBatchAsync(GetResourceDocuments(), "All Pulonia mission plans", true);
        }
        catch (Exception ex)
        {
            var message = "Failed to update all task schedules:" + ex.Message;
            ReportStatus(message);
            await ThemedMessageBox.ErrorAsync(message, "Unable to update all task schedules");
        }
    }

    /// <summary>Synchronize the sources actually referenced by all plans, and then use local content to update ordinary plans and one-stop configurations. </summary>
    [RelayCommand(CanExecute = nameof(CanSyncAndUpdateResources))]
    private async Task SyncAndUpdateResourcesAsync()
    {
        var documents = GetResourceDocuments();
        var repositoryIds = documents.SelectMany(document => document.EnumerateNodes())
            .Select(node => node.Model.Resource ?? node.Model.Source?.Resource)
            .Where(reference => reference is not null)
            .Select(reference => reference!.RepositoryId)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var result = await ThemedMessageBox.ShowAsync(
            $"The repositories actually referenced by {repositoryIds.Length} tasks will be synchronized or refreshed, and then the available resources in all Pulonia task plans will be updated. \n"
            + "When synchronization fails but the local copy is still available, the local content will continue to be used; the failed resource remains the original version.",
            "Sync and update with one click", MessageBoxButton.YesNo, ThemedMessageBox.MessageBoxIcon.Warning, MessageBoxResult.No);
        if (result != MessageBoxResult.Yes) return;

        IsBusy = true;
        var syncSucceeded = 0;
        var syncFailures = new List<string>();
        try
        {
            for (var index = 0; index < repositoryIds.Length; index++)
            {
                var id = repositoryIds[index];
                try
                {
                    var repository = await ResourceCatalog.Repositories.GetRepositoryAsync(id);
                    ReportStatus(repository.IsRemote
                        ? $"Synchronizing warehouse ({index + 1}/{repositoryIds.Length}）：{repository.Name}"
                        : $"Refreshing local repository ({index + 1}/{repositoryIds.Length}）：{repository.Name}");
                    if (repository.IsRemote)
                        await _repositoryManagementService.UpdateAsync(id, null);
                    else
                        await _repositoryManagementService.RefreshLocalAsync(id);
                    syncSucceeded++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                               or ArgumentException or LibGit2Sharp.LibGit2SharpException)
                {
                    // If synchronization fails, the existing copy will not be deleted or replaced; subsequent checks will determine whether the local content is still readable.
                    var fallback = string.Empty;
                    try
                    {
                        using var local = await ResourceCatalog.Repositories.OpenCurrentAsync(id);
                        fallback = ";The local copy is still available, checking has continued, but it may not be the latest version on the remote end";
                    }
                    catch (Exception localError) when (localError is IOException or UnauthorizedAccessException
                                                           or InvalidOperationException or ArgumentException
                                                           or LibGit2Sharp.LibGit2SharpException)
                    {
                        fallback = ";There is no local copy available, the corresponding resource will be skipped";
                    }
                    syncFailures.Add(id + "：" + ex.Message + fallback);
                }
            }

            ReportStatus("Checking local repository and task version...");
            var updateResult = await UpdateResourceBatchAsync(documents, "All Pulonia mission plans", false,
                CancellationToken.None, false);
            var syncResult = new PuloniaBatchOperationResult(syncSucceeded, syncFailures);
            var summary = $"仓库同步/刷新成功 {syncResult.Succeeded}one, failure{syncResult.Failed}indivual;"
                          + $"Task resource updates were successful for {updateResult.Succeeded} items and failed for {updateResult.Failed} items.";
            ReportStatus(summary);
            var failureReasons = syncResult.FailureReasons.Select(item => "storehouse:" + item)
                .Concat(updateResult.FailureReasons.Select(item => "resource:" + item)).ToArray();
            if (failureReasons.Length > 0)
                await ThemedMessageBox.WarningAsync(summary + "\n\n"
                    + string.Join("\n", failureReasons.Take(10).Select(item => "• " + item))
                    + (failureReasons.Length > 10 ? "\n…" : ""), "One-click synchronization and update completed");
        }
        catch (Exception ex)
        {
            var message = "One-click synchronization and update failed:" + ex.Message;
            ReportStatus(message);
            await ThemedMessageBox.ErrorAsync(message, "Unable to complete one-click synchronization and update");
        }
        finally
        {
            IsBusy = false;
            NotifyResourceCommands();
        }
    }

    /// <summary>Prepare available resources item by item and consolidate them into one revocable save as planned; failure of a single item will not block subsequent resources. </summary>
    private async Task<PuloniaBatchOperationResult> UpdateResourceBatchAsync(
        IEnumerable<PuloniaTaskPlanDocumentViewModel> sourceDocuments, string scopeName, bool requestConfirmation,
        CancellationToken ct = default, bool displayFailureDialog = true)
    {
        await RefreshResourceVersionsAsync(ct);
        var targets = sourceDocuments.Distinct().Where(document => !document.IsDeleted).ToArray();
        var updates = targets.SelectMany(document => document.EnumerateNodes()
            .Where(node => node.CanUpdateResourceVersion && node.HasResourceUpdate)
            .Select(node => (Document: document, Node: node))).ToArray();
        var initialErrors = targets.SelectMany(document => document.EnumerateNodes()
            .Where(node => node.CanUpdateResourceVersion && node.ResourceCheckError is not null)
            .Select(node => $"{document.Name} / {node.Name}：{node.ResourceCheckError}")).ToList();
        if (updates.Length == 0)
        {
            ReportStatus(initialErrors.Count == 0
                ? $"The task resource of {scopeName} is already the current version of the local warehouse."
                : $"{scopeName}No updateable resources, {initialErrors.Count} checks failed.");
            return new PuloniaBatchOperationResult(0, initialErrors);
        }
        if (requestConfirmation)
        {
            var result = await ThemedMessageBox.ShowAsync(
                $"Update {updates.Length} task resources in {scopeName}? \n"
                + string.Join("\n", updates.Take(12).Select(item => "• " + item.Document.Name + " / " + item.Node.Name))
                + (updates.Length > 12 ? "\n…" : "")
                + (initialErrors.Count > 0 ? $"\nAnother {initialErrors.Count} check failed and the original version will be kept." : "")
                + "\nThe successful item will save the new task version; parameters, switches and existing execution records remain unchanged.",
                "Update task resources", MessageBoxButton.YesNo, ThemedMessageBox.MessageBoxIcon.Warning, MessageBoxResult.No);
            if (result != MessageBoxResult.Yes) return new PuloniaBatchOperationResult(0, initialErrors);
            // The native repository or edit tree may change during the dialog, so recheck each candidate before updating.
            await RefreshResourceVersionsAsync(ct);
            updates = targets.SelectMany(document => document.EnumerateNodes()
                .Where(node => node.CanUpdateResourceVersion && node.HasResourceUpdate)
                .Select(node => (Document: document, Node: node))).ToArray();
        }

        var ownsBusy = !IsBusy;
        await _resourceCheckGate.WaitAsync(ct);
        if (ownsBusy) IsBusy = true;
        var failures = new List<string>(initialErrors);
        var prepared = new List<(PuloniaTaskPlanDocumentViewModel Document, PuloniaTaskNodeViewModel Node,
            string Version, ScriptResourceReference? Reference)>();
        try
        {
            var processed = 0;
            foreach (var update in updates)
            {
                ct.ThrowIfCancellationRequested();
                ReportStatus($"Updating task resources ({++processed}/{updates.Length}）：{update.Node.Name}");
                var node = update.Node;
                var version = node.CurrentResourceVersion;
                if (version is null || node.ResourceCheckError is not null)
                {
                    failures.Add($"{update.Document.Name} / {node.Name}: Resource check result is unavailable");
                    continue;
                }
                var snapshot = PuloniaTaskJson.Read<PuloniaTask>(PuloniaTaskJson.Write(node.Model));
                var state = new PuloniaTaskResourceVersionState(version, node.CurrentRepositoryRevision,
                    node.ApprovedDeclaredVersion, node.CurrentDeclaredVersion);
                try
                {
                    // Revisions are checked against fingerprints on fixed sources during preparation; nodes edited or deleted in the meantime are rejected by the entire batch of writes below.
                    var reference = await _resourceVersionService.PrepareUpdateAsync(snapshot, state, ct);
                    prepared.Add((update.Document, node, version, reference));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                               or ArgumentException or LibGit2Sharp.LibGit2SharpException
                                               or System.Text.Json.JsonException or Newtonsoft.Json.JsonException)
                {
                    failures.Add($"{update.Document.Name} / {node.Name}：{ex.Message}");
                }
            }

            var updated = 0;
            foreach (var group in prepared.GroupBy(item => item.Document))
            {
                try
                {
                    // Modification of the path or source will clear the node check results, and deletion will make the node no longer in the tree; in both cases, the entire plan remains the original version.
                    group.Key.ApplyConfirmedResourceVersions(group.ToDictionary(item => item.Node.Id, item => item.Version),
                        group.ToDictionary(item => item.Node.Id, item => item.Reference));
                }
                catch (InvalidOperationException ex)
                {
                    foreach (var item in group)
                        failures.Add($"{group.Key.Name} / {item.Node.Name}：{ex.Message}");
                    continue;
                }
                // There is no automatic rollback if the save fails: the new version remains in the draft and a LastSaveError is displayed. The user can undo this update or try saving again later.
                if (await SaveDocumentAsync(group.Key)) updated += group.Count();
                else
                    foreach (var item in group)
                        failures.Add($"{group.Key.Name} / {item.Node.Name}: Plan save failed, updates remain in unsaved modifications and can be undone");
            }
            UpdateResourceSummaries(GetResourceDocuments());
            var summary = failures.Count == 0
                ? $"{updated} task resources in {scopeName} have been updated."
                : $"{updated} task resources have been updated, {failures.Count} have failed and remain at the original version.";
            ReportStatus(summary);
            if (failures.Count > 0 && displayFailureDialog)
                await ThemedMessageBox.WarningAsync(summary + "\n\n"
                    + string.Join("\n", failures.Take(10).Select(item => "• " + item))
                    + (failures.Count > 10 ? "\n…" : ""), "Some task resources have not been updated");
            return new PuloniaBatchOperationResult(updated, failures);
        }
        finally
        {
            if (ownsBusy) IsBusy = false;
            _resourceCheckGate.Release();
            NotifyResourceCommands();
        }
    }

    /// <summary>All documents in the session can be accompanied by a document that has not yet been added to the session, making it easy to directly call and share the same path with card operations. </summary>
    /// <param name="extra">Additional documentation included in the inspection. </param>
    private PuloniaTaskPlanDocumentViewModel[] GetResourceDocuments(PuloniaTaskPlanDocumentViewModel? extra = null)
        => AllDocuments.Concat(extra is not null ? [extra] : Array.Empty<PuloniaTaskPlanDocumentViewModel>()).Distinct().ToArray();

    /// <summary>Recursively collect reference plans and remove duplicates by plan ID; no matter repeated references or circular drafts, they cannot be scanned infinitely. </summary>
    private static IEnumerable<PuloniaTaskPlanDocumentViewModel> GetReferencedDocuments(
        PuloniaTaskPlanDocumentViewModel root, IReadOnlyList<PuloniaTaskPlanDocumentViewModel> documents, bool enabledOnly = false)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<PuloniaTaskPlanDocumentViewModel>();
        pending.Push(root);
        while (pending.TryPop(out var document))
        {
            if (!visited.Add(document.Id)) continue;
            yield return document;
            foreach (var node in document.EnumerateNodes())
                if ((!enabledOnly || node.IsEffectivelyEnabled) && node.Model.Source is { Kind: "plan", PlanId: { } id }
                    && documents.FirstOrDefault(item => item.Id == id) is { } target)
                    pending.Push(target);
        }
    }

    /// <summary>Update reference node labels and card statistics. You cannot miss reference resources by using statistics that only look at the current plan. </summary>
    private void UpdateResourceSummaries(IReadOnlyList<PuloniaTaskPlanDocumentViewModel> documents)
    {
        foreach (var document in documents)
        {
            var related = GetReferencedDocuments(document, documents).ToArray();
            var resources = related.SelectMany(item => item.EnumerateNodes()).Where(node => node.CanUpdateResourceVersion).ToArray();
            document.ResourceUpdateCount = resources.Count(node => node.HasResourceUpdate);
            document.ResourceErrorCount = resources.Count(node => node.ResourceCheckError is not null)
                + related.Sum(item => item.EnumerateNodes().Count(node => node.Model.Source is { Kind: "plan", PlanId: { } id }
                    && documents.All(target => target.Id != id)));
        }
        foreach (var document in documents)
        foreach (var node in document.EnumerateNodes().Where(item => item.Model.Source?.Kind == "plan"))
        {
            var target = documents.FirstOrDefault(item => item.Id == node.Model.Source!.PlanId);
            node.ReferencedResourceUpdateCount = target?.ResourceUpdateCount ?? 0;
            node.ResourceCheckError = target is null ? "The referenced plan does not exist and the resource cannot be checked."
                : target.ResourceErrorCount > 0 ? "There is an unreadable resource in the reference plan. Please open the plan to check." : null;
        }
        NotifyResourceCommands();
    }

    /// <summary>Only capture fields that affect resource positioning and comparison. Parameter or name modification will not misjudge irrelevant IO results as new versions. </summary>
    private static string ResourceCheckKey(PuloniaTask task)
        => PuloniaTaskJson.Write(new { task.TaskType, task.Path, task.Resource, task.Source, task.ResourceVersion });

    /// <summary>
    /// Register as a user of resource checking when the page is visible; keep checking regularly for external edits or local repository changes when at least one page is visible.
    /// </summary>
    /// <param name="owner">Registered page view model. </param>
    /// <returns>Cancellation token for this round of checks; checks are not started when there is no UI scheduler (e.g. test). </returns>
    internal CancellationToken StartResourceMonitor(object owner)
    {
        _resourceMonitorOwners.Add(owner);
        if (_resourceMonitorCancellation is null && Application.Current?.Dispatcher is { } dispatcher)
        {
            _resourceMonitorCancellation = new CancellationTokenSource();
            ResourceCatalog.Repositories.RepositoryChanged += OnRepositoryChanged;
            _ = MonitorResourceVersionsAsync(dispatcher, _resourceMonitorCancellation.Token);
        }
        return _resourceMonitorCancellation?.Token ?? CancellationToken.None;
    }

    /// <summary>
    /// Log out when the page leaves; stop checking after the last page leaves, and do not change the saved plan or history.
    /// </summary>
    /// <param name="owner">The page view model registered before. </param>
    internal void StopResourceMonitor(object owner)
    {
        if (!_resourceMonitorOwners.Remove(owner) || _resourceMonitorOwners.Count > 0
            || _resourceMonitorCancellation is not { } cancellation)
            return;
        cancellation.Cancel();
        ResourceCatalog.Repositories.RepositoryChanged -= OnRepositoryChanged;
        cancellation.Dispose();
        _resourceMonitorCancellation = null;
    }

    /// <summary>Observe the cancellation and errors of the loop, and do not access Application.Current or requeue UI work after exiting. </summary>
    private async Task MonitorResourceVersionsAsync(Dispatcher dispatcher, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        try
        {
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) return;
                await dispatcher.InvokeAsync(() => RefreshResourceVersionsAsync(ct), DispatcherPriority.Background, ct)
                    .Task.Unwrap().ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) { }
        catch (Exception ex)
        {
            // Monitoring failures must not become unhandled exceptions during shutdown; explicit checks can still be re-checked on the next navigation.
            System.Diagnostics.Debug.WriteLine(ex);
        }
    }

    /// <summary>Repository updates only trigger related checks and do not access the edit tree or rewrite fixed versions in the update thread. </summary>
    private void OnRepositoryChanged(object? sender, ScriptRepositoryChangedEventArgs args)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted || _resourceMonitorCancellation is null) return;
        _ = dispatcher.InvokeAsync(async () =>
        {
            try
            {
                if (_resourceMonitorCancellation is not { } monitor) return;
                if (GetResourceDocuments().SelectMany(document => document.EnumerateNodes()).Any(node =>
                    (node.Model.Resource ?? node.Model.Source?.Resource)?.RepositoryId == args.RepositoryId))
                    await RefreshResourceVersionsCoreAsync(args.RepositoryId, monitor.Token);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
        });
    }

    /// <summary>Synchronize the card confirmation command when checking status changes, and do not automatically modify the plan content. </summary>
    partial void OnIsCheckingResourcesChanged(bool value) => NotifyResourceCommands();

    /// <summary>Notify resource-related commands to recalculate the executable status. </summary>
    private void NotifyResourceCommands()
    {
        ConfirmResourceUpdatesCommand.NotifyCanExecuteChanged();
        UpdateAllResourceVersionsCommand.NotifyCanExecuteChanged();
        SyncAndUpdateResourcesCommand.NotifyCanExecuteChanged();
    }
}
