namespace BetterGenshinImpact.GameTask.ResinPlan;

/// <summary>
/// The stages within a physical strength program that are executed in a fixed sequence.
/// </summary>
public enum ResinPlanStage
{
    /// <summary>Synthetic concentrated resin. </summary>
    Craft,

    /// <summary>The leader crusade. </summary>
    Boss,

    /// <summary>Developed according to the improvement guide. </summary>
    TrainingDomain,

    /// <summary>Remaining Resin: Netherland Danger. </summary>
    Stygian,

    /// <summary>Remaining Resin: Leyline Flower. </summary>
    LeyLine,

    /// <summary>Remaining resin: Alternative secret realm. </summary>
    FallbackDomain,

    /// <summary>Activity priority: Shifting collection and the battle in the underworld during the chaos outbreak period. Appended at the end, old records read by enumeration name are not affected. </summary>
    Event
}
