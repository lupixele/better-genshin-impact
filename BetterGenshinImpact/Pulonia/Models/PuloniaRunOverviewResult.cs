using System.Collections.Generic;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// The result of running a list read across instances at once.
/// </summary>
/// <param name="Runs">The merged runs are in reverse order of submission time; the same run ID only appears once, and the archived ones are subject to history</param>
/// <param name="StateFailures">Other instance running status files that could not be read and were skipped</param>
/// <param name="ChangeStamp">The modification mark based on this reading; if the mark is different later, it needs to be read again</param>
public sealed record PuloniaRunOverviewResult(
    IReadOnlyList<PuloniaTaskRunView> Runs,
    IReadOnlyList<PuloniaTaskFileLoadFailure> StateFailures,
    string ChangeStamp);
