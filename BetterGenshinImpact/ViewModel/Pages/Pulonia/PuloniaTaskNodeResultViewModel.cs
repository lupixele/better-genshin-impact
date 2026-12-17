using System;
using System.Collections.Generic;
using System.Linq;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>
/// Type-specific details for node attempts. Only running snapshots and real results are used. Edited plans or resources are not read.
/// The result key and verification boundary are explained by <see cref="PuloniaTaskResultInterpreter"/>. This class is only responsible for formatting and display.
/// The display is divided into three levels: results (visible by default), settings and technical details used at that time (hidden by default, viewed when troubleshooting).
/// </summary>
public sealed class PuloniaTaskNodeResultViewModel : ObservableObject
{
    /// <summary>
    /// The merged display status, status text, color and icon are all derived from it.
    /// </summary>
    private readonly (string Text, string Bucket, PuloniaTaskRunStatusCategory Category) _status;

    /// <summary>
    /// Raw results from this attempt.
    /// </summary>
    public PuloniaTaskNodeResult Result { get; }

    /// <summary>
    /// Stable node address in snapshot.
    /// </summary>
    public string TaskAddress => Result.TaskAddress;

    /// <summary>
    /// Node name fixed on commit.
    /// </summary>
    public string TaskName => Result.TaskName;

    /// <summary>
    /// Number of node attempts for recovery selection after refresh.
    /// </summary>
    public int Attempt => Result.Attempt;

    /// <summary>
    /// The Chinese name of the current type.
    /// </summary>
    public string TypeText { get; }

    /// <summary>
    /// A single status that combines the scheduling status and business completion level, such as "successful", "executed, pending verification", "route CD in progress".
    /// </summary>
    public string StatusText => _status.Text;

    /// <summary>
    /// The category into which the run summary is placed.
    /// </summary>
    internal string StatusBucket => _status.Bucket;

    /// <summary>
    /// Colored categories for default selection of failed or pending nodes.
    /// </summary>
    internal PuloniaTaskRunStatusCategory StatusCategory => _status.Category;

    /// <summary>
    /// The shading keys used by view triggers share the same set of styles as the run state.
    /// </summary>
    public string StatusKind => PuloniaTaskHistoryText.CategoryKey(_status.Category);

    /// <summary>
    /// Status icons; neutral states (skip, stop) use a minus sign circle.
    /// </summary>
    public SymbolRegular StatusIcon => PuloniaTaskHistoryText.CategoryIcon(_status.Category, SymbolRegular.SubtractCircle24);

    /// <summary>
    /// Whether the executor is actually called; nodes that are not enabled, continued and route CD skipped have no execution time.
    /// </summary>
    public bool WasExecuted => Attempt > 0;

    /// <summary>
    /// The time consumption on the right side of the node row; it is empty when it is not executed.
    /// </summary>
    public string? DurationText => WasExecuted ? PuloniaTaskHistoryText.Duration(Result.FinishedAt - Result.StartedAt) : null;

    /// <summary>
    /// Time summary in the details: start, end and time consumption; explain the reason if it is not executed.
    /// </summary>
    public string TimingText => WasExecuted
        ? $"{PuloniaTaskHistoryText.Time(Result.StartedAt)} → {Result.FinishedAt.ToLocalTime():HH:mm:ss} · Time taken {DurationText}"
        : "Not executed";

    /// <summary>
    /// Round marker when retrying, e.g. "2nd attempt"; empty for first attempt.
    /// </summary>
    public string? AttemptText => Attempt > 1 ? $"{Attempt}th attempt" : null;

    /// <summary>
    /// Executor original message or exception reason.
    /// </summary>
    public string Message => Result.Message;

    /// <summary>
    /// A line below the node line says: Show the reason only for non-success, keep the success line simple.
    /// </summary>
    public string? BriefText => _status.Category == PuloniaTaskRunStatusCategory.Success || string.IsNullOrWhiteSpace(Message)
        ? null
        : Message;

    /// <summary>
    /// Verification boundary description when the results require manual verification to avoid interpreting script return or route end as having been claimed/collected successfully; in other cases, it is empty.
    /// </summary>
    public string? VerificationNote { get; }

    /// <summary>
    /// A type-specific result field that retains unknown extended data; it is empty when the executor does not return data.
    /// </summary>
    public IReadOnlyList<PuloniaTaskHistoryField> ResultFields { get; }

    /// <summary>
    /// The resources, valid parameters (including sources) and execution strategies in the current snapshot.
    /// </summary>
    public IReadOnlyList<PuloniaTaskHistoryField> SettingsFields { get; }

    /// <summary>
    /// Internal information for troubleshooting: node address, reason code, resource version, structured evidence, and route CD records.
    /// </summary>
    public IReadOnlyList<PuloniaTaskHistoryField> TechnicalFields { get; }

    /// <summary>
    /// Unformatted truncated node raw JSON for troubleshooting extended executor results.
    /// </summary>
    public string RawJson => PuloniaTaskJson.Write(Result);

    /// <summary>
    /// Build type-specific presentations from fixed snapshots, explicitly stating when old history is missing input.
    /// </summary>
    public PuloniaTaskNodeResultViewModel(PuloniaTaskNodeResult result, PuloniaTaskPreparedTask? task,
        string typeText, IEnumerable<PuloniaRouteCompletion> routeCompletions)
    {
        Result = result;
        TypeText = typeText;
        _status = PuloniaTaskHistoryText.AttemptStatus(result);
        // The verification boundaries of each type are uniformly described by Pulonia result interpretation, and are only prompted when the results need to be verified.
        VerificationNote = _status.Category == PuloniaTaskRunStatusCategory.Attention
            ? PuloniaTaskResultInterpreter.GetVerificationNote(result.TaskType)
            : null;
        ResultFields = PuloniaTaskResultInterpreter.ReadEntries(result)
            .Select(entry => new PuloniaTaskHistoryField(entry.Label, FormatEntry(entry)))
            .ToArray();
        SettingsFields = CreateSettingsFields(task);
        TechnicalFields = CreateTechnicalFields(result, task,
            routeCompletions.Where(item => item.TaskAddress == TaskAddress && item.Attempt == Attempt));
    }

    /// <summary>
    /// Display a route completed this time as complete reproducible content, and retain the runs, nodes and number of attempts to check idempotence.
    /// </summary>
    public static PuloniaTaskHistoryField CreateCompletionField(PuloniaRouteCompletion completion)
        => new($"Route completed this time · {completion.Attempt}th attempt",
            $"Route: {completion.Route}\nNode: {completion.TaskAddress}\n"
            + $"Execution example: {PuloniaInstanceKey.DescribeDirectory(completion.Instance.Replace(':', '-'))}\n"
            + $"Completion time: {PuloniaTaskHistoryText.Time(completion.CompletedAt)}\n"
            + $"Recording rules: {completion.Rule.ToRefreshRule(completion.Route).Description}");

    /// <summary>
    /// Convert a result explanation to display text; missing key results are explicitly stated, and missing bools or exit codes are not displayed as false or 0.
    /// </summary>
    private static string FormatEntry(PuloniaTaskResultEntry entry) => entry.Kind switch
    {
        PuloniaTaskResultEntryKind.NotReturned => "Not returned (may fail or cancel before result is produced)",
        PuloniaTaskResultEntryKind.NotCounted => "Not counted",
        PuloniaTaskResultEntryKind.NoFailure => "none",
        PuloniaTaskResultEntryKind.FailureNotProvided => "Not provided",
        PuloniaTaskResultEntryKind.Rewards => FormatRewards((JArray)entry.Value!),
        PuloniaTaskResultEntryKind.CollectedItems => FormatCollectedItems((JObject)entry.Value!),
        _ => FormatValue(entry.Value ?? JValue.CreateNull())
    };

    /// <summary>
    /// Format the reward array as row-by-row "name × quantity"; display a question mark when the quantity is missing.
    /// </summary>
    private static string FormatRewards(JArray items) => items.Count == 0
        ? "No reward recognized."
        : string.Join("\n", items.OfType<JObject>().Select(item =>
            $"{item.Value<string>("name")} ×{(item["count"] is { Type: not JTokenType.Null } count ? count.ToString(Formatting.None) : "?")}"));

    /// <summary>
    /// Format route pick statistics as row-by-row Name × Quantity.
    /// </summary>
    private static string FormatCollectedItems(JObject items) => items.Count == 0
        ? "Counted, no items picked up"
        : string.Join("\n", items.Properties().Select(item => $"{item.Name} × {FormatValue(item.Value)}"));

    /// <summary>
    /// Displays the resources, valid parameters and execution strategies of the current snapshot; the parameter source is converted to Chinese and the internal address is not displayed.
    /// </summary>
    private static IReadOnlyList<PuloniaTaskHistoryField> CreateSettingsFields(PuloniaTaskPreparedTask? task)
    {
        if (task is null)
            return [new PuloniaTaskHistoryField("Current setting", "The corresponding task cannot be found in the snapshot of this record, and the settings at that time cannot be displayed.")];
        var fields = new List<PuloniaTaskHistoryField>();
        if (task.Path is not null)
            fields.Add(new PuloniaTaskHistoryField(PuloniaTaskResultInterpreter.GetResourcePathLabel(task.TaskType), task.Path));
        foreach (var parameter in task.Parameters.Properties())
        {
            var source = task.ParameterSources.TryGetValue(parameter.Name, out var origin) ? $"（{DescribeParameterSource(origin)}）" : "";
            // The Chinese name of the parameter shares the same mapping with the editor, and the unknown extension key remains the original text.
            fields.Add(new PuloniaTaskHistoryField(PuloniaTaskFieldNames.GetDisplayName(parameter.Name) + source,
                FormatValue(parameter.Value)));
        }
        fields.Add(new PuloniaTaskHistoryField("execution strategy", DescribePolicy(task.Policy)));
        return fields;
    }

    /// <summary>
    /// Convert the parameter sources (default/type, settings, node address, call/address) recorded in the snapshot into instructions that users can understand.
    /// </summary>
    private static string DescribeParameterSource(string source)
    {
        if (source.StartsWith("default", StringComparison.Ordinal))
            return "default value";
        if (source == "settings")
            return "Sharing settings";
        return source.StartsWith("call/", StringComparison.Ordinal) ? "Specify this run" : "Task itself settings";
    }

    /// <summary>
    /// Write the execution strategy in one sentence: behavior after failure, retries and time limits.
    /// </summary>
    private static string DescribePolicy(PuloniaTaskPolicy policy)
    {
        var retries = policy.MaxRetries ?? 0;
        var delay = policy.RetryDelaySeconds ?? 0;
        var retry = retries <= 0
            ? "Do not retry"
            : delay <= 0
                ? $"Retry immediately after failure, up to {retries} times"
                : $"Wait for {PuloniaTaskHistoryText.Duration(TimeSpan.FromSeconds(delay))} to retry after failure, up to {retries} times";
        var timeout = policy.TimeoutSeconds is { } seconds
            ? "time limit" + PuloniaTaskHistoryText.Duration(TimeSpan.FromSeconds(seconds))
            : "No time limit";
        return $"On failure {PuloniaTaskHistoryText.FailureBehavior(policy.FailureBehavior)}; {retry}; {timeout}";
    }

    /// <summary>
    /// Gather internal information for troubleshooting; structured evidence and route CD records are only listed if they exist.
    /// </summary>
    private static IReadOnlyList<PuloniaTaskHistoryField> CreateTechnicalFields(PuloniaTaskNodeResult result,
        PuloniaTaskPreparedTask? task, IEnumerable<PuloniaRouteCompletion> completions)
    {
        var fields = new List<PuloniaTaskHistoryField>
        {
            new("Task address", result.TaskAddress),
            new("Task type", result.TaskType),
            new("number of attempts", result.Attempt == 0 ? "Not executed" : result.Attempt.ToString())
        };
        if (!string.IsNullOrWhiteSpace(result.ReasonCode))
            fields.Add(new PuloniaTaskHistoryField("reason code", result.ReasonCode));
        if (task?.ResourceVersion is { } version)
            fields.Add(new PuloniaTaskHistoryField("Fixed resource version (SHA-256)", version));
        // The route and node results completed this time are submitted in the same write disk (the completion record has been written to the account directory first), and the complete content is retained here for verification.
        fields.AddRange(completions.Select(CreateCompletionField));
        fields.AddRange(result.Evidence.Select((item, index) => new PuloniaTaskHistoryField(
            $"evidence{index + 1} · {item.Kind} · {item.Source}",
            $"Occurrence time: {PuloniaTaskHistoryText.Time(item.OccurredAt)}\n{item.Data.ToString(Formatting.Indented)}")));
        return fields;
    }

    /// <summary>
    /// The complete contents of text and JSON are preserved, and empty strings, null and boolean values ​​are clearly distinguished.
    /// </summary>
    private static string FormatValue(JToken value) => value.Type switch
    {
        JTokenType.Boolean => value.Value<bool>() ? "Yes" : "No",
        JTokenType.Null => "not set",
        JTokenType.String => string.IsNullOrEmpty(value.Value<string>()) ? "(null)" : value.Value<string>()!,
        _ => value.ToString(Formatting.Indented)
    };
}
