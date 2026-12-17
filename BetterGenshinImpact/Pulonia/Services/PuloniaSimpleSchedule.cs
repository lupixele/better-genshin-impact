using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary> Simple schedule repetition method. </summary>
public enum PuloniaSimpleRepeat
{
    /// <summary>Fixed time every day. </summary>
    Daily,
    /// <summary>Selected days per week, fixed time. </summary>
    Weekly,
    /// <summary>Fixed date and time every month. </summary>
    Monthly,
    /// <summary>Loop every fixed number of hours starting from the specified time. </summary>
    EveryHours
}

/// <summary>
/// Simple schedule for average users: "repeat how + when".
/// It is just a friendly representation of Cron, bidirectional conversion with Cron, and not persisted separately: the scheduler and storage still only recognize Cron;
/// When an existing trigger is turned on, recognized crons return to simple settings, while the rest remain in cron mode.
/// </summary>
public sealed class PuloniaSimpleSchedule
{
    /// <summary>The optional value of "every few hours" only provides values ​​that are divisible by 24 to ensure that the rhythm remains unchanged across days. </summary>
    public static IReadOnlyList<int> IntervalHourOptions { get; } = [1, 2, 3, 4, 6, 8, 12];

    /// <summary>Weeks are displayed in order of Monday first (Cron value, 0 is Sunday). </summary>
    public static IReadOnlyList<int> WeekdayDisplayOrder { get; } = [1, 2, 3, 4, 5, 6, 0];

    /// <summary>Repeat method. </summary>
    public PuloniaSimpleRepeat Repeat { get; set; }

    /// <summary>Hour of execution; "every few hours" is the starting hour. </summary>
    public int Hour { get; set; } = 4;

    /// <summary>The minute of execution. </summary>
    public int Minute { get; set; }

    /// <summary>A collection of days executed every week, 0 is Sunday. </summary>
    public HashSet<int> Weekdays { get; set; } = [1];

    /// <summary>The date of execution every month. Months without this date are skipped. </summary>
    public int MonthDay { get; set; } = 1;

    /// <summary> "Every few hours" interval. </summary>
    public int IntervalHours { get; set; } = 6;

    /// <summary>Converts to a five-segment cron used by the scheduler; throws <see cref="FormatException"/> when no day of the week is selected. </summary>
    public string ToCron()
    {
        var m = Minute.ToString(CultureInfo.InvariantCulture);
        var h = Hour.ToString(CultureInfo.InvariantCulture);
        switch (Repeat)
        {
            case PuloniaSimpleRepeat.Weekly:
                if (Weekdays.Count == 0)
                    throw new FormatException("Please select at least one day.");
                // Selecting all seven days is equivalent to each day, written more concisely *
                return Weekdays.Count >= 7 ? $"{m} {h} * * *" : $"{m} {h} * * {FormatWeekdays(Weekdays)}";
            case PuloniaSimpleRepeat.Monthly:
                return $"{m} {h} {MonthDay.ToString(CultureInfo.InvariantCulture)} * *";
            case PuloniaSimpleRepeat.EveryHours:
                if (IntervalHours <= 1)
                    return $"{m} * * * *";
                // The remainder of the starting hour is taken as the starting point of the step: N is divisible by 24, so the execution time is fixed every day
                var start = Hour % IntervalHours;
                var interval = IntervalHours.ToString(CultureInfo.InvariantCulture);
                return start == 0 ? $"{m} */{interval} * * *" : $"{m} {start.ToString(CultureInfo.InvariantCulture)}/{interval} * * *";
            default:
                return $"{m} {h} * * *";
        }
    }

    /// <summary>Describe the schedule in Mandarin, such as "04:00 every day" and "04:00 every Monday and Wednesday". </summary>
    public string Describe()
    {
        var time = $"{Hour:D2}:{Minute:D2}";
        return Repeat switch
        {
            PuloniaSimpleRepeat.Weekly when Weekdays.Count >= 7 => "every day" + time,
            PuloniaSimpleRepeat.Weekly => "Every" + DescribeWeekdays(Weekdays) + " " + time,
            PuloniaSimpleRepeat.Monthly => $"{MonthDay} day {time} every month",
            PuloniaSimpleRepeat.EveryHours => DescribeEveryHours(),
            _ => "every day" + time
        };
    }

    /// <summary>
    /// Try to recognize Cron as a simple schedule; only recognize the writing method that can make a lossless round trip:
    /// "Hour of minutes * * *", "Hour of minutes * * week list", "Hour of minutes day * *", "Minutes */N * * *" or "Minutes S/N * * *" (N is divisible by 24, S &lt; N).
    /// </summary>
    /// <param name="cron">Five-section Cron expression. </param>
    /// <param name="schedule">Recognition result. </param>
    public static bool TryParse(string? cron, [NotNullWhen(true)] out PuloniaSimpleSchedule? schedule)
    {
        schedule = null;
        if (string.IsNullOrWhiteSpace(cron))
            return false;
        var fields = cron.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        // The month must be unlimited and the minutes must be a single number
        if (fields.Length != 5 || fields[3] != "*" || !TryNumber(fields[0], 0, 59, out var minute))
            return false;

        // 1. Every few hours: hours are * / */N / S/N, date and week are not limited
        if (fields[2] == "*" && fields[4] == "*" && TryParseHourStep(fields[1], out var start, out var interval))
        {
            schedule = new PuloniaSimpleSchedule
            {
                Repeat = PuloniaSimpleRepeat.EveryHours, Hour = start, Minute = minute, IntervalHours = interval
            };
            return true;
        }

        // All other methods require a fixed single hour
        if (!TryNumber(fields[1], 0, 23, out var hour))
            return false;

        // 2. Fixed date of each month: no limit on the week
        if (fields[2] != "*")
        {
            if (fields[4] != "*" || !TryNumber(fields[2], 1, 31, out var day))
                return false;
            schedule = new PuloniaSimpleSchedule { Repeat = PuloniaSimpleRepeat.Monthly, Hour = hour, Minute = minute, MonthDay = day };
            return true;
        }

        // 3. Every day
        if (fields[4] == "*")
        {
            schedule = new PuloniaSimpleSchedule { Repeat = PuloniaSimpleRepeat.Daily, Hour = hour, Minute = minute };
            return true;
        }

        // 4. Selected days of the week; selecting all seven days is also considered as every day
        if (!TryParseWeekdays(fields[4], out var weekdays))
            return false;
        schedule = new PuloniaSimpleSchedule
        {
            Repeat = weekdays.Count >= 7 ? PuloniaSimpleRepeat.Daily : PuloniaSimpleRepeat.Weekly,
            Hour = hour, Minute = minute, Weekdays = weekdays
        };
        return true;
    }

    /// <summary>The name of the week, 0 is Sunday. </summary>
    public static string WeekdayName(int value) => value switch
    {
        1 => "Monday", 2 => "Tuesday", 3 => "Wednesday", 4 => "Thursday", 5 => "Friday", 6 => "Saturday", _ => "Sunday"
    };

    /// <summary>
    /// Describe the week set with Monday first: three consecutive days or more are combined into "Monday to Friday", and the rest are separated by commas.
    /// </summary>
    /// <param name="weekdays">Gather on week, 0 is Sunday. </param>
    public static string DescribeWeekdays(IReadOnlyCollection<int> weekdays)
    {
        var ordered = WeekdayDisplayOrder.Where(weekdays.Contains).ToList();
        var parts = new List<string>();
        for (var i = 0; i < ordered.Count;)
        {
            // Find consecutive segments in Monday first order
            var j = i;
            while (j + 1 < ordered.Count && DisplayIndex(ordered[j + 1]) == DisplayIndex(ordered[j]) + 1)
                j++;
            if (j - i >= 2)
                parts.Add(WeekdayName(ordered[i]) + "to" + WeekdayName(ordered[j]));
            else
                for (var k = i; k <= j; k++)
                    parts.Add(WeekdayName(ordered[k]));
            i = j + 1;
        }
        return string.Join("、", parts);
    }

    /// <summary>Describe "every few hours": List all times when there are not many times in a day. </summary>
    private string DescribeEveryHours()
    {
        if (IntervalHours <= 1)
            return Minute == 0 ? "every hour on the hour" : $"{Minute:D2} minutes per hour";
        var start = Hour % IntervalHours;
        var count = 24 / IntervalHours;
        if (count > 6)
            return $"Every {IntervalHours} hour (from {start:D2}:{Minute:D2})";
        var times = Enumerable.Range(0, count).Select(index => $"{start + index * IntervalHours:D2}:{Minute:D2}");
        return $"Every {IntervalHours} hour ({string.Join('、', times)})";
    }

    /// <summary>The position of the week in the Monday priority order. </summary>
    private static int DisplayIndex(int weekday) => weekday == 0 ? 6 : weekday - 1;

    /// <summary>Output the days of the week in Cron numerical order, and write the range for three consecutive days or more, such as 1-5. </summary>
    private static string FormatWeekdays(IEnumerable<int> weekdays)
    {
        var ordered = weekdays.Select(value => value % 7).Distinct().Order().ToList();
        var parts = new List<string>();
        for (var i = 0; i < ordered.Count;)
        {
            var j = i;
            while (j + 1 < ordered.Count && ordered[j + 1] == ordered[j] + 1)
                j++;
            if (j - i >= 2)
                parts.Add($"{ordered[i]}-{ordered[j]}");
            else
                for (var k = i; k <= j; k++)
                    parts.Add(ordered[k].ToString(CultureInfo.InvariantCulture));
            i = j + 1;
        }
        return string.Join(",", parts);
    }

    /// <summary>Identifies hourly steps: * considered every 1 hour, */N starting from point 0, S/N starting from point S (requires S &lt; N). </summary>
    private static bool TryParseHourStep(string field, out int start, out int interval)
    {
        start = 0;
        interval = 1;
        if (field == "*")
            return true;
        var parts = field.Split('/');
        if (parts.Length != 2 || !TryNumber(parts[1], 1, 24, out interval) || !IntervalHourOptions.Contains(interval))
            return false;
        if (parts[0] == "*")
            return true;
        return TryNumber(parts[0], 0, 23, out start) && start < interval;
    }

    /// <summary>Identifies a list of days of the week consisting only of numbers and ranges (0-7, where 7 is equivalent to Sunday). </summary>
    private static bool TryParseWeekdays(string field, out HashSet<int> weekdays)
    {
        weekdays = [];
        foreach (var item in field.Split(','))
        {
            var range = item.Split('-');
            if (range.Length == 1 && TryNumber(range[0], 0, 7, out var single))
                weekdays.Add(single % 7);
            else if (range.Length == 2 && TryNumber(range[0], 0, 7, out var from) && TryNumber(range[1], 0, 7, out var to) && from <= to)
                for (var value = from; value <= to; value++)
                    weekdays.Add(value % 7);
            else
                return false;
        }
        return weekdays.Count > 0;
    }

    /// <summary> Parses a bounded non-negative decimal integer. </summary>
    private static bool TryNumber(string value, int min, int max, out int result)
        => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out result) && result >= min && result <= max;
}
