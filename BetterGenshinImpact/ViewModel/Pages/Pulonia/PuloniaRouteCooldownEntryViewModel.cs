using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>
/// A completed record in the CD overview. The overview has no planning context, and the status and remaining time are calculated based on the rules at the time of recording (completion of <c>rule</c> in the record) and the account's server time zone;
/// The nodes in the plan are determined according to the current rules and are subject to the task tree mark.
/// </summary>
public sealed class PuloniaRouteCooldownEntryViewModel
{
    /// <summary>Original completion record. </summary>
    public PuloniaRouteCompletion Completion { get; }

    /// <summary>Record identity (account and route) for clearing. </summary>
    public PuloniaCooldownRecordKey Key { get; }

    /// The material group to which <summary> belongs; the list is displayed in groups according to it. </summary>
    public PuloniaRouteCooldownGroupViewModel Group { get; internal set; } = null!;

    /// <summary>The status of the rule when pressing record. </summary>
    public PuloniaRouteCooldownState State { get; }

    /// <summary>The next executable time calculated according to the recording rules; empty when it is one-time or not checked. </summary>
    public DateTimeOffset? NextEligibleAt { get; }

    /// <summary>Route file name (without extension). </summary>
    public string RouteName { get; }

    /// <summary>The directory where the route is located, and the warehouse route is the relative directory in the warehouse. </summary>
    public string Location { get; }

    /// <summary>The material or category identified at the time of recording; “Unidentified” when not identified. </summary>
    public string Material { get; }

    /// <summary>Explanation of rules when recording. </summary>
    public string RuleText { get; }

    /// <summary>Last success time. </summary>
    public string LastSuccessText { get; }

    /// <summary>Executable instructions next time: remaining time and absolute time. </summary>
    public string NextText { get; }

    /// <summary>Status text. </summary>
    public string StateText => PuloniaCooldownText.State(State);

    /// <summary>Record the display name of the account to which it belongs. </summary>
    public string ScopeText { get; }

    /// <summary>Hover description: Source run, execution instance and route identity. </summary>
    public string ToolTip { get; }

    /// <summary>Whether this run will be skipped (according to recording rules). </summary>
    public bool IsSkipped => State is PuloniaRouteCooldownState.CoolingDown or PuloniaRouteCooldownState.Completed;

    /// <summary>Combined text for search. </summary>
    internal string SearchText => RouteName + "\n" + Location + "\n" + Material;

    /// <summary>Create a record. </summary>
    /// <param name="completion">Complete recording. </param>
    /// <param name="accountId">Record the account ID. </param>
    /// <param name="accountName">Record the account name. </param>
    /// <param name="serverUtcOffsetMinutes">The minute offset in the account server time zone. </param>
    /// <param name="now">Current time. </param>
    public PuloniaRouteCooldownEntryViewModel(PuloniaRouteCompletion completion, string accountId, string accountName,
        int serverUtcOffsetMinutes, DateTimeOffset now)
    {
        Completion = completion;
        Key = new PuloniaCooldownRecordKey(accountId, completion.Route);
        var path = DescribePath(completion.Route);
        RouteName = Path.GetFileNameWithoutExtension(path);
        Location = Path.GetDirectoryName(path)?.Replace('\\', '/') ?? string.Empty;
        // Rules during recording: Restore from the rule summary of completed recording, and the status and next executable time are calculated based on it.
        var rule = completion.Rule.ToRefreshRule(completion.Route);
        Material = rule.MaterialName ?? "Not recognized";
        RuleText = rule.Description;
        LastSuccessText = PuloniaCooldownText.Time(completion.CompletedAt);
        var status = PuloniaRouteCooldown.GetStatus(rule, completion, now, serverUtcOffsetMinutes);
        State = status.State;
        NextEligibleAt = status.NextEligibleAt;
        NextText = State switch
        {
            PuloniaRouteCooldownState.CoolingDown => PuloniaCooldownText.Next(status.NextEligibleAt!.Value, now),
            PuloniaRouteCooldownState.Completed => "No more automatic execution",
            PuloniaRouteCooldownState.NotChecked or PuloniaRouteCooldownState.Unmatched => "No restrictions when recording",
            _ => "Executable"
        };
        ScopeText = accountName;
        ToolTip = $"Source run: {completion.RunId}\nExecution instance: {PuloniaInstanceKey.DescribeDirectory(completion.Instance.Replace(':', '-'))}\n"
                  + $"Route: {completion.Route}\nRecording rules: {RuleText}";
    }

    /// <summary>Convert the route identity into a readable path: the warehouse route removes the warehouse prefix, and the local route displays the complete path. </summary>
    private static string DescribePath(string identity)
    {
        if (identity.StartsWith("repository:", StringComparison.Ordinal))
        {
            var slash = identity.IndexOf('/');
            return slash >= 0 ? identity[(slash + 1)..] : identity;
        }
        return identity.StartsWith("local:", StringComparison.Ordinal) ? identity["local:".Length..] : identity;
    }
}

/// <summary>
/// Group headers in the CD overview grouped by material: number of records, number still on CD and earliest executable time.
/// </summary>
public sealed class PuloniaRouteCooldownGroupViewModel
{
    /// <summary>Material or category name. </summary>
    public string Material { get; }

    /// <summary>Group initial text, such as "Luoluoberry · 12 items · 8 items on CD · As early as 04:00 tomorrow". </summary>
    public string HeaderText { get; }

    /// <summary>Create a group header based on the currently displayed record in the group. </summary>
    /// <param name="material">Material or category name. </param>
    /// <param name="entries">Record in group. </param>
    public PuloniaRouteCooldownGroupViewModel(string material, IReadOnlyCollection<PuloniaRouteCooldownEntryViewModel> entries)
    {
        Material = material;
        var cooling = entries.Where(entry => entry.State == PuloniaRouteCooldownState.CoolingDown).ToArray();
        var completed = entries.Count(entry => entry.State == PuloniaRouteCooldownState.Completed);
        var parts = new List<string> { material, $"{entries.Count} items" };
        if (cooling.Length > 0) parts.Add($"{cooling.Length} CDs");
        if (completed > 0) parts.Add($"{completed} completed");
        if (cooling.Select(entry => entry.NextEligibleAt).Min() is { } earliest)
            parts.Add($"The earliest {earliest.ToLocalTime():MM-dd HH:mm} can be executed");
        HeaderText = string.Join(" · ", parts);
    }
}
