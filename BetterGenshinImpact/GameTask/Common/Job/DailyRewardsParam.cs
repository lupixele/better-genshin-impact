namespace BetterGenshinImpact.GameTask.Common.Job;

/// <summary>
/// Receive the parameters of the daily reward task.
/// </summary>
public class DailyRewardsParam
{
    /// <summary>
    /// The adventurer's association in which country you want to go to corresponds to the route file "Adventurer's Association_{国家}.json".
    /// </summary>
    public string Country { get; set; } = "Mond";

    /// <summary>
    /// The name of the team to switch to before receiving daily commission rewards (usually the favored team); if it is empty, the team will not be switched.
    /// </summary>
    public string? PartyName { get; set; }
}
