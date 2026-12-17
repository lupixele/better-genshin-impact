using System;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// Account preparation or verification failed: No business was executed on the wrong account. The entire run must be pending and cannot be continued or retried as a normal node failure.
/// Local execution of the master instance is shared with remote execution of the child instance; the child instance reports it as AccountFailed.
/// </summary>
/// <param name="message">User-facing failure reasons. </param>
/// <param name="inner">Original exception. </param>
internal sealed class PuloniaGenshinAccountException(string message, Exception inner) : Exception(message, inner);
