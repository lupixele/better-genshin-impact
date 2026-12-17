using System;

namespace BetterGenshinImpact.Core.Plugins;

/// <summary>
/// Declare a class as an implementation of a pluggable capability. The class must be non-abstract and implement only one pluggable capability interface.
/// The complete implementation identification is prefixed by the source by the main program: builtin.&lt;name&gt; in the main program, and &lt;plugin identification&gt;.&lt;name&gt; in the plug-in.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class PluggableImplAttribute(string name, string displayName) : Attribute
{
    /// <summary>
    /// Implementation name, lowercase snake_case, without prefix.
    /// </summary>
    public string Name { get; } = name;

    /// <summary>
    /// Select the name shown in the list.
    /// </summary>
    public string DisplayName { get; } = displayName;

    /// <summary>
    /// Description in the selection list, which can be empty.
    /// </summary>
    public string? Description { get; set; }

    /// <summary>
    /// Whether it is the default implementation. Only implementation settings in the main program are allowed, exactly one per pluggable capability; fallback to the selected implementation if it is unavailable.
    /// </summary>
    public bool IsDefault { get; set; }
}
