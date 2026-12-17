using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.View.Pages.SoloTaskSettings;
using BetterGenshinImpact.ViewModel.SoloTaskSettings;

namespace BetterGenshinImpact.GameTask.Common.Job;

/// <summary>
/// Receive daily rewards: Receive long-term experience points in sequence, go to the Adventurers Association to receive daily commissions and exploration dispatch rewards, and receive travel notes.
/// </summary>
[SoloTaskInfo(TaskId, "Get daily rewards", Group = "daily rewards", Order = 130, OneDragonOrder = 7)]
[SoloTaskSettingsView(typeof(ClaimDailyRewardsSettingsView), typeof(ClaimDailyRewardsSettingsViewModel))]
public class ClaimDailyRewardsTask : ISoloTask<DailyRewardsParam, NoData>
{
    /// <summary>
    /// Task ID.
    /// </summary>
    public const string TaskId = "claim_daily_rewards";

    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Configure root
    /// </summary>
    private readonly AllConfig _config;

    /// <summary>
    /// Create tasks to receive daily rewards
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    /// <param name="config">Configure root </param>
    public ClaimDailyRewardsTask(GameRuntime runtime, AllConfig config)
    {
        _runtime = runtime;
        _config = config;
    }

    /// <summary>
    /// Receive experience points, collect adventurers' association, and collect travel notes in sequence. Exceptions and cancellations of subtasks are thrown directly out.
    /// </summary>
    /// <param name="param">Daily Reward Parameter</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>The parameter is invalid or the experience point collection fails and returns Failed; the entire process ends normally and returns Unverified (cannot confirm whether the reward has actually been received) </returns>
    public async Task<SoloTaskResult<NoData>> RunAsync(DailyRewardsParam param, CancellationToken ct)
    {
        // The country determines the route file of the Adventurers Association and cannot be executed if it is empty.
        if (string.IsNullOrWhiteSpace(param.Country))
        {
            return SoloTaskResult.Failed(SoloTaskReasons.InvalidParameter, "The country to which the Adventurer's Guild travels is not specified.");
        }

        // 1. F1 receives long-term experience point rewards, and returns the result directly when it fails.
        var encounterResult = await new ClaimEncounterPointsRewardsTask(_runtime, _config).RunAsync(NoParam.Instance, ct);
        if (encounterResult.Kind == SoloTaskResultKind.Failed)
        {
            return encounterResult;
        }

        // 2. Go to the Adventurers Association to receive daily commissions and exploration dispatch rewards (the experience points have been collected in the previous step, so the association process is only performed once)
        await new GoToAdventurersGuildTask(_runtime, _config).Start(param.Country, ct, param.PartyName, onlyDoOnce: true);

        // 3. Receive itinerary
        await new ClaimBattlePassRewardsTask(_runtime, _config).RunAsync(NoParam.Instance, ct);

        return SoloTaskResult.Unverified("The daily reward collection process has ended.");
    }
}
