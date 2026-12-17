using System;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// The notification page rereads the event parameters of the specified running status.
/// </summary>
public sealed class PuloniaTaskRunChangedEventArgs : EventArgs
{
    /// <summary>
    /// The run ID whose status changed.
    /// </summary>
    public string RunId { get; }

    /// <summary>
    /// Establish operating status change notifications.
    /// </summary>
    public PuloniaTaskRunChangedEventArgs(string runId)
    {
        RunId = runId;
    }
}
