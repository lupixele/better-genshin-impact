using System;
using System.Collections.Generic;
using BetterGenshinImpact.Model;
using BetterGenshinImpact.Pulonia.Services;
using Newtonsoft.Json;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// Planned timing or shortcut key trigger configuration; only describes access and does not directly drive the game.
/// </summary>
public sealed class PuloniaTaskTrigger
{
    /// <summary>Stable trigger ID, configuration changes do not change the deduplication identity. </summary>
    [JsonProperty("id", Required = Required.Always)]
    public string Id { get; set; } = PuloniaId.NewTriggerId();
    /// <summary>The display text derived from the actual trigger configuration (the timing is described in Mandarin such as "every day at 04:00") is not written into the configuration as an editable name. </summary>
    [JsonIgnore]
    public string DisplayText => Kind == PuloniaTaskTriggerKind.Hotkey ? Hotkey : PuloniaCronDescriber.Describe(Cron);
    /// <summary> Is it enabled? New configuration will not start automatic tasks without confirmation. </summary>
    public bool Enabled { get; set; }
    /// <summary>Trigger the entrance. </summary>
    public PuloniaTaskTriggerKind Kind { get; set; }
    /// <summary>Five-segment Cron: minutes, hours, days, months, and days of the week; simple settings of the interface are also written into this unique expression. </summary>
    public string Cron { get; set; } = "0 4 * * *";
    /// <summary>The Genshin Impact server time zone used in the schedule uses UTC+8 by default. </summary>
    public PuloniaTaskServerTimeZone ServerTimeZone { get; set; } = PuloniaTaskServerTimeZone.UtcPlus8;
    /// <summary>The starting point of this activation or saving is also used as the configuration version; the schedule before the configuration takes effect will not be rerun. </summary>
    public DateTimeOffset ActivatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>Shortcut keys, reuse existing hotkey text format, support keyboard keys or mouse side keys. </summary>
    public string Hotkey { get; set; } = "Ctrl + Alt + F8";
    /// <summary>Reuse the software’s global registration/keyboard and mouse monitoring types. </summary>
    public HotKeyTypeEnum HotkeyType { get; set; } = HotKeyTypeEnum.GlobalRegister;
    /// <summary>Optional to edit the tree node ID; run the entire plan as empty, and the ancestor configuration will still take effect. </summary>
    public string? TargetTaskId { get; set; }
    // The original "account parameter information" (account_id) has been deleted: the running account is only determined by the planned running account settings and the current account of the instance, and cannot be overridden by triggers.
    /// The time window that can be started after <summary> expires, in minutes. </summary>
    public int WindowMinutes { get; set; } = 360;
    /// <summary>When the trigger moment is missed, whether to combine and make up for it within the range of allowed delayed start. </summary>
    public bool CatchUp { get; set; } = true;
    /// <summary>Behavior when the same plan is busy. </summary>
    public PuloniaTaskBusyPolicy BusyPolicy { get; set; }

    /// <summary>
    /// Execution instances of timed triggers (instance key list, overall design 6.4.2): When the point is reached, these instances will be checked and submitted locally, and the cursors will have their own state.json.
    /// Empty means it will only be executed on the main instance. Hotkey trigger must be empty: scheduled hotkeys are only registered and executed on the master instance.
    /// </summary>
    public List<string> Instances { get; set; } = [];

    /// <summary>
    /// Whether this instance is responsible for this timed trigger: only the main instance is responsible when the execution instance is empty, otherwise it is responsible when the execution instance contains this instance. Hotkey triggers always return false.
    /// </summary>
    /// <param name="instanceKey">The instance key of this instance</param>
    public bool IsScheduledOn(string instanceKey)
        => Kind == PuloniaTaskTriggerKind.Schedule
           && (Instances.Count == 0 ? instanceKey == PuloniaInstanceKey.Primary : Instances.Contains(instanceKey));

    /// <summary>Create an independent copy of the configuration that does not rely on JSON serialization. </summary>
    public PuloniaTaskTrigger Clone() => new()
    {
        Id = Id,
        Enabled = Enabled,
        Kind = Kind,
        Cron = Cron,
        ServerTimeZone = ServerTimeZone,
        ActivatedAtUtc = ActivatedAtUtc,
        Hotkey = Hotkey,
        HotkeyType = HotkeyType,
        TargetTaskId = TargetTaskId,
        WindowMinutes = WindowMinutes,
        CatchUp = CatchUp,
        BusyPolicy = BusyPolicy,
        Instances = [.. Instances]
    };
}

/// <summary>Trigger entry type. </summary>
public enum PuloniaTaskTriggerKind
{
    /// <summary>Regular schedule. </summary>
    Schedule,
    /// <summary>Global hotkeys or keyboard and mouse monitoring shortcut keys. </summary>
    Hotkey
}

/// <summary>The fixed time zone used by each Genshin Impact server. </summary>
public enum PuloniaTaskServerTimeZone
{
    /// <summary>American server, UTC-5. </summary>
    America = -5,
    /// <summary>European server, UTC+1. </summary>
    Europe = 1,
    /// <summary>Sky Island, World Tree, Asian servers and Hong Kong, Macao and Taiwan servers, UTC+8. </summary>
    UtcPlus8 = 8
}

/// <summary>Automatically triggered busy processing method. </summary>
public enum PuloniaTaskBusyPolicy
{
    /// <summary>If there are unfinished requests for the same plan, it will be skipped. Other plans will still be queued in series. </summary>
    Skip,
    /// <summary> Allows activity requests to be queued again without unbounded accumulation. </summary>
    QueueOnce,
    /// <summary>Requests to stop the current task. After confirming the exit, it will be executed first and inputs that have not been released will not be preempted. </summary>
    StopCurrent
}
