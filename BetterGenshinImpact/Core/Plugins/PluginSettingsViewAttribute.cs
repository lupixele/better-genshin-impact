using System;

namespace BetterGenshinImpact.Core.Plugins;

/// <summary>
/// Declare the class as the plug-in's setting interface VM and specify the corresponding view. Maximum of one per plugin.
/// The plug-in page displays the "Settings" button for the plug-in. Each click creates a new VM with the plug-in service container (the constructor can be injected <see cref="IPluginContext"/>),
/// Displayed in a pop-up window; the view is created with a parameterless constructor, and the DataContext is VM. After the window is closed, the VM that implements IDisposable will be released.
/// </summary>
/// <remarks>
/// The view can only use its own merged resource dictionary and application-level resources (WPF-UI themes, etc.), and cannot rely on the resources of the plug-in page.
/// Local styles inherit WPF-UI default styles through BasedOn.
/// </remarks>
/// <param name="viewType">View type, must be derived from FrameworkElement and have a no-argument constructor. </param>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class PluginSettingsViewAttribute(Type viewType) : Attribute
{
    /// <summary>
    /// View type.
    /// </summary>
    public Type ViewType { get; } = viewType;
}
