using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Remote;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.View.Windows;
using BetterGenshinImpact.ViewModel.Pages.Pulonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterGenshinImpact.ViewModel.Pages;

/// <summary>
/// A common view model for global execution records and planned history, maintaining record lists, detail selection and safe continuation.
/// The list displays the running of all instances (Coordinated Design 6.5): The running of this instance is updated in real time. The running and shared history of other instances are compared with modification marks every 5 seconds when the view is visible, and are re-read only if there are changes.
/// </summary>
public partial class PuloniaTaskHistoryViewModel : ViewModel, IDisposable
{
    /// <summary>
    /// The interval at which other instance running states are compared to shared history modification markers while the view is visible.
    /// </summary>
    private static readonly TimeSpan ChangeCheckInterval = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Unified service for history, queue, current status and continuation.
    /// </summary>
    private readonly IPuloniaTaskService _taskService;

    /// <summary>
    /// Cross-instance run view: Merges runs in the memory of this instance, unarchived runs and shared history in the running status of other instances.
    /// </summary>
    private readonly PuloniaRunOverview _overview;

    /// <summary>
    /// The running tracker sent by the main instance to the sub-instance is used to stop the running of the distribution; it is empty when it is not registered.
    /// </summary>
    private readonly PuloniaRunDispatcher? _dispatcher;

    /// <summary>
    /// The view of this view model is being displayed; the global page, plan page tab, and one-stop record window may be loaded and unloaded one after another, and the scheduled comparison will be stopped after all are unloaded.
    /// </summary>
    private readonly HashSet<object> _watchers = [];

    /// <summary>
    /// The cancellation source of the scheduled comparison modification mark; empty when there is no visible view.
    /// </summary>
    private CancellationTokenSource? _watchCancellation;

    /// <summary>
    /// The modification mark based on the latest refresh; it is read by background timing comparison and written when the UI thread refreshes.
    /// </summary>
    private string? _lastChangeStamp;

    /// <summary>
    /// The read prompt displayed in the latest refresh (recovery prompt, other instance running status that cannot be read); clear the instructions accordingly after the prompt disappears.
    /// </summary>
    private string? _lastNotice;

    /// <summary>
    /// All currently loaded runs will not be discarded according to plan filtering.
    /// </summary>
    private readonly List<PuloniaTaskRunItemViewModel> _allRuns = [];

    /// <summary>
    /// The task type display name for which the executor is registered.
    /// </summary>
    private readonly IReadOnlyDictionary<string, string> _typeNames;

    /// <summary>
    /// Read the accounts directory to display the running account name.
    /// </summary>
    private readonly PuloniaTaskStore _store;

    /// <summary>
    /// Run list refreshes serially to avoid multiple node events rebuilding the collection at the same time.
    /// </summary>
    private readonly SemaphoreSlim _runRefreshGate = new(1, 1);

    /// <summary>
    /// Merge background event refresh to avoid multiple reports and accumulated UI work in a short period of time; when new events are received during the reading period, the latest status will be fetched again to avoid missing the final archive notification.
    /// </summary>
    private readonly PuloniaCoalescedRefresh _eventRefresh;

    /// <summary>
    /// Local storage directory for users to locate historical files; they will not be automatically uploaded.
    /// </summary>
    public string StorageDirectory { get; }

    /// <summary>
    /// The currently selected in-process running state or local history.
    /// </summary>
    [ObservableProperty]
    private PuloniaTaskRunItemViewModel? _selectedRun;

    /// <summary>
    /// The selected node try in the run details is used to clearly specify the starting point of the continuation.
    /// </summary>
    [ObservableProperty]
    private PuloniaTaskNodeResultViewModel? _selectedRunNodeResult;

    /// <summary>
    /// The current plan ID for fixed filtering on the plan page, and the global page is empty; when it is empty, records of all plans are displayed.
    /// </summary>
    [ObservableProperty]
    private string? _planFilterId;

    /// <summary>
    /// The result of the latest operation, read failure or recovery prompt; if there is no content to be informed, it will be empty and the interface will be hidden.
    /// </summary>
    [ObservableProperty]
    private string _statusMessage = string.Empty;

    /// <summary>
    /// Whether the last refresh failed; clear the failure prompt after the refresh is resumed, but do not overwrite the result description of the user operation.
    /// </summary>
    private bool _lastRefreshFailed;

    /// <summary>
    /// Immutable history of current queues, active runs, and placed orders.
    /// </summary>
    public ObservableCollection<PuloniaTaskRunItemViewModel> Runs { get; } = [];

    /// <summary>
    /// Explanation when the list is empty, no results from plan filtering will be mistakenly displayed as history loss.
    /// </summary>
    public string EmptyText => PlanFilterId is null
        ? "There is no execution record\nAfter executing the task plan or one-stop, the results will be displayed here."
        : "This plan has no execution record \n. After execution is started, the results will be displayed here.";

    /// <summary>
    /// The number of records currently displayed, arranged by time from newest to oldest.
    /// </summary>
    public string CountText => $"Total {Runs.Count}";

    /// <summary>
    /// Record whether the card displays the plan name title; the plan page is fixed to only view the current plan, and the title overlaps with the page plan name. It is only displayed when the global page is displayed across plans.
    /// </summary>
    public bool ShowPlanTitle => PlanFilterId is null;

    /// <summary>
    /// Whether the record card displays execution instances: When there are running records of sub-instances in the current list, each one is displayed, only the running records of the main instance are not displayed.
    /// </summary>
    [ObservableProperty]
    private bool _showInstanceBadges;

    /// <summary>
    /// Whether you have chosen to run.
    /// </summary>
    public bool HasSelectedRun => SelectedRun is not null;

    /// <summary>
    /// Whether the node has been selected to try.
    /// </summary>
    public bool HasSelectedNode => SelectedRunNodeResult is not null;

    /// <summary>
    /// Whether the currently selected run can be explicitly canceled.
    /// </summary>
    public bool CanCancelRun => SelectedRun?.CanCancel == true;

    /// <summary>
    /// Whether the currently selected history can continue with remaining nodes.
    /// </summary>
    public bool CanResumeRun => SelectedRun?.CanResume == true;

    /// <summary>
    /// Whether it is possible to establish an associated operation from the selected historical node address.
    /// </summary>
    public bool CanResumeFromNode => SelectedRun?.IsHistorical == true && SelectedRunNodeResult is not null
        && SelectedRunNodeResult.Result.TaskType != "genshin.account.prepare";

    /// <summary>
    /// Inject the unified running service. The global record page and the task schedule page share the injected singleton; the one-stop record window creates another instance.
    /// Fix your own plan scope, call <see cref="Dispose"/> when closing to unsubscribe, and do not overwrite the filtering status of the singleton.
    /// </summary>
    /// <param name="taskService">Task service for this instance</param>
    /// <param name="store">Shared Pulonia Storage</param>
    /// <param name="runOverview">Run the view across instances; when empty, create it according to the main instance (for testing) </param>
    /// <param name="runDispatcher">The master instance distributes the running tracker; when it is empty, the distributed running cannot be stopped</param>
    public PuloniaTaskHistoryViewModel(IPuloniaTaskService taskService, PuloniaTaskStore store,
        PuloniaRunOverview? runOverview = null, PuloniaRunDispatcher? runDispatcher = null)
    {
        _taskService = taskService;
        _store = store;
        _overview = runOverview ?? new PuloniaRunOverview(taskService, store, PuloniaInstanceKey.Primary);
        _dispatcher = runDispatcher;
        StorageDirectory = store.RootDirectory;
        _typeNames = taskService.Definitions.ToDictionary(item => item.TaskType, item => item.DisplayName);
        // Give a batch of node results and the completed route a merge window without blocking the UI thread.
        _eventRefresh = new PuloniaCoalescedRefresh(() => RefreshAsync(), TimeSpan.FromMilliseconds(100));
        _taskService.RunChanged += OnRunChanged;
        // Issued running status or connection changes (possibly from the pipeline background thread) are also merged and refreshed
        if (_dispatcher is not null)
            _dispatcher.Changed += OnDispatchedRunsChanged;
    }

    /// <summary>
    /// Unsubscribe from running events and stop scheduled comparisons; only used for window-specific instances, shared singletons exist with the program.
    /// </summary>
    public void Dispose()
    {
        _taskService.RunChanged -= OnRunChanged;
        if (_dispatcher is not null)
            _dispatcher.Changed -= OnDispatchedRunsChanged;
        _watchers.Clear();
        StopChangeCheck();
    }

    /// <summary>
    /// The global records page does not rely on existing plan documents, and you can still view the history of a plan even if it has been deleted.
    /// </summary>
    public override async Task OnNavigatedToAsync()
    {
        PlanFilterId = null;
        await RefreshAsync();
    }

    /// <summary>
    /// The Loaded behavior clears the plan scope and is compatible with the navigation method of using the page itself as the DataContext.
    /// </summary>
    [RelayCommand]
    private Task OpenPageAsync() => OnNavigatedToAsync();

    /// <summary>
    /// Register when the execution record view is loaded (the page, tab or window is visible) and start comparing the running status of other instances with the modification mark of the shared history every 5 seconds.
    /// </summary>
    /// <param name="view">Loaded view for pairing with unloading </param>
    [RelayCommand]
    private void StartWatching(object? view)
    {
        if (view is null || !_watchers.Add(view) || _watchCancellation is not null
            || Application.Current?.Dispatcher is not { } dispatcher)
            return;
        _watchCancellation = new CancellationTokenSource();
        _ = WatchChangesAsync(dispatcher, _watchCancellation.Token);
    }

    /// <summary>
    /// Log out when uninstalling the record view; stop the scheduled comparison after all views are uninstalled, and the running event will still refresh the list.
    /// </summary>
    /// <param name="view">Uninstalled view</param>
    [RelayCommand]
    private void StopWatching(object? view)
    {
        if (view is null || !_watchers.Remove(view) || _watchers.Count > 0)
            return;
        StopChangeCheck();
    }

    /// <summary>
    /// Stop timing comparison.
    /// </summary>
    private void StopChangeCheck()
    {
        if (_watchCancellation is not { } cancellation)
            return;
        _watchCancellation = null;
        cancellation.Cancel();
        cancellation.Dispose();
    }

    /// <summary>
    /// The view is first compared once while the view is visible, and then the modification mark is compared every 5 seconds (only file and directory metadata is read). If it is different from the last refresh, it is refreshed on the UI thread.
    /// </summary>
    /// <param name="dispatcher">UI Scheduler</param>
    /// <param name="ct">Cancel when all views are uninstalled</param>
    private async Task WatchChangesAsync(Dispatcher dispatcher, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(ChangeCheckInterval);
        try
        {
            do
            {
                // 1. Compare tags in the background thread; wait until next time if the directory is temporarily inaccessible
                string stamp;
                try
                {
                    stamp = await Task.Run(() => _overview.GetChangeStamp(), ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    continue;
                }
                if (stamp == Volatile.Read(ref _lastChangeStamp))
                    continue;

                // 2. Refresh only when there are changes; refresh and record new marks.
                if (dispatcher.HasShutdownStarted)
                    return;
                await dispatcher.InvokeAsync(() => RefreshAsync(), DispatcherPriority.Background, ct).Task.Unwrap()
                    .ConfigureAwait(false);
            } while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested || dispatcher.HasShutdownStarted)
        {
            // The view is unloaded or the program exits, ending normally.
        }
        catch (Exception ex)
        {
            // Comparison failures must not become unhandled exceptions; the next view load will restart.
            System.Diagnostics.Debug.WriteLine(ex);
        }
    }

    /// <summary>
    /// Explicitly uncheck running: The running of this instance waits for the current executor to actually exit; the running request issued by the main instance stops the sub-instance, and the final status is reported subsequently.
    /// Other instances' own runs and disconnected delivered runs cannot be stopped from here (the button is unavailable).
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanCancelRun))]
    private async Task CancelRunAsync()
    {
        var selected = SelectedRun;
        if (selected is null)
            return;
        try
        {
            if (selected.StopAccess == PuloniaRunStopAccess.Dispatched && _dispatcher is { } dispatcher)
            {
                StatusMessage = $"Requesting '{selected.InstanceText}' to stop...";
                await dispatcher.CancelAsync(selected.RunId);
                await RefreshAsync(selected.RunId);
                StatusMessage = "Stop has been requested, and the status will be automatically updated after the execution instance finishes running.";
                return;
            }
            StatusMessage = "Stopping, waiting for the current task to exit...";
            await _taskService.CancelAsync(selected.RunId);
            await RefreshAsync(selected.RunId);
            StatusMessage = "Stopped.";
        }
        catch (Exception ex)
        {
            await ShowOperationErrorAsync("Stop failed:", ex);
        }
    }

    /// <summary>
    /// Use the original snapshot of the selected history, skip the nodes that have been confirmed successfully and continue with the remaining content.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanResumeRun))]
    private async Task ResumeRunAsync()
    {
        var selected = SelectedRun;
        if (selected is null)
            return;
        try
        {
            var runId = await _taskService.ResumeAsync(selected.Run.RunId);
            await RevealRunAsync(runId);
            StatusMessage = "The continuation has been started: Use the settings at the time of this run and continue the unfinished task.";
        }
        catch (Exception ex)
        {
            await ShowOperationErrorAsync("Failed to continue running:", ex);
        }
    }

    /// <summary>
    /// A new run starts from the user-selected snapshot node; pending runs require the user to explicitly assume replay selection.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanResumeFromNode))]
    private async Task ResumeFromNodeAsync()
    {
        var selected = SelectedRun;
        var node = SelectedRunNodeResult;
        if (selected is null || node is null)
            return;
        // The user is required to explicitly assume the replay selection when a pending run or the last result of any node is indeterminate.
        var allowUncertainReplay = PuloniaTaskRunClassifier.RequiresReplayConfirmation(selected.Run.Status,
            selected.Run.NodeResults);
        // The explicit starting point will replay the subsequent nodes. It may be repeated if it is confirmed successfully. Ordinary history also needs to be confirmed.
        var result = await ThemedMessageBox.ShowAsync(
            $"The settings at the time of this run will be retained and re-executed starting from '{node.TaskName}'. It and subsequent tasks will be executed again."
            + (allowUncertainReplay ? "\nThere are tasks whose results cannot be confirmed during this run. Please check in the game first." : "")
            + "\nContinue?", "Start with selected tasks", MessageBoxButton.YesNo,
            ThemedMessageBox.MessageBoxIcon.Warning, MessageBoxResult.No);
        if (result != MessageBoxResult.Yes)
            return;
        try
        {
            var runId = await _taskService.ResumeAsync(selected.Run.RunId, node.TaskAddress, allowUncertainReplay);
            await RevealRunAsync(runId);
            StatusMessage = $"The continuation has been started: the settings at the time of this run will be used, starting from '{node.TaskName}'.";
        }
        catch (Exception ex)
        {
            await ShowOperationErrorAsync("Failed starting from selected task:", ex);
        }
    }

    /// <summary>
    /// Read the latest running status from the service and try to keep the original selected request.
    /// </summary>
    [RelayCommand]
    private Task RefreshRunsAsync() => RefreshAsync();

    /// <summary>
    /// When the user actively submits or continues a run, the new run is displayed and the latest status of the run is immediately located.
    /// </summary>
    public async Task RevealRunAsync(string runId)
    {
        await RefreshAsync(runId);
    }

    /// <summary>
    /// Read account ID → name; when the account directory cannot be read, an empty table is returned, and the execution record is changed to display the account ID, which does not affect list refresh.
    /// </summary>
    private async Task<IReadOnlyDictionary<string, string>> LoadAccountNamesAsync()
    {
        try
        {
            var accounts = await _store.LoadAccountSettingsAsync();
            return accounts.Accounts.ToDictionary(account => account.Id, account => account.Name, StringComparer.Ordinal);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            return new Dictionary<string, string>();
        }
    }

    /// <summary>
    /// Refresh the run list and select the specified run first. Background events do not preempt the record that the user is viewing.
    /// The list merges the runs of all instances: runs in the memory of this instance, unarchived runs in the running status of other instances, and shared history. The history of the same run shall prevail.
    /// </summary>
    public async Task RefreshAsync(string? preferredRunId = null)
    {
        await _runRefreshGate.WaitAsync();
        try
        {
            var overview = await _overview.ListAsync();
            var accountNames = await LoadAccountNamesAsync();
            // The operation delivered by the main instance: it is stopped by the delivered client before it is completed, and it cannot be stopped remotely when the connection is disconnected.
            var dispatched = _dispatcher?.ListRuns().ToDictionary(run => run.RunId, StringComparer.Ordinal)
                             ?? new Dictionary<string, PuloniaDispatchedRun>(StringComparer.Ordinal);
            // Archived history does not change, and reusing entries avoids rebuilding old snapshots and rolling content for each live event.
            var archived = _allRuns.Where(item => item.IsHistorical).ToDictionary(item => item.Run.RunId);
            _allRuns.Clear();
            foreach (var run in overview.Runs)
                _allRuns.Add(run.IsHistorical && archived.TryGetValue(run.RunId, out var cached)
                    ? cached : new PuloniaTaskRunItemViewModel(run, _typeNames, accountNames, GetStopAccess(run, dispatched)));
            Volatile.Write(ref _lastChangeStamp, overview.ChangeStamp);
            ApplyPlanFilter(preferredRunId);
            // A successful refresh will only rewrite the description when there are recovery prompts, unreadable running status of other instances, or when it is necessary to clear the last failed and disappeared prompts, retaining the results of user operations.
            var notice = string.Join("\n", new[] { _taskService.RecoveryNotice, DescribeStateFailures(overview.StateFailures) }
                .OfType<string>());
            if (notice.Length > 0)
                StatusMessage = notice;
            else if (_lastRefreshFailed || (_lastNotice is not null && StatusMessage == _lastNotice))
                StatusMessage = string.Empty;
            _lastNotice = notice.Length > 0 ? notice : null;
            _lastRefreshFailed = false;
        }
        catch (Exception ex)
        {
            StatusMessage = "Failed to refresh execution records:" + ex.Message;
            _lastRefreshFailed = true;
        }
        finally
        {
            _runRefreshGate.Release();
        }
    }

    /// <summary>
    /// Schedule refreshes to the WPF UI thread when service status changes.
    /// </summary>
    private void OnRunChanged(object? sender, PuloniaTaskRunChangedEventArgs e) => _eventRefresh.Request();

    /// <summary>
    /// When the running status or connection changes, the refresh is also merged; the event may come from the pipeline background thread.
    /// </summary>
    private void OnDispatchedRunsChanged(object? sender, EventArgs e) => _eventRefresh.Request();

    /// <summary>
    /// Can unfinished runs be stopped from this instance: The runs of this instance are stopped as usual; runs issued by the main instance are stopped by the client and are unavailable when the connection is disconnected;
    /// The running of other instances can only be stopped on the instance interface.
    /// </summary>
    /// <param name="run">Run View</param>
    /// <param name="dispatched">Deliver the run in the tracker, the key is run ID</param>
    private PuloniaRunStopAccess GetStopAccess(PuloniaTaskRunView run,
        IReadOnlyDictionary<string, PuloniaDispatchedRun> dispatched)
    {
        if (run.IsHistorical || !PuloniaTaskRunClassifier.IsActive(run.Status) || run.Instance == _overview.CurrentInstanceKey)
            return PuloniaRunStopAccess.Local;
        if (dispatched.TryGetValue(run.RunId, out var tracked) && tracked.Instance == run.Instance)
            return tracked.IsDisconnected ? PuloniaRunStopAccess.Disconnected : PuloniaRunStopAccess.Dispatched;
        return PuloniaRunStopAccess.OtherInstance;
    }

    /// <summary>
    /// Description of the running status of other instances that cannot be read; empty when all are readable.
    /// </summary>
    /// <param name="failures">Unreadable running status file</param>
    private static string? DescribeStateFailures(IReadOnlyList<PuloniaTaskFileLoadFailure> failures)
        => failures.Count == 0
            ? null
            : $"The running status of {failures.Count} instances cannot be read, and the queued and running records of these instances have been skipped (the file has not been changed):"
              + string.Join("；", failures.Select(failure =>
                  PuloniaInstanceKey.DescribeDirectory(Path.GetFileName(Path.GetDirectoryName(failure.Path)) ?? "") + "：" + failure.Message));

    /// <summary>
    /// Synchronize the list by plan scope on the UI thread, and restore the selection by run, node address, and number of attempts.
    /// </summary>
    private void ApplyPlanFilter(string? preferredRunId = null)
    {
        var selectedRunId = preferredRunId ?? SelectedRun?.RunId;
        var selectedAddress = SelectedRunNodeResult?.TaskAddress;
        var selectedAttempt = SelectedRunNodeResult?.Attempt;
        var filtered = _allRuns.Where(item => PlanFilterId is null || item.Run.PlanId == PlanFilterId).ToArray();
        // Synchronize differences instead of clearing the list, keeping selected history entries and the scroll position of the virtualization list.
        for (var index = 0; index < filtered.Length; index++)
        {
            if (index < Runs.Count && ReferenceEquals(Runs[index], filtered[index]))
                continue;
            var oldIndex = Runs.IndexOf(filtered[index]);
            if (oldIndex >= 0)
                Runs.Move(oldIndex, index);
            else
                Runs.Insert(index, filtered[index]);
        }
        while (Runs.Count > filtered.Length)
            Runs.RemoveAt(Runs.Count - 1);
        // When there are running records of sub-instances, each entry is marked with the execution instance; only the running records of the main instance are not displayed.
        ShowInstanceBadges = filtered.Any(item => item.Run.Instance != PuloniaInstanceKey.Primary);
        // Unselected is also a valid state; background refresh and schedule switching cannot force selection back to the first history.
        // The selection is restored only if you explicitly submit/continue the specified request, or if the request the user is viewing is retained.
        SelectedRun = selectedRunId is { } runId
            ? Runs.FirstOrDefault(item => item.RunId == runId)
            : null;
        if (SelectedRun is { } current && current.RunId == selectedRunId)
            SelectedRunNodeResult = current.NodeDetails.FirstOrDefault(item =>
                item.TaskAddress == selectedAddress && item.Attempt == selectedAttempt) ?? SelectedRunNodeResult;
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(EmptyText));
    }

    /// <summary>
    /// Use the theme dialog box to report operation failures without affecting background task execution.
    /// </summary>
    private async Task ShowOperationErrorAsync(string prefix, Exception ex)
    {
        StatusMessage = prefix + ex.Message;
        await ThemedMessageBox.ErrorAsync(StatusMessage, "Failed to perform logging operation");
    }

    /// <summary>
    /// Check Run Refresh After Changes Cancel command.
    /// </summary>
    partial void OnSelectedRunChanged(PuloniaTaskRunItemViewModel? value)
    {
        // By default, the most recent task that failed or needs to be checked is selected, followed by the last task. Open the record to see where the problem lies.
        SelectedRunNodeResult = value?.NodeDetails.LastOrDefault(item =>
                                    item.StatusCategory is PuloniaTaskRunStatusCategory.Failed
                                        or PuloniaTaskRunStatusCategory.Attention)
                                ?? value?.NodeDetails.LastOrDefault();
        OnPropertyChanged(nameof(HasSelectedRun));
        OnPropertyChanged(nameof(CanCancelRun));
        OnPropertyChanged(nameof(CanResumeRun));
        OnPropertyChanged(nameof(CanResumeFromNode));
        CancelRunCommand.NotifyCanExecuteChanged();
        ResumeRunCommand.NotifyCanExecuteChanged();
        ResumeFromNodeCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// After the node result selection changes, refresh the command to continue running from the node.
    /// </summary>
    partial void OnSelectedRunNodeResultChanged(PuloniaTaskNodeResultViewModel? value)
    {
        OnPropertyChanged(nameof(HasSelectedNode));
        OnPropertyChanged(nameof(CanResumeFromNode));
        ResumeFromNodeCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Plan scope changes synchronize the list immediately and update the visibility of card titles.
    /// </summary>
    partial void OnPlanFilterIdChanged(string? value)
    {
        OnPropertyChanged(nameof(ShowPlanTitle));
        ApplyPlanFilter();
    }

    /// <summary>
    /// Synchronize the appearance and hiding of the description text after it changes.
    /// </summary>
    partial void OnStatusMessageChanged(string value) => OnPropertyChanged(nameof(HasStatusMessage));

    /// <summary>
    /// Are there any operation results or error instructions that need to be displayed?
    /// </summary>
    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(StatusMessage);
}
