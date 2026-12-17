using System;
using System.Collections.Generic;
using System.Linq;

namespace BetterGenshinImpact.GameTask.Common.Resin;

/// <summary>Uniform plain text formatting of resin setup summaries and execution reports, independent of interface. </summary>
public static class ResinUsageText
{
    /// <summary>At the beginning, there is insufficient resin to skip the copy once to claim the prize. </summary>
    public const string Skipped = "Insufficient resin, prize collection has not started.";

    /// <summary>The unified prompt for the number of times to claim prizes has not been filled in yet. </summary>
    public const string MissingCount = "Number of times not yet filled in";

    /// <summary>Unified prompt for available resin not selected yet. </summary>
    public const string MissingAllowed = "No available resin has been selected yet";

    /// <summary>Explanation of the number of times to receive prizes. </summary>
    public const string RunCountDescription = "Only count the number of times you successfully claim rewards";

    /// <summary>Format the retained settings for the composition task; old non-positive numbers represent the default composition. </summary>
    public static string CraftSummary(int minResinToKeep)
        => minResinToKeep <= 0 ? "Synthesize by default quantity" : $"Retain {minResinToKeep} original resin after synthesis";

    /// <summary>Explanation of usage methods. Unsupported methods will be given priority in displaying the reasons given by the capabilities. </summary>
    public static string ModeDescription(ResinUsageMode mode, ResinUsageCapability capability)
    {
        if (!capability.Modes.Contains(mode))
            return mode == ResinUsageMode.PerType
                ? capability.Hints.PerTypeUnsupportedReason ?? "This task does not support separate specification by resin."
                : "This task does not support this usage";
        return mode switch
        {
            ResinUsageMode.Exhaust => "Use the allowed resin in sequence, and it will end when less than one time is used to claim the prize.",
            ResinUsageMode.RunCount => "It will end after the number of successful rewards has been received, and it will end early when there is insufficient resin.",
            _ => "Each resin has a designated number of times to claim the prize."
        };
    }

    /// <summary>Resin group title. </summary>
    public static string KindsHeader(ResinUsageMode mode)
        => mode == ResinUsageMode.PerType ? "Number of awards received for each resin" : "Available resins";

    /// <summary>Fixed usage order and zero value description of resin grouping. </summary>
    public static string KindsDescription(ResinUsageMode mode)
        => mode == ResinUsageMode.PerType ? "0 means do not use this type of resin; when one type is insufficient, use the next type" : "Use in order from top to bottom";

    /// <summary>Resin row description, distinguishing between direct reward receiving, pre-war supplementation, separate designation and tasks are not supported. </summary>
    public static string KindDescription(ResinKind kind, ResinUsageMode mode, ResinUsageCapability capability)
    {
        if (!capability.IsSupported(kind))
            return capability.Hints.UnsupportedReasons[kind] ?? $"This task cannot be used {DisplayName(kind)}";
        if (mode == ResinUsageMode.PerType)
            return kind switch
            {
                ResinKind.Condensed => "first used",
                ResinKind.Original => "Use after concentration is complete",
                ResinKind.Transient => "Use after completion of the original",
                _ => "Use after a moment"
            };
        if (capability.Kinds[kind] == ResinKindSupport.Replenish)
            return kind == ResinKind.Transient ? "When the original essence is less than 40, it will be replenished with original resin before the war." : "When it is unavailable for a moment, it will be replenished with original resin before the war.";
        if (capability.LockedKind == ResinKind.Original && kind == ResinKind.Original)
            return "The boss reward has a fixed cost of 40 Original Resin.";
        var description = kind switch
        {
            ResinKind.Condensed => "first used",
            ResinKind.Original => "Use when concentration is insufficient",
            ResinKind.Transient => "It is turned off by default. Use it when the concentration and essence are insufficient after turning it on.",
            _ => "It is turned off by default. Use it when it is unavailable for a moment after turning it on."
        };
        return mode == ResinUsageMode.Exhaust && kind is ResinKind.Transient or ResinKind.Fragile
            ? description + ", until used up" : description;
    }

    /// <summary>Open the confirmation text of a single type of replenishing resin when brushing is exhausted. </summary>
    public static string EnableSupplementMessage(ResinKind kind, ResinKindSupport support)
        => support == ResinKindSupport.Replenish
            ? $"When brushing until the resin is exhausted, if the original essence is less than 40, it will continue to be replenished with {DisplayName(kind)} until it is used up. \nAre you sure to enable it?"
            : $"When brushing until the resin is exhausted, if the concentration and essence are insufficient, it will continue to be used {DisplayName(kind)} until it is used up. \nAre you sure to enable it?";

    /// <summary>The confirmation text for switching to depletion mode when replenishing resin has been enabled. </summary>
    public static string SwitchToExhaustMessage(IEnumerable<ResinKind> kinds)
        => $"Already turned on {string.Join('、', kinds.Select(DisplayName))}. Brushing until the resin is depleted will keep using them until it's gone. \nDo you want to continue using it?";

    /// <summary>Verify and format the summary according to the incoming task capabilities; return the corresponding prompt if it is invalid. </summary>
    /// <param name="usage">Resin settings. </param>
    /// <param name="capability">Current task capability, used to determine whether the setting is valid. </param>
    /// <returns>Unified summary or invalid prompt. </returns>
    public static string Summary(ResinUsage usage, ResinUsageCapability capability)
    {
        if (Problem(usage, capability) is { } problem)
            return problem;

        var kinds = ResinKinds.InOrder.Where(kind => usage.Mode == ResinUsageMode.PerType
            ? usage.Counts[kind] > 0 : usage.Allowed[kind]);
        var sequence = string.Join(" → ", kinds.Select(kind => usage.Mode == ResinUsageMode.PerType
            ? $"{ShortName(kind)} {usage.Counts[kind]}Second-rate" : ShortName(kind)));
        var summary = usage.Mode switch
        {
            ResinUsageMode.Exhaust => $"Brush until the resin is exhausted · {sequence}",
            ResinUsageMode.RunCount => $"Received award {usage.RunCount} times · {sequence}",
            _ => sequence
        };
        return usage.OriginalTier == OriginalResinTier.Default
            ? summary : $"{summary} · Original {TierDisplayName(usage.OriginalTier)}";
    }

    /// <summary>Invalid reason for forwarding capability verification. All prompts are generated by Validate. </summary>
    /// <param name="usage">Resin settings. </param>
    /// <param name="capability">Mission capabilities. </param>
    /// <returns>Invalid reason; null when valid. </returns>
    public static string? Problem(ResinUsage usage, ResinUsageCapability capability)
        => usage.Validate(capability);

    /// <summary>Formatted execution report, including progress, actual consumption and end reason, with a period at the end. </summary>
    /// <param name="report">Resin usage report. </param>
    /// <returns> can be followed by the report text after the end of the task. </returns>
    public static string Report(ResinUsageReport report)
    {
        string progress;
        if (report.Mode == ResinUsageMode.PerType && report.TargetCounts is { } targets)
        {
            // Each type of reward progress is designated to be displayed separately. The original elements also receive the number of times, not the consumption of points.
            progress = string.Join("、", ResinKinds.InOrder.Where(kind => targets[kind] > 0)
                .Select(kind => $"{ShortName(kind)} {report.Claims[kind]}/{targets[kind]}"));
        }
        else
        {
            progress = report.TargetCount is { } target
                ? $"Receive the award{report.ClaimCount}/{target}Second-rate" : $"Received prize {report.ClaimCount} times";
            var consumption = FormatConsumption(report);
            if (consumption.Length > 0)
                progress += $"（{consumption}）";
        }

        return progress + (report.StopReason switch
        {
            ResinStopReason.TargetReached => "。",
            ResinStopReason.ResinExhausted when report.Mode == ResinUsageMode.Exhaust => ", the resin has been used up.",
            ResinStopReason.ResinExhausted => ", insufficient resin, ended early.",
            ResinStopReason.NoUsableOption => ", no available resin options found, ended early.",
            _ => throw new ArgumentOutOfRangeException(nameof(report))
        });
    }

    /// <summary>Formatting consumption; when there is only consumption but no record of receiving prizes, it will be listed separately as a supplement. </summary>
    /// <param name="report">Resin Report. </param>
    /// <returns>General consumption is connected with commas, and supplementary parts are separated by commas. </returns>
    private static string FormatConsumption(ResinUsageReport report)
    {
        var direct = new List<string>();
        var replenished = new List<string>();
        foreach (var kind in ResinKinds.InOrder)
        {
            if (report.Consumed[kind] <= 0)
                continue;
            if (kind is ResinKind.Transient or ResinKind.Fragile && report.Claims[kind] == 0)
                replenished.Add($"Replenish{ShortName(kind)} {report.Consumed[kind]}indivual");
            else
                direct.Add($"{ShortName(kind)} {report.Consumed[kind]}");
        }
        var parts = new List<string>();
        if (direct.Count > 0)
            parts.Add(string.Join("、", direct));
        parts.AddRange(replenished);
        return string.Join("，", parts);
    }

    /// <summary>Get the full name of the resin. </summary>
    /// <param name="kind">Resin type. </param>
    /// <returns>Uniform full name. </returns>
    public static string DisplayName(ResinKind kind) => ShortName(kind) + "Resin";

    /// <summary>Get the resin abbreviation used in abstracts and reports. </summary>
    /// <param name="kind">Resin type. </param>
    /// <returns>Uniform abbreviation. </returns>
    public static string ShortName(ResinKind kind) => kind switch
    {
        ResinKind.Condensed => "concentrate",
        ResinKind.Original => "Original",
        ResinKind.Transient => "a moment",
        ResinKind.Fragile => "Fragile",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    /// <summary>Get the display name of the original stall. </summary>
    /// <param name="tier">Original gear. </param>
    /// <returns>Unify the gear names. </returns>
    public static string TierDisplayName(OriginalResinTier tier) => tier switch
    {
        OriginalResinTier.Default => "Default",
        OriginalResinTier.Prefer40 => "Priority 40",
        OriginalResinTier.Only20 => "Only use 20",
        _ => throw new ArgumentOutOfRangeException(nameof(tier))
    };

    /// <summary>Get the display name of the usage method. </summary>
    /// <param name="mode">How to use. </param>
    /// <returns>Unified method name. </returns>
    public static string ModeDisplayName(ResinUsageMode mode) => mode switch
    {
        ResinUsageMode.Exhaust => "Brush until the resin is exhausted",
        ResinUsageMode.RunCount => "Specified number of times to receive prizes",
        ResinUsageMode.PerType => "Specify separately by resin",
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };
}
