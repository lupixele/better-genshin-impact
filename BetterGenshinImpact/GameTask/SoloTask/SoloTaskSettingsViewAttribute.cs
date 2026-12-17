using System;

namespace BetterGenshinImpact.GameTask.SoloTask;

/// <summary>
/// Declares an exclusive setting interface for independent tasks. The task layer only records types and never creates interfaces.
/// </summary>
/// <param name="viewType">Set the view type, which must be a FrameworkElement with a public parameterless constructor. </param>
/// <param name="viewModelType">Set the VM type, which is created by the interface layer factory according to the current parameters. </param>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class SoloTaskSettingsViewAttribute(Type viewType, Type viewModelType) : Attribute
{
    /// <summary>
    /// Set the view type.
    /// </summary>
    public Type ViewType { get; } = viewType;

    /// <summary>
    /// Set the VM type.
    /// </summary>
    public Type ViewModelType { get; } = viewModelType;
}
