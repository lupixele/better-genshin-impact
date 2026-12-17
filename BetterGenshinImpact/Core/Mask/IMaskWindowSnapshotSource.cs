using System;

namespace BetterGenshinImpact.Core.Mask;

/// <summary>
/// Reading interface on the rendering side of the mask window, only used by MaskWindowViewModel
/// </summary>
public interface IMaskWindowSnapshotSource<out T>
{
    /// <summary>
    /// Immutable snapshot, UI thread reads directly without locking
    /// </summary>
    T Current { get; }

    /// <summary>
    /// It can be triggered in any thread and only means "there is a new version", which can be merged by the subscriber. Only O(1) operations can be done in the callback
    /// </summary>
    event Action? Changed;
}
