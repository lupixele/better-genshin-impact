using System;

namespace BetterGenshinImpact.GameTask.SoloTask;

/// <summary>
/// Declare a discoverable independent task. The registry is scanned at startup for classes with this attribute.
/// </summary>
/// <param name="id">Stable identifier, lowercase snake_case, will not be changed after release. </param>
/// <param name="displayName">The user-facing display name. </param>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class SoloTaskInfoAttribute(string id, string displayName) : Attribute
{
    /// <summary>
    /// Stable identification, independent task pages, multiple instances, and task plans all use it to reference tasks.
    /// </summary>
    public string Id { get; } = id;

    /// <summary>
    /// User-facing display name.
    /// </summary>
    public string DisplayName { get; } = displayName;

    /// <summary>
    /// Instructions for use.
    /// </summary>
    public string Description { get; init; } = string.Empty;

    /// <summary>
    /// The group name in the menu, the tasks of the same group are arranged together.
    /// </summary>
    public string Group { get; init; } = string.Empty;

    /// <summary>
    /// The menu is sorted with the smallest value first. It is agreed to group by hundred: daily rewards 1xx, resin and combat 2xx, collection and life 3xx, tools 4xx, mini games 5xx, and debugging 6xx.
    /// </summary>
    public int Order { get; init; }

    /// <summary>
    /// The running entrance where tasks can appear. Both entrances are available by default.
    /// </summary>
    public SoloTaskScopes Scopes { get; init; } = SoloTaskScopes.All;

    /// <summary>
    /// Whether to wait to enter the main interface when starting the screenshot maker.
    /// </summary>
    public bool WaitForMainUi { get; init; } = true;

    /// <summary>
    /// If it is greater than 0, it means that it will be added by default when creating a new dragon configuration, and it will be sorted by this value.
    /// </summary>
    public int OneDragonOrder { get; init; }
}
