using BetterGenshinImpact.Core.Config;
using System.Collections.Generic;

namespace BetterGenshinImpact.GameTask.Runtime;

/// <summary>
/// The only place where the Start parameter of the screenshot is constructed, shared by all Providers.
/// </summary>
public static class GameCaptureSettings
{
    public static Dictionary<string, object> From(AllConfig config)
    {
        return new Dictionary<string, object>
        {
            // WGC current limiting: 0 = not enabled; >0 = DWM minimum push frame interval (milliseconds)
            { "MinUpdateIntervalMs", config.WgcMinUpdateIntervalMs },
            // WGC V2 switch: CPU color conversion fallback (default GPU packaging)
            { "UseCpuConvert", config.WgcV2UseCpuConvert },
        };
    }
}
