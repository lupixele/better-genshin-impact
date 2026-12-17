using System;
using System.Collections.Generic;
using System.Linq;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>
/// Organize immutable Pulonia running state into read-only entries that can be displayed directly on the page.
/// The list only displays status, time and result summary; running information and technical details are generated on demand after selection.
/// </summary>
public sealed class PuloniaTaskRunItemViewModel : ObservableObject
{
    /// <summary>
    /// Only parse the original snapshot when details are selected to avoid repeatedly expanding the entire history when refreshing the list; it will be empty when parsing fails.
    /// </summary>
    private readonly Lazy<PuloniaTaskSnapshot?> _snapshot;

    /// <summary>
    /// All nodes indexed by stable addresses in the snapshot can be used to find names for node details, current tasks, and starting points for continuation.
    /// </summary>
    private readonly Lazy<IReadOnlyDictionary<string, PuloniaTaskPreparedTask>> _snapshotTasks;

    /// <summary>
    /// Node details generated only when details are selected, excluding unenabled nodes.
    /// </summary>
    private readonly Lazy<IReadOnlyList<PuloniaTaskNodeResultViewModel>> _nodeDetails;

    /// <summary>
    /// The task type display name for which the executor is registered.
    /// </summary>
    private readonly IReadOnlyDictionary<string, string>? _typeNames;

    /// <summary>
    /// Account ID → Current name, used to display the running account; when empty, it returns to the account information or account ID in the snapshot.
    /// </summary>
    private readonly IReadOnlyDictionary<string, string>? _accountNames;

    /// <summary>
    /// The latest immutable running state.
    /// </summary>
    public PuloniaTaskRunView Run { get; }

    /// <summary>
    /// Run ID; select, cancel, and resume runs are targeted by this identity.
    /// </summary>
    public string RunId => Run.RunId;

    /// <summary>
    /// Plan name.
    /// </summary>
    public string PlanName => Run.PlanName;

    /// <summary>
    /// The Chinese display text of the current status; the run issued by the master instance displays "Connection disconnected, status unknown" during the connection disconnection (Overall Design 6.3).
    /// </summary>
    public string StatusText => IsDisconnected ? "Disconnected, status unknown" : PuloniaTaskHistoryText.Status(Run.Status);

    /// <summary>
    /// The semantic classification key of the status, for lists and details to be colored by category: running=in progress, success=success, failed=failed, attention=requires attention, and the rest are displayed in neutral gray.
    /// The classification rule is determined by <see cref="PuloniaTaskRunClassifier.Categorize"/>, which is only converted to the key used by the view trigger; when the connection is disconnected, the status is unknown and displayed as requiring attention.
    /// </summary>
    public string StatusKind => IsDisconnected
        ? PuloniaTaskHistoryText.CategoryKey(PuloniaTaskRunStatusCategory.Attention)
        : PuloniaTaskHistoryText.CategoryKey(PuloniaTaskRunClassifier.Categorize(Run.Status));

    /// <summary>
    /// Status icons; a clock for queued, a minus circle for stopped or expired, and an attention-on-demand display for lost connections.
    /// </summary>
    public SymbolRegular StatusIcon => PuloniaTaskHistoryText.CategoryIcon(
        IsDisconnected ? PuloniaTaskRunStatusCategory.Attention : PuloniaTaskRunClassifier.Categorize(Run.Status),
        Run.Status == PuloniaTaskRunStatus.Queued ? SymbolRegular.Clock24 : SymbolRegular.SubtractCircle24);

    /// <summary>
    /// The connection between the running and execution instances issued by the master instance and not yet completed has been disconnected, and the last received status may be out of date.
    /// </summary>
    public bool IsDisconnected => IsActive && StopAccess == PuloniaRunStopAccess.Disconnected;

    /// <summary>
    /// The short time in the list: the start time is taken for the run that has been started, and the submission time is taken for the queued run.
    /// </summary>
    public string TimeText => PuloniaTaskHistoryText.ShortTime(Run.StartedAt ?? Run.SubmittedAt);

    /// <summary>
    /// Current status summary or final reason.
    /// </summary>
    public string Message => Run.Message;

    /// <summary>
    /// The reason why the details header is displayed: the current task is running, and the reason for failure or stop is after the end; the status explains everything when it ends successfully, and "Planned run completed" is not repeated.
    /// </summary>
    public string? DetailMessage => Run.Status == PuloniaTaskRunStatus.Succeeded || string.IsNullOrWhiteSpace(Run.Message)
        ? null
        : Run.Message;

    /// <summary>
    /// Completed node attempt results.
    /// </summary>
    public IReadOnlyList<PuloniaTaskNodeResult> NodeResults => Run.NodeResults;

    /// <summary>
    /// Details of node attempts, excluding tasks that were not executed due to shutdown of itself or its parent group; arranged in order of execution, with one row for each retry attempt.
    /// </summary>
    public IReadOnlyList<PuloniaTaskNodeResultViewModel> NodeDetails => _nodeDetails.Value;

    /// <summary>
    /// The number of tasks that are not enabled and not listed.
    /// </summary>
    public int DisabledTaskCount => NodeResults.Count(IsDisabled);

    /// <summary>
    /// Description below the node list; empty if there are no tasks enabled.
    /// </summary>
    public string? DisabledTaskText => DisabledTaskCount > 0 ? $"There are {DisabledTaskCount} tasks that are not enabled and are not listed." : null;

    /// <summary>
    /// Summary of results: Counts are sorted by the last attempt for each task, retries are not counted twice for different tasks, e.g. "Success 5 · Failure 1 · Retry 2 times".
    /// </summary>
    public string? SummaryText
    {
        get
        {
            var counted = NodeResults.Where(item => !IsDisabled(item)).ToArray();
            if (counted.Length == 0)
                return null;
            var finals = counted.GroupBy(item => item.TaskAddress, StringComparer.Ordinal).Select(group => group.Last()).ToArray();
            var parts = finals
                .GroupBy(item => PuloniaTaskHistoryText.AttemptStatus(item).Bucket)
                .OrderBy(group => Array.IndexOf(PuloniaTaskHistoryText.BucketOrder, group.Key) is var index and >= 0 ? index : int.MaxValue)
                .Select(group => $"{group.Key} {group.Count()}")
                .ToList();
            // Only attempts that have been actually executed are counted as retries; the results of skipping and continuing have no number of attempts.
            var retries = counted.Count(item => item.Attempt > 1);
            if (retries > 0)
                parts.Add($"Retry {retries} times");
            return string.Join(" · ", parts);
        }
    }

    /// <summary>
    /// Subtitles in list and detail headers: trigger method, start time and duration.
    /// </summary>
    public string SubtitleText
    {
        get
        {
            var parts = new List<string> { PuloniaTaskHistoryText.Source(Run.Source) };
            if (Run.StartedAt is { } started)
            {
                parts.Add(PuloniaTaskHistoryText.Time(started) + "start");
                if (Run.FinishedAt is { } finished)
                    parts.Add("time" + PuloniaTaskHistoryText.Duration(finished - started));
            }
            else
                parts.Add(PuloniaTaskHistoryText.Time(Run.SubmittedAt) + "submit");
            return string.Join(" · ", parts);
        }
    }

    /// <summary>
    /// Display a prompt when there are results that require manual verification (executed but not confirmed, partially completed, or pending).
    /// </summary>
    public bool NeedsVerification => PuloniaTaskRunClassifier.HasUncertainAttempt(NodeResults);

    /// <summary>
    /// Account description in the list: Displays the running account name. If the UID comparison is inconsistent, the UID tail number read in the game is attached;
    /// The running account has not been determined, or the directory has only one account and is empty when running normally under the current account of this instance. Do not disturb users who have only one account.
    /// </summary>
    public string? AccountText
    {
        get
        {
            if (Run.AccountId is not { } accountId)
                return null;
            if (Run.UidCheck == PuloniaTaskUidCheck.Mismatched)
                return $"{GetAccountName(accountId)} · {ObservedUidText}";
            if (Run.AccountSource == PuloniaTaskAccountSource.InstanceCurrent && _accountNames is not { Count: > 1 })
                return null;
            return GetAccountName(accountId);
        }
    }

    /// <summary>The UID comparison is inconsistent at the beginning of the run following the current account; the list highlights this run with a prompt color. </summary>
    public bool HasUidMismatch => Run.UidCheck == PuloniaTaskUidCheck.Mismatched;

    /// <summary>
    /// Running information: trigger method, account, instance, execution scope, continuation source and each time point; only items related to this run are listed.
    /// </summary>
    public IReadOnlyList<PuloniaTaskHistoryField> InfoFields
    {
        get
        {
            var fields = new List<PuloniaTaskHistoryField>
            {
                new("Trigger mode", PuloniaTaskHistoryText.Source(Run.Source)),
                new("running account", DescribeAccount())
            };
            // The history directory is shared by all instances and always identifies the execution instance
            fields.Add(new PuloniaTaskHistoryField("Running instance", InstanceText));
            fields.Add(new PuloniaTaskHistoryField("Execution scope", Run.TargetTaskId is { } target
                ? "only'" + (FindTaskName(task => task.TaskId == target || task.SourceTaskId == target) ?? "Partial tasks") + "”"
                : "the whole plan"));
            if (Run.ResumedFromRunId is not null)
                fields.Add(new PuloniaTaskHistoryField("Continue running", Run.ResumeFromTaskAddress is { } from
                    ? $"Inherits the settings from the previous run, starting from '{(_snapshotTasks.Value.TryGetValue(from, out var start) ? start.Name : from)}'"
                    : "Inherits the settings from the previous run and continues unfinished tasks"));
            if (Run.OccurrenceUtc is { } occurrence)
                fields.Add(new PuloniaTaskHistoryField("Trigger time", PuloniaTaskHistoryText.Time(occurrence)));
            if (Run.DeadlineUtc is { } deadline)
                fields.Add(new PuloniaTaskHistoryField("Start at the latest", PuloniaTaskHistoryText.Time(deadline)));
            fields.Add(new PuloniaTaskHistoryField("Submission time", PuloniaTaskHistoryText.Time(Run.SubmittedAt)));
            fields.Add(new PuloniaTaskHistoryField("start time", PuloniaTaskHistoryText.Time(Run.StartedAt)));
            fields.Add(new PuloniaTaskHistoryField("end time", PuloniaTaskHistoryText.Time(Run.FinishedAt)));
            fields.Add(new PuloniaTaskHistoryField("time", PuloniaTaskHistoryText.Duration(Run.StartedAt, Run.FinishedAt)));
            return fields;
        }
    }

    /// <summary>
    /// Internal identifiers for troubleshooting: run ID, trigger, continuation source, current node address and CD record of this route.
    /// </summary>
    public IReadOnlyList<PuloniaTaskHistoryField> TechnicalFields
    {
        get
        {
            var fields = new List<PuloniaTaskHistoryField> { new("Run ID", Run.RunId), new("source", Run.Source) };
            if (Run.TriggerId is { } trigger)
                fields.Add(new PuloniaTaskHistoryField("Trigger ID", trigger));
            if (Run.TargetTaskId is { } target)
                fields.Add(new PuloniaTaskHistoryField("Execution scope node ID", target));
            if (Run.ResumedFromRunId is { } from)
                fields.Add(new PuloniaTaskHistoryField("Resume source run ID", from));
            if (Run.ResumeFromTaskAddress is { } start)
                fields.Add(new PuloniaTaskHistoryField("Continue running starting address", start));
            if (Run.CurrentTaskAddress is { } current)
                fields.Add(new PuloniaTaskHistoryField("Current or most recently ended node address", current));
            fields.AddRange(RouteCompletionFields);
            return fields;
        }
    }

    /// <summary>
    /// The route completed this time; empty if not available.
    /// </summary>
    public IReadOnlyList<PuloniaTaskHistoryField> RouteCompletionFields
        => Run.RouteCompletions.Select(PuloniaTaskNodeResultViewModel.CreateCompletionField).ToArray();

    /// <summary>
    /// Whether the run is not over yet (queuing, running, or stopped); when it is not over, the details display the "Stop" button. See <see cref="CanCancel"/> for whether you can click it.
    /// </summary>
    public bool IsActive => PuloniaTaskRunClassifier.IsActive(Run.Status);

    /// <summary>
    /// Can this instance stop this operation: the operation of this instance, or the normal operation of the main instance's delivery and connection.
    /// </summary>
    public PuloniaRunStopAccess StopAccess { get; }

    /// <summary>
    /// Whether the current status can still be canceled by request from this instance; other instances' own running and the delivered running of disconnected connections cannot be stopped.
    /// </summary>
    public bool CanCancel => IsActive && StopAccess is PuloniaRunStopAccess.Local or PuloniaRunStopAccess.Dispatched;

    /// <summary>
    /// Description of the "Stop" button; if it cannot be stopped, explain the reason and where to stop.
    /// </summary>
    public string StopToolTip => StopAccess switch
    {
        PuloniaRunStopAccess.Dispatched => $"Request '{InstanceText}' to stop this run; the status will be automatically updated after the execution instance ends.",
        PuloniaRunStopAccess.Disconnected => $"The connection with '{InstanceText}' has been disconnected and cannot be stopped remotely. Please stop it on the interface of this instance.",
        PuloniaRunStopAccess.OtherInstance => $"This run is executed at '{InstanceText}', please stop on the instance interface.",
        _ => "Stop this run and wait for the current task to exit"
    };

    /// <summary>
    /// Description of the account label in the list; if the UID comparison is inconsistent, the progress is still recorded according to the running account.
    /// </summary>
    public string AccountToolTip => HasUidMismatch
        ? "The UID read in the game at the start of the run is inconsistent with the current account of this instance, and the current progress is still recorded according to this account. Please confirm the account logged in to the game."
        : "The running account for this run";

    /// <summary>
    /// Whether the current entry has been written to immutable history.
    /// </summary>
    public bool IsHistorical => Run.IsHistorical;

    /// <summary>
    /// Whether the current history can continue using the original snapshot.
    /// </summary>
    public bool CanResume => IsHistorical && Run.Status != PuloniaTaskRunStatus.Succeeded;

    /// <summary>
    /// Display name of the execution instance: main instance, desktop clone, or "Yun Yuanshen · Instance Name".
    /// </summary>
    public string InstanceText => PuloniaInstanceKey.Describe(Run.Instance);

    /// <summary>
    /// Create page execution entries.
    /// </summary>
    /// <param name="run">Running status. </param>
    /// <param name="typeNames">Task type display name. </param>
    /// <param name="accountNames">Account ID → Name; if empty, only the account information or account ID in the snapshot will be displayed. </param>
    /// Can <param name="stopAccess"> be stopped from this instance before it ends? The default is the running of this instance. </param>
    public PuloniaTaskRunItemViewModel(PuloniaTaskRunView run,
        IReadOnlyDictionary<string, string>? typeNames = null, IReadOnlyDictionary<string, string>? accountNames = null,
        PuloniaRunStopAccess stopAccess = PuloniaRunStopAccess.Local)
    {
        Run = run;
        _typeNames = typeNames;
        _accountNames = accountNames;
        StopAccess = stopAccess;
        _snapshot = new Lazy<PuloniaTaskSnapshot?>(ReadSnapshot);
        _snapshotTasks = new Lazy<IReadOnlyDictionary<string, PuloniaTaskPreparedTask>>(IndexSnapshotTasks);
        _nodeDetails = new Lazy<IReadOnlyList<PuloniaTaskNodeResultViewModel>>(CreateNodeDetails);
    }

    /// <summary>
    /// Whether the node is not executing because it or its parent group is down.
    /// </summary>
    private static bool IsDisabled(PuloniaTaskNodeResult result) => result.ReasonCode == PuloniaTaskRunClassifier.DisabledReason;

    /// <summary>
    /// Running account description: Name · Source (current account or plan specified for this instance) · UID verification or comparison result,
    /// For example, "B · The current account of this instance · The UID is consistent" "C · Plan specified · Verified UID" "A · The current account of this instance · The last number read in the game is 2222" (Overall Design 9.6).
    /// </summary>
    private string DescribeAccount()
    {
        if (Run.AccountId is not { } accountId)
            return Run.Status == PuloniaTaskRunStatus.Queued ? "OK when run starts" : "Undetermined (this run does not contain game tasks or execution has not started)";
        var parts = new List<string> { GetAccountName(accountId) };
        switch (Run.AccountSource)
        {
            case PuloniaTaskAccountSource.Specified:
                parts.Add("Plan designation");
                parts.Add(Run.VerifiedUid is not null ? "UID verified" : "UID not verified");
                break;
            case PuloniaTaskAccountSource.InstanceCurrent:
                parts.Add("The current account of this instance");
                parts.Add(Run.UidCheck switch
                {
                    PuloniaTaskUidCheck.Matched => "UID consistent",
                    PuloniaTaskUidCheck.Mismatched => ObservedUidText,
                    _ => "UID not matched"
                });
                break;
        }
        return string.Join(" · ", parts);
    }

    /// <summary>
    /// When the UID comparison is inconsistent, the UID read in the game will only display the tail number, such as "The tail number read in the game is 2222"; if the UID read is not recorded, it means there is an inconsistency.
    /// </summary>
    private string ObservedUidText => Run.ObservedUid is { Length: > 0 } observed
        ? "Read the last number in the game" + PuloniaAccountChoiceViewModel.UidTail(observed)
        : "The UID read in the game is inconsistent";

    /// <summary>
    /// The display name of the running account: the current name in the account directory takes precedence, followed by the account profile fixed by the snapshot, and finally the account ID.
    /// </summary>
    /// <param name="accountId">Running account ID. </param>
    private string GetAccountName(string accountId)
    {
        if (_accountNames?.TryGetValue(accountId, out var name) == true)
            return name;
        try
        {
            if (_snapshot.Value?.GenshinAccountJson is { } json
                && PuloniaTaskJson.Read<PuloniaGenshinAccountProfile>(json) is { } account && account.Id == accountId)
                return account.Name;
        }
        catch (Exception ex) when (ex is Newtonsoft.Json.JsonException or PuloniaTaskValidationException)
        {
            // When the account information cannot be read, the account ID is displayed and does not affect other running information.
        }
        return "Account" + accountId;
    }

    /// <summary>
    /// Conditionally finds the name of the first node in the snapshot; empty if the snapshot is not readable.
    /// </summary>
    private string? FindTaskName(Func<PuloniaTaskPreparedTask, bool> predicate)
        => _snapshotTasks.Value.Values.FirstOrDefault(predicate)?.Name;

    /// <summary>
    /// Read the current snapshot; old snapshots or parsing failures only affect the settings and name display, and historical parameters will not be rebuilt based on the current editing content.
    /// </summary>
    private PuloniaTaskSnapshot? ReadSnapshot()
    {
        try
        {
            return string.IsNullOrWhiteSpace(Run.SnapshotJson) ? null : PuloniaTaskJson.ReadSnapshot(Run.SnapshotJson);
        }
        catch (Exception ex) when (ex is Newtonsoft.Json.JsonException or PuloniaTaskValidationException)
        {
            return null;
        }
    }

    /// <summary>
    /// The snapshot is fully expanded according to the stable address index. Nodes with the same name and retries will not overwrite parameters of each other.
    /// </summary>
    private IReadOnlyDictionary<string, PuloniaTaskPreparedTask> IndexSnapshotTasks()
    {
        var tasks = new Dictionary<string, PuloniaTaskPreparedTask>(StringComparer.Ordinal);
        if (_snapshot.Value is { } snapshot)
            AddSnapshotTasks(snapshot.RootTask, tasks);
        return tasks;
    }

    /// <summary>
    /// Match the node results with the current snapshot; failure in snapshot parsing will not cause the saved execution results to lose viewing access.
    /// </summary>
    private IReadOnlyList<PuloniaTaskNodeResultViewModel> CreateNodeDetails()
        => NodeResults.Where(result => !IsDisabled(result)).Select(result => new PuloniaTaskNodeResultViewModel(result,
            _snapshotTasks.Value.GetValueOrDefault(result.TaskAddress),
            result.TaskType == "genshin.account.prepare" ? "Switch account" : _typeNames?.GetValueOrDefault(result.TaskType) ?? result.TaskType,
            Run.RouteCompletions)).ToArray();

    /// <summary>
    /// Register snapshot nodes recursively.
    /// </summary>
    private static void AddSnapshotTasks(PuloniaTaskPreparedTask task, Dictionary<string, PuloniaTaskPreparedTask> tasks)
    {
        tasks[task.TaskAddress] = task;
        foreach (var child in task.Children)
            AddSnapshotTasks(child, tasks);
    }
}
