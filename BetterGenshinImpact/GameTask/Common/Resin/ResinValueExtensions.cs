namespace BetterGenshinImpact.GameTask.Common.Resin;

/// <summary>Copy method of resin value object; C# prohibits record from declaring a member named Clone, so use extension methods. </summary>
public static class ResinValueExtensions
{
    /// <summary>Copies four types of values; when T is a value type, the copies are completely independent, and values ​​of reference types still share their references. </summary>
    /// <typeparam name="T">The value type corresponding to each type of resin. </typeparam>
    /// <param name="values">The value object to be copied. </param>
    /// <returns>New four-category value container. </returns>
    public static ResinKindValues<T> Clone<T>(this ResinKindValues<T> values) => values with { };

    /// <summary>Deep copy of resin settings and Allowed, Counts for configuration, parameters and editing drafts to be held independently. </summary>
    /// <param name="usage">Settings to copy. </param>
    /// <returns>New setting for independent nested values. </returns>
    public static ResinUsage Clone(this ResinUsage usage) => usage with
    {
        Allowed = usage.Allowed.Clone(),
        Counts = usage.Counts.Clone()
    };
}
