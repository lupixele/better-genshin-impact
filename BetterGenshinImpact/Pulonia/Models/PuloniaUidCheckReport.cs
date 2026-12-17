using System;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// The result of a UID comparison in this instance: read the UID in the game when running following the current account, and compare it with the current account of the instance.
/// It is only saved in memory for the title bar account logo and inconsistency prompts, and is not written to any file.
/// </summary>
/// <param name="AccountId">The instance’s current account ID at the time of comparison</param>
/// <param name="Result">Comparison results: consistent, inconsistent or not compared</param>
/// <param name="ObservedUid">The complete UID read in the game when inconsistent; other results are null</param>
/// <param name="CheckedAt">Comparison time</param>
public sealed record PuloniaUidCheckReport(string AccountId, PuloniaTaskUidCheck Result, string? ObservedUid, DateTimeOffset CheckedAt);
