using System;

namespace BetterGenshinImpact.Core.Plugins;

/// <summary>
/// Declare the interface as pluggable. Only used in the main program, plug-ins cannot add pluggable capabilities.
/// When starting, the main program scans interfaces with this feature: register the interface as a proxy in the service container, and list a row in the "Function Selection" of the plug-in page.
/// Interface rules are found in Docs/design/plugin-system.md section 7.5.
/// </summary>
[AttributeUsage(AttributeTargets.Interface, Inherited = false)]
public sealed class PluggableAttribute(string id, string displayName) : Attribute
{
    /// <summary>
    /// Pluggable capability identifier, lowercase snake_case, such as ocr.
    /// </summary>
    public string Id { get; } = id;

    /// <summary>
    /// The name displayed in the "Feature Selection" of the plug-in page.
    /// </summary>
    public string DisplayName { get; } = displayName;

    /// <summary>
    /// Description to display below the name, optionally empty.
    /// </summary>
    public string? Description { get; set; }
}
