using System;
using BetterGenshinImpact.Helpers;

namespace BetterGenshinImpact.Core.Script.Dependence;

public static class ServerTime
{
    /// <summary>
    /// Get server time zone offset
    /// </summary>
    /// <returns>
    /// Offset in milliseconds
    /// The value is available directly in JavaScript: `new Date(Date.now() + offset)`
    /// </returns>
    public static int GetServerTimeZoneOffset()
    {
        return (int)ServerTimeHelper.GetServerTimeOffset().TotalMilliseconds;
    }
}