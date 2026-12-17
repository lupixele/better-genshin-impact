using System.Threading;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.Runtime;

namespace BetterGenshinImpact.GameTask.AutoTrackPath;

/// <summary>
/// The factory that transfers tasks is also a pluggable capability "transfer". All teleportation and large map operations are created through it first <see cref="ITpTask"/>:
/// The built-in implementation creates <see cref="TpTask"/> and plugins can return their own complete implementation.
/// </summary>
/// <remarks>
/// The returned instance only relies on the parameters passed in and does not rely on the factory instance: after the plug-in is deactivated, the instance that has been created can still be used until the end of the task (the plug-in assembly will not be unloaded).
/// Newly created instances will use the default implementation instead.
/// </remarks>
[Pluggable("teleport", "transmit", Description = "Large map transfer, as well as large map operations such as opening the large map, switching areas, moving and zooming the map.")]
public interface ITpTaskFactory
{
    /// <summary>
    /// Creates a transfer task bound to the specified runtime environment.
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation. </param>
    /// <param name="config">Configure root. </param>
    /// <param name="ct">Cancel token. </param>
    ITpTask Create(GameRuntime runtime, AllConfig config, CancellationToken ct);
}
