using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// Bounded five-segment Cron parser, supports wildcards, lists, ranges, and steps; does not accept Quartz seconds and L/W/#/?.
/// Use AND when restricting both day and day of the week, without implicitly migrating other Cron dialects.
/// Calculated only at a fixed UTC offset (no Genshin Impact server time zones have daylight saving time), so there are no missing or duplicate local times.
/// </summary>
public sealed class PuloniaCronExpression
{
    /// <summary> minute collection. </summary>
    private readonly int[] _minutes;
    /// <summary>Hour collection. </summary>
    private readonly int[] _hours;
    /// Collection of dates within the month <summary>. </summary>
    private readonly int[] _days;
    /// <summary>Month collection. </summary>
    private readonly int[] _months;
    /// <summary>Gather on week, 0 is Sunday. </summary>
    private readonly int[] _weekdays;

    /// <summary>Parse and fix each time field, errors will not be interpreted as default daily tasks. </summary>
    public PuloniaCronExpression(string expression)
    {
        var fields = expression.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length != 5 || expression.Length > 256)
            throw new FormatException("Cron must have five segments: minute, hour, day, month, week, for example, 0 4 * * *; the second segment is not supported." );
        _minutes = ParseField(fields[0], 0, 59);
        _hours = ParseField(fields[1], 0, 23);
        _days = ParseField(fields[2], 1, 31);
        _months = ParseField(fields[3], 1, 12);
        _weekdays = ParseField(fields[4], 0, 7).Select(value => value % 7).Distinct().Order().ToArray();
    }

    /// <summary>Finds the next occurrence strictly later than the given UTC moment, scanning up to eight calendar years. </summary>
    /// <param name="afterUtc">Starting point (exclusive). </param>
    /// <param name="utcOffset">The fixed UTC offset of the schedule's time zone. </param>
    public DateTimeOffset? Next(DateTimeOffset afterUtc, TimeSpan utcOffset)
    {
        var day = afterUtc.ToOffset(utcOffset).Date;
        for (var index = 0; index < 8 * 366 && day.Year < 9999; index++, day = day.AddDays(1))
        {
            if (!MatchesDay(day))
                continue;
            DateTimeOffset? earliest = null;
            foreach (var hour in _hours)
            foreach (var minute in _minutes)
            {
                var candidate = ToUtc(day.AddHours(hour).AddMinutes(minute), utcOffset);
                if (candidate > afterUtc && (earliest is null || candidate < earliest))
                    earliest = candidate;
            }
            if (earliest is not null)
                return earliest;
        }
        return null;
    }

    /// <summary>Find the last occurrence within the valid lookback window, merge omissions instead of making up minutes by minutes. </summary>
    /// <param name="nowUtc">Current time (inclusive). </param>
    /// <param name="lowerExclusive">Review lower limit (exclusive). </param>
    /// <param name="utcOffset">The fixed UTC offset of the schedule's time zone. </param>
    public DateTimeOffset? Latest(DateTimeOffset nowUtc, DateTimeOffset lowerExclusive, TimeSpan utcOffset)
    {
        var day = nowUtc.ToOffset(utcOffset).Date;
        var lastDay = lowerExclusive.ToOffset(utcOffset).Date.AddDays(-1);
        for (; day >= lastDay; day = day.AddDays(-1))
        {
            if (!MatchesDay(day))
                continue;
            DateTimeOffset? latest = null;
            foreach (var hour in _hours)
            foreach (var minute in _minutes)
            {
                var candidate = ToUtc(day.AddHours(hour).AddMinutes(minute), utcOffset);
                if (candidate <= nowUtc && candidate > lowerExclusive && (latest is null || candidate > latest))
                    latest = candidate;
            }
            if (latest is not null)
                return latest;
        }
        return null;
    }

    /// <summary>Convert local schedule time to UTC at a fixed offset; there are no missing or duplicate times at a fixed offset. </summary>
    /// <param name="local">Local time without time zone type. </param>
    /// <param name="utcOffset">Fixed UTC offset. </param>
    private static DateTimeOffset ToUtc(DateTime local, TimeSpan utcOffset)
        => new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), utcOffset).ToUniversalTime();

    /// <summary>Non-existent dates in the month will be skipped naturally, and day and week restrictions will take effect at the same time. </summary>
    private bool MatchesDay(DateTime day) => Array.BinarySearch(_months, day.Month) >= 0
        && Array.BinarySearch(_days, day.Day) >= 0 && Array.BinarySearch(_weekdays, (int)day.DayOfWeek) >= 0;

    /// <summary> Parses a strictly numeric field; rejects nulls, inverted ranges, zero steps, and special dialect symbols. </summary>
    private static int[] ParseField(string field, int min, int max)
    {
        var values = new SortedSet<int>();
        foreach (var item in field.Split(','))
        {
            var stepParts = item.Split('/');
            if (stepParts.Length > 2)
                throw new FormatException("Cron step format error." );
            var step = stepParts.Length == 2 ? Number(stepParts[1], 1, max - min + 1) : 1;
            var range = stepParts[0].Split('-');
            int from, to;
            if (stepParts[0] == "*")
            {
                from = min;
                to = max;
            }
            else if (range.Length == 2)
            {
                from = Number(range[0], min, max);
                to = Number(range[1], min, max);
            }
            else if (range.Length == 1)
            {
                from = Number(range[0], min, max);
                to = stepParts.Length == 2 ? max : from;
            }
            else
                throw new FormatException("Cron range malformed." );
            if (from > to)
                throw new FormatException("Cron ranges cannot be inverted." );
            for (var value = from; value <= to; value += step)
                values.Add(value);
        }
        return values.ToArray();
    }

    /// <summary> Parses bounded non-negative decimal numbers, does not accept name or culture formats. </summary>
    private static int Number(string value, int min, int max)
    {
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var result) || result < min || result > max)
            throw new FormatException($"The Cron field should be{min}—{max} 的数字；仅支持 * , - /，不支持 ? L W # 或名称。" );
        return result;
    }
}
