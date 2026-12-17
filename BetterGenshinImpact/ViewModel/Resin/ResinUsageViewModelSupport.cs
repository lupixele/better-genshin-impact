using System;
using System.Windows;
using BetterGenshinImpact.GameTask.AutoBoss;
using BetterGenshinImpact.GameTask.AutoDomain;
using BetterGenshinImpact.GameTask.AutoLeyLineOutcrop;
using BetterGenshinImpact.GameTask.AutoStygianOnslaught;
using BetterGenshinImpact.GameTask.Common.Resin;
using BetterGenshinImpact.GameTask.ResinPlan;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.ViewModel.SoloTaskSettings;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.Resin;

/// <summary>The resin interface reads public rules for parameter snapshots and parsing task capabilities without rewriting the input JSON. </summary>
public static class ResinUsageViewModelSupport
{
    /// Use an independent default copy when <summary> is missing, null or incorrectly formatted; invalid business values ​​in legal structures are retained for editor prompts. </summary>
    public static ResinUsage Read(JToken? value, ResinUsageCapability capability)
    {
        if (value is not JObject) return capability.Defaults;
        try { return SoloTaskJson.Deserialize<ResinUsage>(value.ToString(Newtonsoft.Json.Formatting.None)); }
        catch (System.Text.Json.JsonException) { return capability.Defaults; }
    }

    /// <summary>Return the task name and the same capability statement based on the independent task ID or Pulonia task type. </summary>
    public static (string Name, ResinUsageCapability Capability)? GetTask(string? taskType)
        => taskType switch
        {
            "auto_domain" or "solo.auto_domain" => ("Auto Domain", AutoDomainTask.ResinCapability),
            "auto_stygian_onslaught" or "solo.auto_stygian_onslaught" => ("Auto Stygian Onslaught", AutoStygianOnslaughtTask.ResinCapability),
            "auto_boss" or "solo.auto_boss" => ("Auto Boss Hunt", AutoBossTask.ResinCapability),
            "auto_ley_line_outcrop" or "solo.auto_ley_line_outcrop" => ("Auto Ley Line Blossom", AutoLeyLineOutcropTask.ResinCapability),
            // The leader in the physical strength plan only uses the original essence, and does not provide temporary or fragile supplements.
            ResinPlanSubTaskSpec.BossResinTaskKey => ("Auto Boss Hunt", ResinPlanBudget.BossCapability),
            _ => null
        };

    /// <summary>The static Schema field factory has no DI, allowing explicit injection, otherwise it will only obtain services in the real application; isolated containers and off-screen testing do not start the App. </summary>
    public static IResinSettingsDialogs? ResolveDialogs(IResinSettingsDialogs? dialogs)
    {
        if (dialogs is not null || Application.Current is not App) return dialogs;
        try { return App.GetService<IResinSettingsDialogs>(); }
        catch (InvalidOperationException) { return null; }
    }
}
