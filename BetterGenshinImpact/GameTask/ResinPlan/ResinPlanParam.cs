using BetterGenshinImpact.GameTask.AutoBoss;
using BetterGenshinImpact.GameTask.AutoDomain;
using BetterGenshinImpact.GameTask.AutoLeyLineOutcrop;
using BetterGenshinImpact.GameTask.AutoStygianOnslaught;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.Common.Resin;

namespace BetterGenshinImpact.GameTask.ResinPlan;

/// <summary>
/// Physical plan parameters: the resin available this time, whether to synthesize and concentrate first, as well as the switches and respective settings of the four resin consumption tasks.
/// The account is managed by one team, and the training goals are based on the in-game development plan. The progress across runs is not saved here.
/// </summary>
public class ResinPlanParam
{
    /// <summary>The maximum number of resin points consumed this time; 0 means all current pure and concentrated resin has been used up. Concentrates count for 60 points each. </summary>
    public int MaxResin { get; set; }

    /// <summary>Whether the available raw resin should be synthesized into concentrated resin before brushing. </summary>
    public bool CraftCondensedFirst { get; set; }

    /// <summary>
    /// Whether to give priority to meeting the activity: When the Migration activity is recognized, first use the original content in the applicable content of the activity to receive double the day's amount;
    /// When the outbreak of chaos is in progress, resin will be used first in the Netherworld battle, and leader and secret realm development will be suspended. Enabled by default.
    /// </summary>
    public bool EventPriority { get; set; } = true;

    /// <summary>
    /// Whether to strictly use level 20 to receive the transfer: when it is turned on, the remaining 3 times will be doubled and used to receive 3 times in level 20 (60 original essence);
    /// When closed, use level 40 to collect 2 times (80 originals), which is one less fight.
    /// </summary>
    public bool EventStrictResin { get; set; }

    /// <summary>Automatic Secret Realm: Select the secret realm to develop according to the improvement guide. The alternative secret realm in the settings is used to consume remaining resin. </summary>
    public ResinPlanSubTask<AutoDomainParam> Domain { get; set; } = new();

    /// <summary>
    /// Automatic boss crusade; combat is unstable and not enabled by default. The number of crusades follows the leader's own resin usage settings (specify the number of times or brush until exhausted),
    /// In the stamina plan, only one expedition is performed by default to avoid running out of resin after it is turned on and before it is cultivated.
    /// </summary>
    public ResinPlanSubTask<AutoBossParam> Boss { get; set; } = new(CreateDefaultBoss) { Enabled = false };

    /// <summary>Automatic Netherland Danger War; Resin can only be consumed during the chaos outbreak period. </summary>
    public ResinPlanSubTask<AutoStygianOnslaughtParam> Stygian { get; set; } = new();

    /// <summary>Automatic Leyline Flower. </summary>
    public ResinPlanSubTask<AutoLeyLineOutcropParam> LeyLine { get; set; } = new();

    /// <summary>Settings for synthesizing concentrated resin; the number of synthesis parts is calculated by the physical plan. </summary>
    public CraftCondensedResinParam Craft { get; set; } = new();

    /// <summary>The default parameters of the boss in the stamina plan: the rest of the settings follow the boss configuration, and the resin is changed to only use the original essence to attack once. </summary>
    /// <returns>Leader parameter. </returns>
    private static AutoBossParam CreateDefaultBoss() => new()
    {
        ResinUsage = new ResinUsage { Mode = ResinUsageMode.RunCount, RunCount = 1, Allowed = new() { Original = true } }
    };
}
