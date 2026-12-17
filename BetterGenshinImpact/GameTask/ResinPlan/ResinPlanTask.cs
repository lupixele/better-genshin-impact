using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.AutoBoss;
using BetterGenshinImpact.GameTask.AutoDomain;
using BetterGenshinImpact.GameTask.AutoDomain.TrainingGuide;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception;
using BetterGenshinImpact.GameTask.AutoLeyLineOutcrop;
using BetterGenshinImpact.GameTask.AutoStygianOnslaught;
using BetterGenshinImpact.GameTask.AutoTrackPath;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.Common.Resin;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.View.Pages.SoloTaskSettings;
using BetterGenshinImpact.ViewModel.SoloTaskSettings;
using Microsoft.Extensions.Logging;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.ResinPlan;

/// <summary>
/// Physical plan: In one run, the synthesis of concentrated resin, bosses, secret realm development and remaining resin are scheduled in a fixed order, and all rewards for this run are summarized.
/// The development of secret realms follows the "select a secret realm according to the improvement guide" of the automatic secret realm, and the requirements are based on the in-game development plan; the account is managed by a dragon.
/// Sequence: read resin → identify activity → synthesize and concentrate (optional) → activity (receive from transfer → disorder outbreak period, when priority satisfaction activity is turned on)
/// → Boss → Secret Realm Development → Remaining Resin (Dark Realm Battle → Leyline Flower → Alternative Secret Realm).
/// </summary>
[SoloTaskInfo(TaskId, "physical plan", Description = "According to the physical strength consumption, the tasks of synthesizing concentrate, boss, improvement guide and remaining resin will be arranged in sequence, and all rewards this time will be summarized.",
    Group = "Resin and Fighting", Order = 200, Scopes = SoloTaskScopes.Plan, OneDragonOrder = 2)]
[SoloTaskSettingsView(typeof(ResinPlanSettingsView), typeof(ResinPlanSettingsViewModel))]
public sealed class ResinPlanTask : ISoloTask<ResinPlanParam, ResinPlanData>
{
    /// <summary>Independent task stability flag. </summary>
    public const string TaskId = "resin_plan";

    /// <summary>The task name used in the log. </summary>
    private const string TaskName = "physical plan";

    /// <summary>The operating environment used for this operation. </summary>
    private readonly GameRuntime _runtime;

    /// <summary>Configure the root and pass it to each sub-task. </summary>
    private readonly AllConfig _config;

    /// <summary>Create physical planning tasks. </summary>
    /// <param name="runtime">The operating environment used for this operation. </param>
    /// <param name="config">Configure root. </param>
    public ResinPlanTask(GameRuntime runtime, AllConfig config)
    {
        _runtime = runtime;
        _config = config;
    }

    /// <summary>
    /// Execute the stages in sequence and summarize the results. When a subtask fails or a business exception is thrown, the failure of this stage is recorded, and the subsequent stages continue after returning to the main interface;
    /// Canceling and stopping the running environment are thrown directly out.
    /// </summary>
    /// <param name="param">Physical plan parameters. </param>
    /// <param name="ct">Cancel token. </param>
    /// <returns> Returns failure when the parameters are invalid or the resin cannot be read; the rest are summarized by stage results, with all rewards and stage records attached. </returns>
    public async Task<SoloTaskResult<ResinPlanData>> RunAsync(ResinPlanParam param, CancellationToken ct)
    {
        // 0. Parameter verification: Confirm that the parameters are available before any game operation
        if (Validate(param) is { } problem)
        {
            return SoloTaskResult.Failed(SoloTaskReasons.InvalidParameter, problem);
        }

        var run = new ResinPlanRun(param.MaxResin);
        Logger.LogInformation("→ {Name} Start: {Budget}", TaskName,
            param.MaxResin > 0 ? $"This time, the maximum consumption of resin is {param.MaxResin} points." : "Use all pure and concentrated resins");

        // 1. Read the resin at the beginning; no resin will be consumed if it cannot be read.
        var stock = await ReadStockAsync(ct);
        if (stock is null)
        {
            return ResinPlanResults.Failed(run.Data, ResinPlanReasons.ResinUnknown, "The current resin quantity could not be read, and the physical plan did not consume resin.");
        }

        run.Start(stock);

        // 1.1 Identification activities: Migration activities and the outbreak period of Netherland Crisis chaos; failure to identify will be treated as no activity, and return to the main interface after the end
        // It is used for scheduling when the priority satisfaction activity is turned on; it is used for determining whether the disorder outbreak period has ended when the crisis battle is turned on. Do not open active page when both are closed
        if (param.EventPriority || param.Stygian.Enabled)
        {
            run.Data.Events = await new ResinPlanEventDetector(_runtime).DetectAsync(ct);
            await SafeReturnMainUiAsync(ct);
        }

        var events = run.Data.Events is { Recognized: true } recognized ? recognized : null;
        // During the outbreak period, when the priority is given to the dangerous battle, the leader will be suspended, and the original essence will no longer be reserved for the leader during synthesis.
        var burstPriority = param.EventPriority && param.Stygian.Enabled && events?.StygianBurst == StygianBurstState.Active;
        if (!param.EventPriority && events?.Overflows.Count > 0)
        {
            Logger.LogInformation("{Name}: The priority satisfaction activity is not enabled, and the migration activity is not available separately.", TaskName);
        }

        // 2. Synthesize concentrated resin (optional) to reserve the essence for bosses and migrations
        if (param.CraftCondensedFirst)
        {
            await RunCraftAsync(param, run, burstPriority, ct);
        }

        // 3. Priority for activities: According to the movement of earth veins → the movement of materials → the consecration of movement to receive double the amount, and then deal with the disorder outbreak period
        var stygianHandled = false;
        var pauseTraining = false;
        if (param.EventPriority && events is not null)
        {
            foreach (var overflow in events.Overflows.OrderBy(item => item.Event))
            {
                await RunOverflowAsync(param, run, overflow, ct);
            }

            if (events.StygianBurst == StygianBurstState.Active)
            {
                stygianHandled = true;
                pauseTraining = await RunStygianBurstAsync(param, run, ct);
            }
        }

        // 4. Boss crusade: a fixed number of times, only the essence is used; paused when the resin has been used up in the critical battle during the outbreak period
        if (param.Boss.Enabled)
        {
            if (pauseTraining)
            {
                SkipForBurst(run, ResinPlanStage.Boss, "leader crusade", AutoBossTask.TaskId, param.Boss.Param.BossName);
            }
            else
            {
                await RunBossAsync(param, run, ct);
            }
        }

        // 5. Secret realm development: Select a secret realm according to the improvement guide, and you can continuously refresh multiple candidate secret realms; pause when the resin has been used up in the critical battle during the outbreak period
        if (param.Domain.Enabled)
        {
            if (pauseTraining)
            {
                SkipForBurst(run, ResinPlanStage.TrainingDomain, "Secret realm cultivation", AutoDomainTask.TaskId, AutoDomainTask.TrainingGuideOption);
            }
            else
            {
                await RunTrainingDomainAsync(param, run, ct);
            }
        }

        // 6. The remaining resins will be taken over in sequence: the Netherland Danger Battle (skip when the disorder outbreak period ends; it will not be executed when the activity phase has been executed) → Leyline Flower → Alternative Secret Realm
        if (param.Stygian.Enabled && !stygianHandled)
        {
            await RunStygianAsync(param, run, ct);
        }

        if (param.LeyLine.Enabled)
        {
            await RunLeyLineAsync(param, run, ct);
        }

        if (param.Domain.Enabled)
        {
            await RunFallbackDomainAsync(param, run, ct);
        }

        // 7. Summary rewards and consumption
        var result = ResinPlanResults.Complete(run.Data);
        Logger.LogInformation("→ {Name} End: {Message}", TaskName, result.Message);
        return result;
    }

    /// <summary>Value range of verification parameters. </summary>
    /// <param name="param">Physical plan parameters. </param>
    /// <returns>Error description; returns null when legal. </returns>
    internal static string? Validate(ResinPlanParam param)
    {
        if (param.MaxResin < 0)
        {
            return "Stamina usage cannot be negative; 0 means all resin is used.";
        }

        if (param.CraftCondensedFirst && string.IsNullOrWhiteSpace(param.Craft.Country))
        {
            return "The priority for synthesizing concentrated resin has been turned on, but the region where the synthesis station is located has not been selected.";
        }

        return null;
    }

    /// <summary>Calculate the number of synthesis parts according to the budget and synthesize concentrated resin; synthesis is a conversion and is not included in the consumption of receiving rewards. </summary>
    /// <param name="param">Physical plan parameters. </param>
    /// <param name="run">Running status. </param>
    /// <param name="burstPriority"> Priority during the chaos outbreak period: the leader will be suspended and no essence will be reserved for him. </param>
    /// <param name="ct">Cancel token. </param>
    private async Task RunCraftAsync(ResinPlanParam param, ResinPlanRun run, bool burstPriority, CancellationToken ct)
    {
        var step = run.AddStep(ResinPlanStage.Craft, "Synthetic concentrated resin", GoToCraftingBenchTask.TaskId, param.Craft.Country);
        var stock = await GetStockAsync(run, ct);
        if (stock is null)
        {
            Skip(step, ResinPlanReasons.ResinUnknown, "Unable to read the current resin quantity and not synthesize it.");
            return;
        }

        if (stock.Condensed is null)
        {
            Skip(step, ResinPlanReasons.ResinUnknown, "The concentrated resin quantity is not identified and is not synthesized.");
            return;
        }

        // The boss can only use the essence. If you receive it from the transfer, you can only enjoy double the essence. Set aside the essence for them before merging. The boss will not be synthesized when it is exhausted.
        var bossReserve = burstPriority
            ? 0
            : ResinPlanBudget.BossReserve(param.Boss.Enabled, ResinPlanBudget.BossRunLimit(param.Boss.Param.ResinUsage));
        var reserve = ResinPlanBudget.SaturatingAdd(bossReserve, PlannedOverflowReserve(param, run));
        var count = ResinPlanBudget.CraftCount(run.Remaining, stock, reserve);
        if (count == 0)
        {
            Skip(step, ResinPlanReasons.CraftNotNeeded, "The usable raw material is less than one part or the concentrated resin has reached the upper limit, so there is no need to synthesize it.");
            return;
        }

        var craft = Clone(param.Craft);
        craft.CraftCount = count;
        craft.MinResinToKeep = 0;
        await ExecuteAsync(run, step, async () => await new GoToCraftingBenchTask(_runtime, _config).ExecuteAsync(craft, ct), ct);
    }

    /// <summary>
    /// Boss crusade: The number of times follows the leader's own resin settings (specify the number of times or brush until exhausted), and is limited by the remaining budget and essence; no instants or fragile replenishment are used.
    /// </summary>
    private async Task RunBossAsync(ResinPlanParam param, ResinPlanRun run, CancellationToken ct)
    {
        var step = run.AddStep(ResinPlanStage.Boss, "leader crusade", AutoBossTask.TaskId, param.Boss.Param.BossName);
        step.RewardsRecognized = true;
        var runLimit = ResinPlanBudget.BossRunLimit(param.Boss.Param.ResinUsage);
        var usage = await PlanUsageAsync(run, step, ResinPlanBudget.BossClaimPoints,
            stock => ResinPlanBudget.BuildBossUsage(run.Remaining, stock, runLimit), ct);
        if (usage is null)
        {
            return;
        }

        var boss = Clone(param.Boss.Param);
        boss.ResinUsage = usage;
        boss.RewardRecognitionEnabled = true;
        boss.TargetItems = [];
        await ExecuteAsync(run, step, async () => await new AutoBossTask(_runtime, _config).ExecuteAsync(boss, ct), ct);
    }

    /// <summary>
    /// Secret realm development: Follow the automatic secret realm improvement guide plan, select the secret realm and the number of times according to the in-game development plan, and move on to the next candidate secret realm after satisfying one secret realm.
    /// The alternative secret realm is changed to the remaining resin stage to ensure that the order of acceptance is fixed.
    /// </summary>
    private async Task RunTrainingDomainAsync(ResinPlanParam param, ResinPlanRun run, CancellationToken ct)
    {
        var step = run.AddStep(ResinPlanStage.TrainingDomain, "Secret realm cultivation", AutoDomainTask.TaskId, AutoDomainTask.TrainingGuideOption);
        step.RewardsRecognized = true;
        var usage = await PlanUsageAsync(run, step, ResinPlanBudget.MinClaimPoints,
            stock => ResinPlanBudget.BuildClaimUsage(run.Remaining, stock), ct);
        if (usage is null)
        {
            return;
        }

        var domain = BuildTrainingDomainParam(param.Domain.Param, usage);
        await ExecuteAsync(run, step, async () => await new AutoDomainTask(_runtime, _config).ExecuteAsync(domain, ct), ct);
    }

    /// <summary>Remaining Resin: Netherland Danger. When the disorder outbreak period has ended, the task will be skipped and the remaining resin will be handed over to subsequent tasks. </summary>
    private async Task RunStygianAsync(ResinPlanParam param, ResinPlanRun run, CancellationToken ct)
    {
        var stygianParam = param.Stygian.Param;
        var step = run.AddStep(ResinPlanStage.Stygian, "Danger in the Underworld", AutoStygianOnslaughtTask.TaskId, $"Leader {stygianParam.BossNum}");
        // The event page has clearly stated that you will no longer go to the Dangerous Battle at the end of the outbreak period; the remaining situations are still left to the discretion of the Dangerous Battle mission.
        if (run.Data.Events?.StygianBurst == StygianBurstState.Ended)
        {
            Skip(step, AutoStygianOnslaughtTask.EventEndedReason, "The event page shows that the disorder outbreak period has ended, and the battle in Netherworld has been skipped.");
            return;
        }

        var usage = await PlanUsageAsync(run, step, ResinPlanBudget.MinClaimPoints,
            stock => ResinPlanBudget.BuildClaimUsage(run.Remaining, stock), ct);
        if (usage is null)
        {
            return;
        }

        var stygian = BuildStygianParam(stygianParam, usage);
        await ExecuteAsync(run, step, async () => await new AutoStygianOnslaughtTask(_runtime, _config).ExecuteAsync(stygian, ct), ct);
    }

    /// <summary>Remaining Resin: Leyline Flower. </summary>
    private async Task RunLeyLineAsync(ResinPlanParam param, ResinPlanRun run, CancellationToken ct)
    {
        var leyLineParam = param.LeyLine.Param;
        var step = run.AddStep(ResinPlanStage.LeyLine, "Leyline flower", AutoLeyLineOutcropTask.TaskId,
            $"{leyLineParam.Country}·{leyLineParam.LeyLineOutcropType}");
        var usage = await PlanUsageAsync(run, step, ResinPlanBudget.MinClaimPoints,
            stock => ResinPlanBudget.BuildClaimUsage(run.Remaining, stock), ct);
        if (usage is null)
        {
            return;
        }

        var leyLine = BuildLeyLineParam(leyLineParam, usage);
        await ExecuteAsync(run, step, async () => await new AutoLeyLineOutcropTask(_runtime, _config).ExecuteAsync(leyLine, ct), ct);
    }

    /// <summary>Remaining resin: the alternative secret realm in the automatic secret realm setting; the remaining resin is retained when not set. </summary>
    private async Task RunFallbackDomainAsync(ResinPlanParam param, ResinPlanRun run, CancellationToken ct)
    {
        var domainParam = param.Domain.Param;
        var fallback = FallbackDomainName(domainParam);
        if (fallback.Length == 0)
        {
            // Only when the budget has not been used up and the most recent reading can still claim the prize, you will be prompted to reserve it. No additional explanation will be added after the resin is used up.
            var budgetLeft = run.Remaining is not { } remaining || remaining >= ResinPlanBudget.MinClaimPoints;
            if (budgetLeft && run.Stock?.CanClaim != false)
            {
                Skip(run.AddStep(ResinPlanStage.FallbackDomain, "Alternative secret realm", AutoDomainTask.TaskId, string.Empty),
                    ResinPlanReasons.NoFallbackDomain, "No alternative secret realm is set up, and the remaining resin is retained.");
            }

            return;
        }

        var step = run.AddStep(ResinPlanStage.FallbackDomain, "Alternative secret realm", AutoDomainTask.TaskId, fallback);
        step.RewardsRecognized = true;
        var usage = await PlanUsageAsync(run, step, ResinPlanBudget.MinClaimPoints,
            stock => ResinPlanBudget.BuildClaimUsage(run.Remaining, stock), ct);
        if (usage is null)
        {
            return;
        }

        var domain = BuildManualDomainParam(domainParam, fallback, domainParam.TrainingGuideFallbackSundaySelectedValue, usage);
        await ExecuteAsync(run, step, async () => await new AutoDomainTask(_runtime, _config).ExecuteAsync(domain, ct), ct);
    }

    /// <summary>
    /// Transfer to receive: Use the original content to receive the content that is applicable to the event, and use the double number of times on the day; after the collection is completed, the subsequent stages will be carried out as usual.
    /// If the prerequisites are not met (the corresponding sub-task has not been opened, there is no consecrated secret realm available, the double has been used up), it will be recorded as skipped and the reason will be written down.
    /// </summary>
    /// <param name="param">Physical plan parameters. </param>
    /// <param name="run">Running status. </param>
    /// <param name="overflow">Identified migration activity. </param>
    /// <param name="ct">Cancel token. </param>
    private async Task RunOverflowAsync(ResinPlanParam param, ResinPlanRun run, ResinPlanOverflowStatus overflow, CancellationToken ct)
    {
        var name = ResinPlanEventDetector.DisplayName(overflow.Event);
        switch (overflow.Event)
        {
            // 1. Leyline Shift: Receive according to the country and type set by Leyline Hanako
            case ResinPlanOverflowEvent.LeyLineOverflow:
            {
                var leyLineParam = param.LeyLine.Param;
                var step = run.AddStep(ResinPlanStage.Event, $"{name}·Leyline Flower", AutoLeyLineOutcropTask.TaskId,
                    $"{leyLineParam.Country}·{leyLineParam.LeyLineOutcropType}");
                if (!param.LeyLine.Enabled)
                {
                    Skip(step, ResinPlanReasons.EventTaskDisabled, $"{name}You need to turn on the automatic Leyline Flower, and you will not receive it separately this time.");
                    return;
                }

                if (await PlanOverflowUsageAsync(param, run, step, overflow, ct) is not { } usage)
                {
                    return;
                }

                var leyLine = BuildLeyLineParam(leyLineParam, usage);
                await ExecuteAsync(run, step, async () => await new AutoLeyLineOutcropTask(_runtime, _config).ExecuteAsync(leyLine, ct), ct);
                return;
            }

            // 2. Transfer of materials: When following the training plan, select the secret realm according to the improvement guide (parameter rewriting is the same as the secret realm cultivation, only the resin settings are different); you can also specify the mastery or martial arts secret realm
            case ResinPlanOverflowEvent.MaterialOverflow:
            {
                var chosen = OverflowDomainName(param.Domain.Param.MaterialOverflowDomainName);
                var follow = chosen.Length == 0;
                var step = run.AddStep(ResinPlanStage.Event, follow ? $"{name}·Secret Realm Cultivation" : $"{name}·Designated Secret Realm", AutoDomainTask.TaskId,
                    follow ? AutoDomainTask.TrainingGuideOption : chosen);
                step.RewardsRecognized = true;
                if (!param.Domain.Enabled)
                {
                    Skip(step, ResinPlanReasons.EventTaskDisabled, $"{name}You need to open the automatic secret realm, and you will not receive it separately this time.");
                    return;
                }

                if (!follow && !IsMaterialDomain(chosen))
                {
                    Skip(step, ResinPlanReasons.EventDomainMissing,
                        $"{name} is only effective for Mastery Secret Realm and Martial Arts Secret Realm. The Shengcai Shift Secret Realm '{chosen}' in the automatic secret realm setting is not these two types of secret realms.");
                    return;
                }

                if (await PlanOverflowUsageAsync(param, run, step, overflow, ct) is not { } usage)
                {
                    return;
                }

                // When specifying a secret realm, the game will determine the Sunday entrance, and the reward serial number will not be set separately.
                var domain = follow
                    ? BuildTrainingDomainParam(param.Domain.Param, usage)
                    : BuildManualDomainParam(param.Domain.Param, chosen, string.Empty, usage);
                await ExecuteAsync(run, step, async () => await new AutoDomainTask(_runtime, _config).ExecuteAsync(domain, ct), ct);
                return;
            }

            // 3. Consecrated transfer: only effective in the consecrated secret realm; when following the training plan, brush the secret realm where the recommended holy relics are located in the character development guide, or specify the consecrated secret realm
            case ResinPlanOverflowEvent.BlessingOverflow:
            {
                var chosen = OverflowDomainName(param.Domain.Param.BlessingOverflowDomainName);
                var follow = chosen.Length == 0;
                var step = run.AddStep(ResinPlanStage.Event, $"{name}·Consecrated Secret Realm", AutoDomainTask.TaskId,
                    follow ? TrainingGuideDomainOptions.FollowTrainingPlanOption : chosen);
                step.RewardsRecognized = true;
                if (!param.Domain.Enabled)
                {
                    Skip(step, ResinPlanReasons.EventTaskDisabled, $"{name}You need to open the automatic secret realm, and you will not receive it separately this time.");
                    return;
                }

                if (!follow && !IsBlessDomain(chosen))
                {
                    Skip(step, ResinPlanReasons.EventDomainMissing,
                        $"{name} only takes effect on the consecrated secret realm (holy relic secret realm). The consecrated migration secret realm '{chosen}' in the automatic secret realm setting is not a consecrated secret realm.");
                    return;
                }

                if (await PlanOverflowUsageAsync(param, run, step, overflow, ct) is not { } usage)
                {
                    return;
                }

                // Follow the cultivation plan: read the improvement guide after confirming that there is resin available to collect, to avoid wasted trips when resin is insufficient.
                if (follow)
                {
                    chosen = await FindTrainingPlanArtifactDomainAsync(ct);
                    if (chosen.Length == 0)
                    {
                        Skip(step, ResinPlanReasons.EventDomainMissing,
                            $"{name}Follow the cultivation plan, but there is no Holy Relic Secret Realm in the upgrade guide: Please first add the character who wants to cultivate the Holy Relic to the cultivation plan in the game, or specify the Consecrated Moving Secret Realm in the automatic secret realm settings.");
                        return;
                    }

                    step.Target = chosen;
                }

                var domain = BuildManualDomainParam(param.Domain.Param, chosen, string.Empty, usage);
                await ExecuteAsync(run, step, async () => await new AutoDomainTask(_runtime, _config).ExecuteAsync(domain, ct), ct);
                return;
            }
        }
    }

    /// <summary>
    /// Resin settings for generating transfers: skip if today's double has been used up; otherwise, the number and level will be calculated based on the remaining budget and the latest holding amount.
    /// </summary>
    /// <param name="param">Physical plan parameters. </param>
    /// <param name="run">Running status. </param>
    /// <param name="step">Record this step. </param>
    /// <param name="overflow">Identified migration activity. </param>
    /// <param name="ct">Cancel token. </param>
    /// <returns>Resin settings; null if this step is skipped. </returns>
    private async Task<ResinUsage?> PlanOverflowUsageAsync(ResinPlanParam param, ResinPlanRun run, ResinPlanStep step,
        ResinPlanOverflowStatus overflow, CancellationToken ct)
    {
        var name = ResinPlanEventDetector.DisplayName(overflow.Event);
        var doubles = OverflowDoubles(overflow);
        if (doubles == 0)
        {
            Skip(step, ResinPlanReasons.EventClaimsUsedUp, $"{name}The double times have been used up today and will no longer be collected separately.");
            return null;
        }

        var usage = await PlanUsageAsync(run, step, ResinPlanBudget.MinClaimPoints,
            stock => ResinPlanBudget.BuildOverflowUsage(run.Remaining, stock, doubles, param.EventStrictResin), ct);
        if (usage is not null)
        {
            Logger.LogInformation("{Name}: {Event}There are double {Doubles} times left today, and the original {Tier} level can be collected {Count} times", TaskName, name, doubles,
                usage.OriginalTier == OriginalResinTier.Only20 ? ResinPlanBudget.MinClaimPoints : ResinPlanBudget.OriginalHighTierPoints,
                usage.Counts.Original);
        }

        return usage;
    }

    /// <summary>
    /// The outbreak of chaos is in progress: the remaining budget is used up by the dangerous battle. When the critical battle finds that the outbreak period has ended, failed, or the achievement goal has been achieved, the leader and secret realm development will be carried out as usual;
    /// In other cases, these two phases are suspended.
    /// </summary>
    /// <param name="param">Physical plan parameters. </param>
    /// <param name="run">Running status. </param>
    /// <param name="ct">Cancel token. </param>
    /// <returns>Whether to suspend leader and secret realm development. </returns>
    private async Task<bool> RunStygianBurstAsync(ResinPlanParam param, ResinPlanRun run, CancellationToken ct)
    {
        var stygianParam = param.Stygian.Param;
        var step = run.AddStep(ResinPlanStage.Event, "Outbreak period of disorder·Dangerous battle in the underworld", AutoStygianOnslaughtTask.TaskId, $"Leader {stygianParam.BossNum}");
        if (!param.Stygian.Enabled)
        {
            Skip(step, ResinPlanReasons.EventTaskDisabled, "During the outbreak of chaos, you need to activate the automatic underworld battle. This time, resin will not be used first.");
            return false;
        }

        var usage = await PlanUsageAsync(run, step, ResinPlanBudget.MinClaimPoints,
            stock => ResinPlanBudget.BuildClaimUsage(run.Remaining, stock), ct);
        if (usage is null)
        {
            return false;
        }

        // Xunwang will stop when the target is reached, and the remaining budget will be returned to the leader and the secret realm to develop; it will not stop in advance before the recognition is achieved.
        var stygian = BuildStygianParam(stygianParam, usage);
        stygian.DirePrestigeTarget = StygianDirePrestigeReader.CommendationPrestige;
        await ExecuteAsync(run, step, async () => await new AutoStygianOnslaughtTask(_runtime, _config).ExecuteAsync(stygian, ct), ct);

        var resume = step.Kind == SoloTaskResultKind.Failed
                     || step is { Kind: SoloTaskResultKind.Skipped, ReasonCode: AutoStygianOnslaughtTask.EventEndedReason }
                     || step.Resin?.StopReason == ResinStopReason.TargetReached;
        return !resume;
    }

    /// <summary>When priority is given to using resin during the disorder outbreak period, recording bosses or secret realm development will be skipped. </summary>
    /// <param name="run">Running status. </param>
    /// <param name="stage">The stage that is suspended. </param>
    /// <param name="name">Stage Chinese name. </param>
    /// <param name="taskId">Subtask ID. </param>
    /// <param name="target">Object of this step. </param>
    private static void SkipForBurst(ResinPlanRun run, ResinPlanStage stage, string name, string taskId, string target)
        => Skip(run.AddStep(stage, name, taskId, target), ResinPlanReasons.StygianBurst, $"During the disorder outbreak period, resin is used first, skipping {name}.");

    /// <summary>
    /// The essence reserved for transfer collection before synthesis and concentration: only the collection that will be executed when the priority satisfaction activity is enabled (the prerequisites are met and there is double today).
    /// </summary>
    /// <param name="param">Physical plan parameters. </param>
    /// <param name="run">Running status. </param>
    /// <returns>Reserved points. </returns>
    private static int PlannedOverflowReserve(ResinPlanParam param, ResinPlanRun run)
    {
        if (!param.EventPriority || run.Data.Events is not { Recognized: true } events)
        {
            return 0;
        }

        return events.Overflows
            .Where(overflow => CanClaimOverflow(param, overflow.Event))
            .Sum(overflow => ResinPlanBudget.OverflowReserve(OverflowDoubles(overflow), param.EventStrictResin));
    }

    /// <summary>
    /// Are the prerequisites for receiving the Migration met: the corresponding sub-task has been opened; when a secret realm for the Migration activity is specified, the secret realm type must be consistent with the activity.
    /// When consecrating Yiyong to follow the training plan, whether there is a holy relic secret realm in the improvement guide will not be known until you collect it. It will be reserved here.
    /// </summary>
    /// <param name="param">Physical plan parameters. </param>
    /// <param name="kind">Shifting activities. </param>
    /// <returns>Returns true when the premise is met. </returns>
    private static bool CanClaimOverflow(ResinPlanParam param, ResinPlanOverflowEvent kind)
    {
        var domain = param.Domain.Param;
        return kind switch
        {
            ResinPlanOverflowEvent.LeyLineOverflow => param.LeyLine.Enabled,
            ResinPlanOverflowEvent.MaterialOverflow => param.Domain.Enabled
                && OverflowDomainName(domain.MaterialOverflowDomainName) is var material
                && (material.Length == 0 || IsMaterialDomain(material)),
            ResinPlanOverflowEvent.BlessingOverflow => param.Domain.Enabled
                && OverflowDomainName(domain.BlessingOverflowDomainName) is var blessing
                && (blessing.Length == 0 || IsBlessDomain(blessing)),
            _ => false
        };
    }

    /// <summary>
    /// Read the promotion guide and get the first consecrated secret realm in the list (the secret realm where the recommended holy relics of the character development plan are located); if there is none or the reading fails, an empty string will be returned.
    /// </summary>
    /// <param name="ct">Cancel token. </param>
    /// <returns>The name of the consecrated secret realm; if not available, it is an empty string. </returns>
    private async Task<string> FindTrainingPlanArtifactDomainAsync(CancellationToken ct)
    {
        try
        {
            var domains = await new AutoDomainTask(_runtime, _config).ScanTrainingGuideArtifactDomainsAsync(ct);
            return domains.FirstOrDefault(IsBlessDomain) ?? string.Empty;
        }
        catch (Exception e) when (e is not NormalEndException and not OperationCanceledException)
        {
            // If the upgrade guide fails to be recognized, it will be treated as "no sacred relic secret realm", and only this consecration transfer will be skipped.
            Logger.LogWarning("{Name}: Failed to read the Holy Relic Secret Realm in the Ascension Guide: {Message}", TaskName, e.Message);
            await SafeReturnMainUiAsync(ct);
            return string.Empty;
        }
    }

    /// <summary>
    /// Migration activity secret realm in the automatic secret realm setting; empty string, "Follow the training plan" or "Select the secret realm according to the improvement guide" all mean to follow the training plan, and return an empty string.
    /// </summary>
    /// <param name="value">The name of the secret realm saved in the parameter. </param>
    /// <returns>Specified secret realm name; when following the training plan, it is an empty string. </returns>
    private static string OverflowDomainName(string? value)
        => string.IsNullOrWhiteSpace(value)
           || value == TrainingGuideDomainOptions.FollowTrainingPlanOption
           || value == AutoDomainTask.TrainingGuideOption
            ? string.Empty
            : value;

    /// <summary>There are double times left today; if you cannot read it, it will be arranged according to the daily number. The excess will be settled as ordinary rewards, and resin will not be wasted. </summary>
    /// <param name="overflow">Identified migration activity. </param>
    /// <returns> Double times remaining. </returns>
    private static int OverflowDoubles(ResinPlanOverflowStatus overflow)
        => Math.Max(0, overflow.RemainingClaims ?? ResinPlanBudget.OverflowDailyClaims);

    /// <summary>The alternative secret realm in the automatic secret realm setting; it is an empty string when it is not set or is mistakenly selected as "Select a secret realm according to the improvement guide". </summary>
    /// <param name="domain">Automatic secret realm parameters. </param>
    /// <returns>Alternative name for the secret realm. </returns>
    private static string FallbackDomainName(AutoDomainParam domain)
    {
        var name = domain.TrainingGuideFallbackDomainName;
        return string.IsNullOrWhiteSpace(name) || name == AutoDomainTask.TrainingGuideOption ? string.Empty : name;
    }

    /// <summary> Determine whether the secret realm is a consecrated secret realm (sacred relic secret realm); consecrated transfer only takes effect in a consecrated secret realm. </summary>
    /// <param name="name">The name of the secret place. </param>
    /// Returns true when <returns> is a consecrated secret realm. </returns>
    private static bool IsBlessDomain(string name) => HasDomainType(name, "BlessDomain");

    /// <summary> Determine whether the secret realm is a mastery secret realm or a martial arts secret realm; the transfer of materials only takes effect in these two types of secret realms. </summary>
    /// <param name="name">The name of the secret place. </param>
    /// Returns true when <returns> is mastery or martial arts secret realm. </returns>
    private static bool IsMaterialDomain(string name) => HasDomainType(name, "MasteryDomain", "ForgeryDomain");

    /// <summary>Judged by the secret realm type in tp.json. </summary>
    /// <param name="name">The name of the secret place. </param>
    /// <param name="types">Allowed crypt types. </param>
    /// <returns>Return true when the secret realm exists and the type matches. </returns>
    private static bool HasDomainType(string name, params string[] types)
        => name.Length > 0
           && MapLazyAssets.Get().DomainPositionMap.TryGetValue(name, out var position)
           && position.Type is { } type && types.Contains(type);

    /// <summary>Generate and enhance the secret realm parameters for guide cultivation: The material movement in the active stage is the same as the secret realm cultivation, only the resin settings are different. </summary>
    /// Automatic secret realm parameters in the <param name="source"> node. </param>
    /// <param name="usage">Resin settings in this step. </param>
    /// <returns>Rewritten independent copy. </returns>
    private static AutoDomainParam BuildTrainingDomainParam(AutoDomainParam source, ResinUsage usage)
    {
        var domain = Clone(source);
        domain.DomainName = AutoDomainTask.TrainingGuideOption;
        domain.TrainingGuideCalculateRunsEnabled = true;
        domain.TrainingTargetsJson = null;
        // The alternative secret realm is changed to the remaining resin stage to ensure that the order of acceptance is fixed.
        domain.TrainingGuideFallbackDomainName = string.Empty;
        domain.TrainingGuideFallbackSundaySelectedValue = string.Empty;
        domain.RewardRecognitionEnabled = true;
        domain.TargetItems = [];
        domain.ResinUsage = usage;
        return domain;
    }

    /// <summary>Parameters for generating the designated secret realm: The designated migration secret realm during the event phase is shared with the alternative secret realm for the remaining resin. Only the secret realm and resin settings are different. </summary>
    /// Automatic secret realm parameters in the <param name="source"> node. </param>
    /// <param name="domainName">The name of the secret realm to be acquired. </param>
    /// <param name="sundaySelectedValue">The reward serial number on Sunday or when the game is fully open for a limited time; an empty string means using the game’s default entrance. </param>
    /// <param name="usage">Resin settings in this step. </param>
    /// <returns>Rewritten independent copy. </returns>
    private static AutoDomainParam BuildManualDomainParam(AutoDomainParam source, string domainName, string sundaySelectedValue,
        ResinUsage usage)
    {
        var domain = Clone(source);
        domain.DomainName = domainName;
        domain.SundaySelectedValue = sundaySelectedValue;
        domain.TrainingGuideCalculateRunsEnabled = false;
        domain.TrainingTargetsJson = null;
        domain.TrainingGuideFallbackDomainName = string.Empty;
        domain.RewardRecognitionEnabled = true;
        domain.TargetItems = [];
        domain.ResinUsage = usage;
        return domain;
    }

    /// <summary>Generating Leyline Flower Parameters: The Leyline Surge in the active stage is shared with the remaining resin Leyline Flower. </summary>
    /// Leyline flower parameters in the <param name="source"> node. </param>
    /// <param name="usage">Resin settings in this step. </param>
    /// <returns>Rewritten independent copy. </returns>
    private static AutoLeyLineOutcropParam BuildLeyLineParam(AutoLeyLineOutcropParam source, ResinUsage usage)
    {
        var leyLine = Clone(source);
        leyLine.ResinUsage = usage;
        leyLine.TargetItems = [];
        return leyLine;
    }

    /// <summary>Parameters for generating Netherland Danger War: The chaos outbreak period in the active phase is shared with the Danger War with remaining resin. </summary>
    /// The Netherworld parameters in the <param name="source"> node. </param>
    /// <param name="usage">Resin settings in this step. </param>
    /// <returns>Rewritten independent copy. </returns>
    private static AutoStygianOnslaughtParam BuildStygianParam(AutoStygianOnslaughtParam source, ResinUsage usage)
    {
        var stygian = Clone(source);
        stygian.ResinUsage = usage;
        return stygian;
    }

    /// <summary>
    /// The resin settings of this stage are generated based on the remaining budget and the latest holding amount; if there is less than one claim, the skip reason is recorded and null is returned.
    /// </summary>
    /// <param name="run">Running status. </param>
    /// <param name="step">Record at this stage. </param>
    /// <param name="required">The minimum number of points required to claim one time. </param>
    /// <param name="build">Generate resin settings based on holding amount. </param>
    /// <param name="ct">Cancel token. </param>
    /// <returns>Resin settings; null when skipping this stage. </returns>
    private async Task<ResinUsage?> PlanUsageAsync(ResinPlanRun run, ResinPlanStep step, int required,
        Func<ResinPlanStock, ResinUsage?> build, CancellationToken ct)
    {
        // 1. The resin will no longer be read when the budget is insufficient to collect once.
        if (run.Remaining is { } remaining && remaining < required)
        {
            Skip(step, ResinPlanReasons.BudgetReached, "The upper limit of stamina usage has been reached.");
            return null;
        }

        // 2. Re-read the holdings after the subtask is executed to avoid arranging according to the expired quantity
        var stock = await GetStockAsync(run, ct);
        if (stock is null)
        {
            Skip(step, ResinPlanReasons.ResinUnknown, "Failed to read current resin quantity, skip this step.");
            return null;
        }

        var usage = build(stock);
        if (usage is null)
        {
            Skip(step, SoloTaskReasons.ResinExhausted, ResinUsageText.Skipped);
        }

        return usage;
    }

    /// <summary>
    /// Call the subtask and record the result; the business exception of the subtask is recorded as a failure at this stage and returns to the main interface. Cancel and the running environment stops throwing out.
    /// </summary>
    /// <param name="run">Running status. </param>
    /// <param name="step">Record at this stage. </param>
    /// <param name="invoke">Call the subtask. </param>
    /// <param name="ct">Cancel token. </param>
    private async Task ExecuteAsync(ResinPlanRun run, ResinPlanStep step, Func<Task<ISoloTaskResult>> invoke, CancellationToken ct)
    {
        step.Executed = true;
        run.MarkStockStale();
        Logger.LogInformation("{Name}: Start {Step}", TaskName, step.Name);
        try
        {
            var result = await invoke();
            step.Kind = result.Kind;
            step.ReasonCode = result.ReasonCode;
            step.Message = result.Message;
            switch (result.Data)
            {
                case ResinClaimData claim:
                    step.Resin = claim.Resin;
                    step.Rewards = claim.Rewards;
                    break;
                case CraftCondensedResinData craft:
                    step.CraftedCount = craft.CraftedCount;
                    break;
            }
        }
        catch (Exception e) when (e is not NormalEndException and not OperationCanceledException)
        {
            // Business exceptions only end this phase; subsequent phases restart from the main interface.
            step.Kind = SoloTaskResultKind.Failed;
            step.ReasonCode = ResinPlanReasons.TaskException;
            step.Message = e.Message;
            Logger.LogWarning("{Name}: {Step} Abnormal end: {Message}", TaskName, step.Name, e.Message);
            await SafeReturnMainUiAsync(ct);
        }

        run.Complete(step);
        Logger.LogInformation("{Name}: {Step}End: {Message}", TaskName, step.Name, step.Message);
    }

    /// The <summary>marker phase is skipped before starting. </summary>
    /// <param name="step"> stage record. </param>
    /// <param name="reasonCode">Reason code. </param>
    /// <param name="message"> Skip reason. </param>
    private static void Skip(ResinPlanStep step, string reasonCode, string message)
    {
        step.Kind = SoloTaskResultKind.Skipped;
        step.ReasonCode = reasonCode;
        step.Message = message;
        Logger.LogInformation("{Name}: Skip {Step}: {Message}", TaskName, step.Name, message);
    }

    /// <summary>Returns the latest holdings; re-read after the subtask is executed. </summary>
    /// <param name="run">Running status. </param>
    /// <param name="ct">Cancel token. </param>
    /// <returns>Holdings; null if read fails. </returns>
    private async Task<ResinPlanStock?> GetStockAsync(ResinPlanRun run, CancellationToken ct)
    {
        if (!run.StockStale && run.Stock is { } cached)
        {
            return cached;
        }

        var stock = await ReadStockAsync(ct);
        if (stock is not null)
        {
            run.UpdateStock(stock);
        }

        return stock;
    }

    /// <summary>
    /// Open the big map to read the original and concentrated resin in the top bar, and then return to the main interface.
    /// When the concentrated resin is 0, the game does not display the icon; only when the icon is matched but the quantity identification fails, the concentrated quantity is recorded as unknown.
    /// </summary>
    /// <param name="ct">Cancel token. </param>
    /// <returns>Holding amount; null when original identification fails. </returns>
    private async Task<ResinPlanStock?> ReadStockAsync(CancellationToken ct)
    {
        try
        {
            await new ReturnMainUiTask(_runtime).Start(ct);
            await Pluggable.Get<ITpTaskFactory>().Create(_runtime, _config, ct).OpenBigMapUi();
            // After opening the map, wait for the interface to stabilize before taking a screenshot to avoid reading old frames during the switching process.
            await _runtime.Delay(300, ct);
            using var capture = _runtime.CaptureToRectArea();
            if (ResinRecognition.RecognizeInBigMapTopBar(capture) is not { } resin)
            {
                Logger.LogWarning("{Name}: Failed to identify the original resin of the big map", TaskName);
                return null;
            }

            int? condensed = resin.Condensed ?? (resin.CondensedIconRect is null ? 0 : null);
            Logger.LogInformation("{Name}：原粹树脂 {Current}/{Max}，浓缩树脂 {Condensed}", TaskName,
                resin.Current, resin.Max, condensed?.ToString() ?? "Quantity not recognized");
            return new ResinPlanStock(resin.Current, resin.Max, condensed);
        }
        catch (Exception e) when (e is not NormalEndException and not OperationCanceledException)
        {
            Logger.LogWarning("{Name}: Failed to read resin: {Message}", TaskName, e.Message);
            return null;
        }
        finally
        {
            await SafeReturnMainUiAsync(ct);
        }
    }

    /// <summary>Return to the main interface; failure will only be logged and will not affect the judgment of subsequent stages. </summary>
    /// <param name="ct">Cancel token. </param>
    private async Task SafeReturnMainUiAsync(CancellationToken ct)
    {
        try
        {
            await new ReturnMainUiTask(_runtime).Start(ct);
        }
        catch (Exception e) when (e is not NormalEndException and not OperationCanceledException)
        {
            Logger.LogDebug(e, "{Name}: Failed to return to the main interface", TaskName);
        }
    }

    /// <summary>Copy parameters according to the unified JSON convention, and rewriting subtasks does not affect the original parameters. </summary>
    /// <param name="value">Original parameter. </param>
    /// <returns>Independent copy. </returns>
    private static T Clone<T>(T value) where T : class => SoloTaskJson.Deserialize<T>(SoloTaskJson.Serialize(value));
}
