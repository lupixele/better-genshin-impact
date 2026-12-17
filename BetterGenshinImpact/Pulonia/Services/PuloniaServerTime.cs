using System;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Pulonia.Models;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// The server time used uniformly by Pulonia: the time zone offset of the general configuration is taken from <see cref="ServerTimeHelper"/>, and the time zone offset of the account is taken from the account's server time zone;
/// Game days switch at 4am server time. Route CD day and week boundaries are calculated using game days here.
/// </summary>
public static class PuloniaServerTime
{
    /// <summary>
    /// Game day switch time (hour of server time).
    /// </summary>
    public const int DayResetHour = 4;

    /// <summary>
    /// <see cref="ServerTimeHelper"/> Offset used when not yet initialized (unit test or early startup), consistent with fallback when configuration read fails, as UTC+8.
    /// </summary>
    private static readonly TimeSpan FallbackUtcOffset = TimeSpan.FromHours(8);

    /// <summary>
    /// Reads the currently configured server time zone offset.
    /// </summary>
    /// <returns>The offset of the server relative to UTC. </returns>
    public static TimeSpan GetUtcOffset()
    {
        try
        {
            return ServerTimeHelper.GetServerTimeOffset();
        }
        catch (InvalidOperationException)
        {
            // It is initialized only when the application is started; if it is not initialized, it will not be blocked from joining the queue and will be processed according to the default server time zone.
            return FallbackUtcOffset;
        }
    }

    /// <summary>
    /// Read the server time zone offset of the common configuration in minutes. When a new run is added to the queue, first click it to fill in the request. When the run starts, determine the running account and change it to the server time zone of the account;
    /// Runs without game nodes and without running accounts retain this value.
    /// </summary>
    /// <returns>The server’s offset in minutes from UTC. </returns>
    public static int GetUtcOffsetMinutes() => (int)Math.Round(GetUtcOffset().TotalMinutes);

    /// <summary>
    /// Minute offset of account server time zone: 480 for UtcPlus8, 60 for Europe, -300 for America. The day cut of the route CD is calculated based on the running account (or the account selected in the interface).
    /// </summary>
    /// <param name="serverTimeZone">The server time zone of the account. </param>
    /// <returns>The server’s offset in minutes from UTC. </returns>
    /// <exception cref="FormatException">Time zone is not a supported value. </exception>
    public static int GetUtcOffsetMinutes(PuloniaTaskServerTimeZone serverTimeZone)
        => (int)PuloniaTaskSchedule.GetUtcOffset(serverTimeZone).TotalMinutes;

    /// <summary>
    /// Map the universally configured server time zone offset to the account's server time zone: +8 is UTC+8 (Chinese server, Asian server, Hong Kong, Macao and Taiwan), +1 is European server, -5 is US server,
    /// Other offsets are treated as UTC+8. The default values ​​for migrating old accounts and new accounts share this mapping.
    /// </summary>
    /// <param name="utcOffset">Common configuration <c>OtherConfig.ServerTimeZoneOffset</c> value. </param>
    /// <returns>The server time zone of the account. </returns>
    public static PuloniaTaskServerTimeZone ToServerTimeZone(TimeSpan utcOffset) => (int)Math.Round(utcOffset.TotalMinutes) switch
    {
        8 * 60 => PuloniaTaskServerTimeZone.UtcPlus8,
        1 * 60 => PuloniaTaskServerTimeZone.Europe,
        -5 * 60 => PuloniaTaskServerTimeZone.America,
        _ => PuloniaTaskServerTimeZone.UtcPlus8
    };

    /// <summary>
    /// The default server time zone for new accounts: mapped according to the server time zone of the current general configuration; when the configuration has not been initialized, it is UTC+8.
    /// </summary>
    /// <returns>Default server time zone. </returns>
    public static PuloniaTaskServerTimeZone GetDefaultServerTimeZone() => ToServerTimeZone(GetUtcOffset());

    /// <summary>
    /// Calculate the game day to which a certain moment belongs: After converting to the server time zone, the day before the reset time still belongs to the previous day.
    /// </summary>
    /// <param name="instant">Moment in any time zone. </param>
    /// <param name="utcOffset">The offset of the server relative to UTC. </param>
    /// <param name="resetHour">The hour for game day switching, default is 4 am. </param>
    /// <returns>Game day date (excluding time, Kind is Unspecified). </returns>
    public static DateTime GetGameDate(DateTimeOffset instant, TimeSpan utcOffset, int resetHour = DayResetHour)
        => instant.ToOffset(utcOffset).AddHours(-resetHour).Date;
}
