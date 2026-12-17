using System;

namespace BetterGenshinImpact.Core.Plugins.Pluggables;

// Read-only data provided externally by the pluggable mechanism: description, selection status, and event parameters.

/// <summary>
/// A description of a pluggable capability, derived from <see cref="PluggableAttribute"/> on the interface.
/// </summary>
/// <param name="Id">Pluggable capability identifier, such as ocr. </param>
/// <param name="DisplayName">Display name. </param>
/// <param name="Description"> Description, can be empty. </param>
/// <param name="ContractType">Pluggable capability interface. </param>
public sealed record PluggableDescriptor(string Id, string DisplayName, string? Description, Type ContractType);

/// <summary>
/// A description of an implementation, from <see cref="PluggableImplAttribute"/> on the implementation class.
/// </summary>
/// <param name="Id">Complete implementation identification, such as builtin.ppocr_v6, ppocr_v5.model. </param>
/// The identifier of the pluggable capability that <param name="PluggableId"> belongs to. </param>
/// <param name="DisplayName">Display name. </param>
/// <param name="Description"> Description, can be empty. </param>
/// <param name="ImplementationType">Implementation class. </param>
/// Whether <param name="IsDefault"> is the default implementation. </param>
/// <param name="PluginId">The identification of the source plug-in, the built-in implementation is null. </param>
/// <param name="PluginName">The name of the source plug-in, the built-in implementation is null. </param>
public sealed record PluggableImplDescriptor(
    string Id,
    string PluggableId,
    string DisplayName,
    string? Description,
    Type ImplementationType,
    bool IsDefault,
    string? PluginId,
    string? PluginName)
{
    /// <summary>
    /// Whether it is a built-in implementation in the main program.
    /// </summary>
    public bool IsBuiltin => PluginId is null;

    /// <summary>
    /// A service container that parses construction parameters when creating an instance. The built-in implementation is null, indicating that the service container of the main program is used.
    /// </summary>
    internal IServiceProvider? Services { get; init; }
}

/// <summary>
/// The current selection status of a pluggable capability for interface display.
/// </summary>
/// <param name="Pluggable">Pluggable capability. </param>
/// <param name="SavedImplementationId">The implementation identifier saved in the configuration. If not saved, it will be null. </param>
/// <param name="Saved">The description of the saved implementation if it is currently registered, otherwise null (e.g. the source plugin is not enabled). </param>
/// <param name="Effective">A practical implementation. </param>
/// <param name="IsFallback">The saved implementation is not available, the default implementation is being used. </param>
/// <param name="SavedFailed">The saved implementation has been registered, but instance creation failed. </param>
public sealed record PluggableSelectionState(
    PluggableDescriptor Pluggable,
    string? SavedImplementationId,
    PluggableImplDescriptor? Saved,
    PluggableImplDescriptor Effective,
    bool IsFallback,
    bool SavedFailed);

/// <summary>
/// Implementation additions and removals of pluggable capabilities, selection changes, or instance rebuilds.
/// </summary>
/// <param name="pluggableId">Changed pluggability flag. </param>
public sealed class PluggableChangedEventArgs(string pluggableId) : EventArgs
{
    /// <summary>
    /// Changed pluggability flag.
    /// </summary>
    public string PluggableId { get; } = pluggableId;
}

/// <summary>
/// The plug-in implementation is binary incompatible when loading or calling (the main program member used by the plug-in no longer exists).
/// </summary>
/// <param name="pluginId">Plug-in ID. </param>
/// <param name="exception">Original exception. </param>
public sealed class PluggableIncompatibleEventArgs(string pluginId, Exception exception) : EventArgs
{
    /// <summary>
    /// Plugin ID.
    /// </summary>
    public string PluginId { get; } = pluginId;

    /// <summary>
    /// Original exception.
    /// </summary>
    public Exception Exception { get; } = exception;
}
