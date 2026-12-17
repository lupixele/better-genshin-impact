using System;
using BetterGenshinImpact.Pulonia.Models;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// A pure function entry point for cron schedule calculation and triggering configuration verification, without relying on pages, timers or WPF input types.
/// Hotkey key combinations are verified by <see cref="PuloniaTaskHotkeyValidator"/> on the side of the hotkey entry.
/// </summary>
public static class PuloniaTaskSchedule
{
    /// <summary>Strictly check the public fields and the configuration actually used by the current entrance. </summary>
    public static void Validate(PuloniaTaskTrigger trigger)
    {
        PuloniaTaskValidator.ValidateId(trigger.Id, "trigger/id");
        if (!Enum.IsDefined(trigger.Kind) || !Enum.IsDefined(trigger.BusyPolicy)
            || trigger.WindowMinutes is < 1 or > 10080)
            throw new FormatException("Invalid trigger type or allowed delayed start time.");
        if (trigger.TargetTaskId is not null)
            PuloniaTaskValidator.ValidateId(trigger.TargetTaskId, "trigger/target_task_id");
        if (trigger.Kind == PuloniaTaskTriggerKind.Hotkey)
        {
            // Plan verification only confirms that the hotkey configuration exists; whether the key can be registered is checked by the editor before saving and before host registration. If it fails, it will prompt on the interface.
            if (!Enum.IsDefined(trigger.HotkeyType) || string.IsNullOrWhiteSpace(trigger.Hotkey))
                throw new FormatException("Please select a valid hotkey type and set the shortcut key.");
            return;
        }

        var utcOffset = GetUtcOffset(trigger.ServerTimeZone);
        var cron = new PuloniaCronExpression(trigger.Cron);
        if (cron.Next(trigger.ActivatedAtUtc.AddTicks(-1), utcOffset) is null)
            throw new FormatException("This cron has no expiry date for the next eight years.");
    }

    /// <summary>Computes the next execution strictly later than the specified UTC time. </summary>
    public static DateTimeOffset? Next(PuloniaTaskTrigger trigger, DateTimeOffset afterUtc)
    {
        if (trigger.Kind == PuloniaTaskTriggerKind.Hotkey)
            return null;
        return new PuloniaCronExpression(trigger.Cron).Next(afterUtc,
            GetUtcOffset(trigger.ServerTimeZone));
    }

    /// <summary>Only returns the most recent missed task that can still be delayed in startup, and cannot expand all tasks missed after being shut down for many days. </summary>
    public static DateTimeOffset? Latest(PuloniaTaskTrigger trigger, DateTimeOffset now, DateTimeOffset lowerExclusive)
    {
        if (trigger.Kind == PuloniaTaskTriggerKind.Hotkey)
            return null;
        var floor = now.AddMinutes(-trigger.WindowMinutes);
        if (lowerExclusive < floor)
            lowerExclusive = floor;
        return new PuloniaCronExpression(trigger.Cron).Latest(now, lowerExclusive,
            GetUtcOffset(trigger.ServerTimeZone));
    }

    /// <summary>Get the fixed UTC offset of the Genshin Impact server time zone supported by the trigger (the enumeration value is the number of hours), and reject undefined values. </summary>
    public static TimeSpan GetUtcOffset(PuloniaTaskServerTimeZone serverTimeZone)
    {
        if (!Enum.IsDefined(serverTimeZone))
            throw new FormatException("Please select a supported Genshin Impact server time zone.");
        return TimeSpan.FromHours((int)serverTimeZone);
    }
}
