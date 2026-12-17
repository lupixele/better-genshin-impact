using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Service;
using System.Threading;

namespace BetterGenshinImpact.GameTask.Macro;

/// <summary>
/// Strengthen holy relics with one click
/// </summary>
public class QuickEnhanceArtifactMacro
{
    /// <summary>
    /// Configure root. Static methods that have no creator can pass parameters and temporarily read the configuration root (see section 5 of task-context-removal.md)
    /// </summary>
    private static AllConfig Config => ConfigService.Config!;

    /// <summary>
    /// One-click enhanced hotkey entry. Whether the running environment exists is determined by the hotkey caller
    /// </summary>
    /// <param name="runtime">The running environment when the hotkey is triggered, the click coordinates are converted according to its capture area</param>
    public static void Done(GameRuntime runtime)
    {
        // SystemControl.ActivateWindow(TaskContext.Instance().GameHandle);

        var config = Config.MacroConfig;

        // Quickly put 1760x770
        runtime.GameRegion1080PPosClick(1760, 770);
        Thread.Sleep(100);
        // Enhanced 1760x1020
        runtime.GameRegion1080PPosClick(1760, 1020);
        Thread.Sleep(100 + config.EnhanceWaitDelay);
        // Detail menu 150x150
        runtime.GameRegion1080PPosClick(150, 150);
        Thread.Sleep(100);
        // Enhanced menu 150x220
        runtime.GameRegion1080PPosClick(150, 220);
        Thread.Sleep(100);
        // Moved back to QuickPut #30
        runtime.GameRegion1080PPosMove(1760, 770);
    }
}
