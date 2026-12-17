using System;
using System.Collections.Generic;
using System.Linq;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// Translate five Cron paragraphs into Mandarin descriptions for use in card summaries, execution previews, and "meaning" prompts below the Cron input box.
/// If it can be identified as a simple schedule, give a concise explanation; the rest will be explained item by field. It is only used for display and does not participate in scheduling.
/// </summary>
public static class PuloniaCronDescriber
{
    /// <summary>Description Cron; when the expression is invalid, it is returned unchanged without throwing an exception. </summary>
    /// <param name="cron">Five-section Cron expression. </param>
    public static string Describe(string? cron)
    {
        var expression = cron?.Trim() ?? "";
        try
        {
            // Complete verification first to avoid giving seemingly reasonable descriptions of illegal expressions
            _ = new PuloniaCronExpression(expression);
        }
        catch (FormatException)
        {
            return expression;
        }

        if (PuloniaSimpleSchedule.TryParse(expression, out var simple))
            return simple.Describe();

        var fields = expression.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var date = DescribeDate(fields[2], fields[3], fields[4]);
        var time = DescribeTime(fields[0], fields[1]);
        // "Every day every 30 minutes" is read repeatedly, and the date is omitted when there is no limit on the date and the time itself begins with "every"
        return date == "every day" && time.StartsWith('每') ? time : date + " " + time;
    }

    /// <summary>Describe the date part: month, day and week; no time limit is "every day". </summary>
    private static string DescribeDate(string day, string month, string weekday)
    {
        var parts = new List<string>();
        if (month != "*")
            parts.Add("each year" + DescribeField(month, "moon", "months"));
        if (day != "*")
            parts.Add((month == "*" ? "per month" : "") + DescribeField(day, "day", "sky"));
        if (weekday != "*")
            parts.Add((day != "*" ? "And for" : "Every") + DescribeWeekdayField(weekday));
        return parts.Count == 0 ? "every day" : string.Join(" ", parts);
    }

    /// <summary>Describes the time part; minutes and hours are just lists of numbers, and when there are not many combinations, the time is listed directly. </summary>
    private static string DescribeTime(string minute, string hour)
    {
        if (TryPlainList(minute, out var minutes) && TryPlainList(hour, out var hours) && minutes.Count * hours.Count <= 6)
            return string.Join("、", hours.SelectMany(h => minutes.Select(m => $"{h:D2}:{m:D2}")));
        // No hour limit: just say the minute rhythm, such as "every minute" or "every 30 minutes"
        if (hour == "*" && minute == "*")
            return "per minute";
        if (hour == "*" && minute.StartsWith("*/", StringComparison.Ordinal) && !minute.Contains(','))
            return $"Every{minute[2..]}minute";
        var hourText = hour == "*" ? "per hour" : DescribeField(hour, "point", "Hour");
        var minuteText = minute == "*" ? "per minute" : TryPlainList(minute, out _) ? "No." + DescribeField(minute, "point", "minute") : DescribeField(minute, "point", "minute");
        return hourText + "，" + minuteText;
    }

    /// <summary>Describes the day of the week field, and the number is converted into a name such as "Monday". </summary>
    private static string DescribeWeekdayField(string field)
    {
        var parts = field.Split(',').Select(item =>
        {
            var step = item.Split('/');
            var range = step[0].Split('-');
            var text = step[0] == "*" ? "week"
                : range.Length == 2 ? Name(range[0]) + "to" + Name(range[1])
                : Name(range[0]);
            return step.Length == 2 ? $"{text}(Every{step[1]}sky)" : text;
        });
        return string.Join("、", parts);

        static string Name(string value) => PuloniaSimpleSchedule.WeekdayName(int.Parse(value) % 7);
    }

    /// <summary>
    /// General field description: */N is "every N units", a-b is the range, a/N is "every N units from a", and the list is connected with a comma.
    /// </summary>
    /// <param name="field">Cron field that has passed verification. </param>
    /// <param name="suffix">Numeric suffix, such as "point" and "day". </param>
    /// <param name="unit">Interval unit, such as "hour" and "day". </param>
    private static string DescribeField(string field, string suffix, string unit)
    {
        var parts = field.Split(',').Select(item =>
        {
            var step = item.Split('/');
            var range = step[0].Split('-');
            var baseText = step[0] == "*" ? ""
                : range.Length == 2 ? $"{range[0]}—{range[1]}{suffix}"
                : $"{range[0]}{suffix}";
            if (step.Length == 1)
                return baseText;
            return step[0] == "*" ? $"Every{step[1]} {unit}"
                : range.Length == 2 ? $"{baseText}Every{step[1]} {unit}"
                : $"from{baseText}Starting from every{step[1]} {unit}";
        });
        return string.Join("、", parts);
    }

    /// <summary> Determines whether the field consists only of comma-separated numbers. </summary>
    private static bool TryPlainList(string field, out List<int> values)
    {
        values = [];
        foreach (var item in field.Split(','))
        {
            if (!int.TryParse(item, out var value) || item.Any(c => !char.IsAsciiDigit(c)))
                return false;
            values.Add(value);
        }
        values.Sort();
        return true;
    }
}
