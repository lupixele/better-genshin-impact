namespace BetterGenshinImpact.GameTask.ResinPlan;

/// <summary>
/// The amount of resin held in one reading.
/// </summary>
/// <param name="Original">The current value of the original resin. </param>
/// <param name="Max">The upper limit of natural recovery of original resin. </param>
/// <param name="Condensed">Condensed resin quantity; the top bar displays the concentrated icon but is null when the quantity recognition fails, and there is at least 1 in this case. </param>
public sealed record ResinPlanStock(int Original, int Max, int? Condensed)
{
    /// <summary>Can you receive a Secret Realm, Netherland or Leyline Flower reward: The original essence is at least 20, or you have concentrated resin. </summary>
    public bool CanClaim => Original >= ResinPlanBudget.MinClaimPoints || Condensed != 0;

    /// <summary>The quantity of concentrate used for calculation; when the quantity is unknown, it is calculated as 0, and the number of times of concentration is not planned. </summary>
    public int KnownCondensed => Condensed ?? 0;
}
