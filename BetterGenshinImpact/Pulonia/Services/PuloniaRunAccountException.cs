using System;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// The running account cannot be determined when the run starts (the current account of this instance is not determined, the current account when continuing the run is different from the original run, etc.):
/// Without touching the game, the entire run is pending and the message is displayed to the user as it is.
/// </summary>
/// <param name="message">User-oriented reasons and processing tips. </param>
internal sealed class PuloniaRunAccountException(string message) : Exception(message);
