using System;

namespace BetterGenshinImpact.Core.Recognition.Ncnn;

/// <summary>
///     The ncnn runtime library or model product is unavailable: the file is missing, the version is out of date, or the session creation failed.
///     The message contains the path that can be directly investigated and the first failure reason, so that the settings page and startup verification can be displayed as they are.
/// </summary>
public sealed class NcnnUnavailableException(string message) : Exception(message);
