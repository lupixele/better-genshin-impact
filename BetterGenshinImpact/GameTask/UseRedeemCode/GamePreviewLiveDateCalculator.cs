using System;

namespace BetterGenshinImpact.GameTask.UseRedeemCode;

public class GamePreviewLiveDateCalculator
{
    private static readonly DateTime StartDate = new DateTime(2025, 10, 10);
    private const int IntervalDays = 42;
    private const double ValidDays = 3.5;

    /// <summary>
    /// Calculate whether the current date is a lookahead date
    /// </summary>
    /// <returns>If it is a look-ahead date, return true; otherwise, return false. </returns>
    public static bool IsPreviewDate(DateTime date)
    {
        TimeSpan difference = date - StartDate;
        return difference.Days >= 0 && difference.Days % IntervalDays == 0;
    }
    
    public static void TestIsPreviewDate()
    {
         IsPreviewDate(new DateTime(2025, 11, 21));
    }
    
    public bool TestTodayIsPreviewDate()
    {
        return IsPreviewDate(DateTime.Today);
    }

    /// <summary>
    /// Calculate whether the current time is within 2.5 days from the lookahead date.
    /// </summary>
    /// <returns>If within the range, returns true; otherwise returns false. </returns>
    public static bool IsWithinPreviewRange(DateTime now)
    {
        TimeSpan difference = now.Date - StartDate;
        int daysSinceStart = difference.Days;

        if (daysSinceStart < 0)
        {
            return false;
        }

        int intervalCount = daysSinceStart / IntervalDays;
        DateTime lastPreviewDate = StartDate.AddDays(intervalCount * IntervalDays);
        TimeSpan timeSinceLastPreview = now - lastPreviewDate;

        return timeSinceLastPreview.TotalDays >= 0 && timeSinceLastPreview.TotalDays <= ValidDays;
    }
}