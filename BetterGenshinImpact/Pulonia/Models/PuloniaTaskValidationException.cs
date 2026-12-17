using System;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// Contains verification errors of the original plan or node location for interface positioning and display.
/// </summary>
public sealed class PuloniaTaskValidationException : Exception
{
    /// <summary>
    /// Errored plan, node, or parameter path.
    /// </summary>
    public string Location { get; }

    /// <summary>
    /// Creates localizable validation errors.
    /// </summary>
    public PuloniaTaskValidationException(string location, string message, Exception? innerException = null)
        : base($"{location}：{message}", innerException)
    {
        Location = location;
    }
}
