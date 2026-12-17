using System;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// The route CD determination result of a route under an account is calculated by PuloniaRouteCooldown.GetStatus and does not include interface text.
/// </summary>
/// <param name="State">Route status. </param>
/// <param name="LastSuccessAt">The most recent time when the entire route was successfully executed; empty if there is no completion record. </param>
/// <param name="NextEligibleAt">The next execution time calculated from the last successful time according to the current rule; empty when there is no record or no limit. </param>
/// <param name="Completion">Corresponding completion record; empty when there is no record. </param>
public sealed record PuloniaRouteCooldownStatus(PuloniaRouteCooldownState State, DateTimeOffset? LastSuccessAt,
    DateTimeOffset? NextEligibleAt, PuloniaRouteCompletion? Completion)
{
    /// <summary>Whether it will be skipped when running to this node this time. </summary>
    public bool IsSkipped => State is PuloniaRouteCooldownState.CoolingDown or PuloniaRouteCooldownState.Completed;
}
