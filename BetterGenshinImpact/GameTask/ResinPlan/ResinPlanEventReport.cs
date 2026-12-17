using System.Collections.Generic;

namespace BetterGenshinImpact.GameTask.ResinPlan;

/// <summary>
/// Migration activities identified by the activity page. A total of 3 double rewards are given every day, only valid for Original Resin.
/// </summary>
public enum ResinPlanOverflowEvent
{
    /// <summary>Leyline Shift: The Mora of the Leyline Flower and the character experience book are doubled. </summary>
    LeyLineOverflow,

    /// <summary>Shengcai Shift (formerly known as Mastery Shift): Talent and weapon breakthrough materials are doubled. </summary>
    MaterialOverflow,

    /// <summary>Consecrated Shift: Double the number of holy relics. </summary>
    BlessingOverflow
}

/// <summary>
/// The identification results of the outbreak period of Netherland Crisis disorder.
/// </summary>
public enum StygianBurstState
{
    /// <summary>Entered the crisis page, but did not read the warning about the disorder outbreak period. </summary>
    Unknown,

    /// <summary>The Underworld Danger War was not found in the activity list, or the Danger War page could not be switched to. </summary>
    NotFound,

    /// <summary>The crisis page shows the disorder outbreak period, and there is no "Ended". </summary>
    Active,

    /// <summary>The critical battle page displays "The disorder outbreak period has ended." </summary>
    Ended
}

/// <summary>
/// The activity identification results in the preparation phase of the physical plan are saved with the physical plan results.
/// Only the Simplified Chinese interface is supported; recognition failure will be handled as "no activity".
/// </summary>
public sealed class ResinPlanEventReport
{
    /// <summary>Whether the activity page is successfully opened and the activity list is read; when false, the remaining fields do not represent the game status. </summary>
    public bool Recognized { get; set; }

    /// <summary>The migration activities that appear in the activity list and their respective remaining double times today. </summary>
    public List<ResinPlanOverflowStatus> Overflows { get; set; } = [];

    /// <summary>The state of the underworld during the outbreak of chaos. </summary>
    public StygianBurstState StygianBurst { get; set; } = StygianBurstState.NotFound;

    /// <summary>Explanation when recognition fails; null when successful. </summary>
    public string? Message { get; set; }
}

/// <summary>
/// The identification result of a migration activity: "Today's remaining multiple output times" in the activity type and activity details.
/// </summary>
public sealed class ResinPlanOverflowStatus
{
    /// <summary>Moving activity types. </summary>
    public ResinPlanOverflowEvent Event { get; set; }

    /// <summary>The number of doubles remaining today; "used up" is 0, and it is null when it cannot be read (scheduled according to 3 complete times). </summary>
    public int? RemainingClaims { get; set; }

    /// <summary>Daily double limit, recorded when "remaining/upper limit" is read; null when not read. </summary>
    public int? DailyClaims { get; set; }
}
