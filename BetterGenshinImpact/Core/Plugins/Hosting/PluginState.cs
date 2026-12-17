namespace BetterGenshinImpact.Core.Plugins.Hosting;

/// <summary>
/// Plug-in status, see Docs/design/plugin-system.md section 11.1.
/// </summary>
public enum PluginState
{
    /// <summary>
    /// Found, not enabled (may have been loaded).
    /// </summary>
    Disabled,

    /// <summary>
    /// Enabled, implementation has been handed over to the registry.
    /// </summary>
    Enabled,

    /// <summary>
    /// Deactivating, waiting for in-progress calls on this plug-in implementation to end.
    /// </summary>
    Disabling,

    /// <summary>
    /// Manifest or version check failed and will not be loaded.
    /// </summary>
    Incompatible,

    /// <summary>
    /// Loading and verification failed, or binary incompatibility occurred during runtime. You can try enabling again.
    /// </summary>
    LoadFailed,

    /// <summary>
    /// It is the same as the plug-in ID scanned first and will not be loaded.
    /// </summary>
    Duplicate,

    /// <summary>
    /// Uninstalled, the file will be deleted on next startup.
    /// </summary>
    Uninstalled,
}
