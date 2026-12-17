using System;
using BetterGenshinImpact.Pulonia.Models;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>
/// Route CD has unified text on the interface: status name, time format and account description; task tree mark, CD overview, run preview and setting form are shared.
/// </summary>
internal static class PuloniaCooldownText
{
    /// The Chinese name of the <summary> status. </summary>
    public static string State(PuloniaRouteCooldownState state) => state switch
    {
        PuloniaRouteCooldownState.CoolingDown => "in CD",
        PuloniaRouteCooldownState.Completed => "Completed (one-time)",
        PuloniaRouteCooldownState.Unmatched => "Refresh rule not recognized",
        PuloniaRouteCooldownState.NotChecked => "Don't check CD",
        _ => "Executable"
    };

    /// <summary>The absolute time displayed in the local time zone; when empty, "None" is displayed. </summary>
    public static string Time(DateTimeOffset? value) => value?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? "none";

    /// <summary>
    /// A short description of the remaining time until the next action: 24 hours to show the remaining time, further "tomorrow 04:00" or "10-30 04:00".
    /// </summary>
    /// <param name="next">Next execution time. </param>
    /// <param name="now">Current time. </param>
    public static string Remaining(DateTimeOffset next, DateTimeOffset now)
    {
        var remaining = next - now;
        if (remaining <= TimeSpan.FromMinutes(1))
            return "About to be executable";
        if (remaining < TimeSpan.FromHours(24))
            return remaining.TotalHours >= 1
                ? $"{(int)remaining.TotalHours} hours left" + (remaining.Minutes > 0 ? $"{remaining.Minutes} points" : string.Empty)
                : $"{remaining.Minutes} points left";
        var local = next.ToLocalTime();
        return local.Date == now.ToLocalTime().Date.AddDays(1) ? $"Tomorrow {local:HH:mm}" : $"{local:MM-dd HH:mm}";
    }

    /// <summary>
    /// The complete description that can be executed next time: within 24 hours is "5 hours and 12 minutes left (10-29 04:00)", and only the absolute time is displayed further to avoid appearing twice at the same time.
    /// </summary>
    /// <param name="next">Next execution time. </param>
    /// <param name="now">Current time. </param>
    public static string Next(DateTimeOffset next, DateTimeOffset now)
        => next - now < TimeSpan.FromHours(24)
            ? $"{Remaining(next, now)}（{next.ToLocalTime():MM-dd HH:mm}）"
            : Time(next);

    /// <summary>
    /// A description of the account to which the route CD is pressed, for example "CD pressed to account: S". Completed records are stored by account, and the interface always indicates which account is displayed.
    /// </summary>
    /// <param name="accountName">Account name. </param>
    public static string Account(string accountName) => "CD by account:" + accountName;
}
