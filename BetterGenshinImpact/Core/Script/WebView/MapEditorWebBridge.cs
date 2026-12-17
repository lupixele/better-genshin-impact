using System.Runtime.InteropServices;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.AutoPathing;
using BetterGenshinImpact.GameTask.AutoPathing.Model;
using BetterGenshinImpact.Service;
using Serilog.Core;

namespace BetterGenshinImpact.Core.Script.WebView;

/// <summary>
/// Bridge class provided for WebView
/// For calling C# methods
/// </summary>
[ClassInterface(ClassInterfaceType.AutoDual)]
[ComVisible(true)]
public class MapEditorWebBridge
{
    /// <summary>
    /// Configure root. The life cycle of the editor window is independent of the running environment. The bridge object only holds the configuration; the running environment is obtained from TaskRunner during trial run.
    /// </summary>
    private readonly AllConfig _config;

    /// <summary>
    /// Create a bridge object for the map editor
    /// </summary>
    /// <param name="config">Configure root </param>
    public MapEditorWebBridge(AllConfig config)
    {
        _config = config;
    }

    public void ChangeMapName(string mapName)
    {
        _config.DevConfig.RecordMapName = mapName;
    }

    public async Task RunPathing(string json)
    {
        // Trial run pathfinding: TaskRunner binds the running environment and hands it over to this pathfinding
        await new TaskRunner().RunThreadAsync(async (runtime, ct) =>
        {
            runtime.Window.Activate();
            var task = PathingTask.BuildFromJson(json);
            var pathExecutor = new PathExecutor(runtime, _config, ct);
            pathExecutor.PartyConfig = new PathingPartyConfig { AutoFightEnabled = false };
            // The editor test run only waits for the pathfinding results and retains the original preview behavior.
            _ = await pathExecutor.Pathing(task);
        });
    }
}
