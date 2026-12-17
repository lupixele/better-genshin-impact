using System.Globalization;

namespace BetterGenshinImpact.Helpers;

/// <summary>
/// Format the byte count into human-readable text, such as 0 B, 512 KB, 23.4 MB, 1.9 GB
/// </summary>
public static class ByteSizeFormatter
{
    /// <summary>
    /// units used in sequence
    /// </summary>
    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB"];

    /// <summary>
    /// Number of formatted bytes: If less than 100, keep one decimal place, otherwise round up
    /// </summary>
    public static string Format(long bytes)
    {
        if (bytes < 1024)
        {
            return $"{bytes} B";
        }

        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        var format = value < 100 ? "0.#" : "0";
        return $"{value.ToString(format, CultureInfo.InvariantCulture)} {Units[unit]}";
    }
}
