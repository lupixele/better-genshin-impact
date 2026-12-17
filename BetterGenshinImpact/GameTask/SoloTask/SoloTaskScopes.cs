using System;

namespace BetterGenshinImpact.GameTask.SoloTask;

/// <summary>
/// A running entry where independent tasks can appear.
/// </summary>
[Flags]
public enum SoloTaskScopes
{
    /// <summary>
    /// Does not appear at any entrance.
    /// </summary>
    None = 0,

    /// <summary>
    /// Can be run independently by independent task pages, hotkeys and multiple instances.
    /// </summary>
    Standalone = 1,

    /// <summary>
    /// Appears in mission plans and dragons and can be scheduled to run.
    /// </summary>
    Plan = 2,

    /// <summary>
    /// Both entrances are available.
    /// </summary>
    All = Standalone | Plan
}
