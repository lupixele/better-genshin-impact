using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.AutoBoss;
using BetterGenshinImpact.GameTask.Common.Resin;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.ViewModel.Resin;
using Microsoft.Extensions.DependencyInjection;
using BetterGenshinImpact.Pulonia.Executors;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.ViewModel.Pages.Pulonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.SoloTaskSettings;

/// <summary>Exclusive setting draft for the automatic boss crusade mission; corresponds to the common parameters of auto_boss and follows the old one-stop card layout. </summary>
public partial class AutoBossSettingsViewModel : SoloTaskSettingsViewModel
{
    /// <inheritdoc />
    public override string[] EditedParameterNames =>
    [
        "strategy_name", "combat_strategy_path", "boss_name", "team_name", "return_to_statue_after_each_round",
        "reward_recognition_enabled", "revive_retry_count", "total_run_count_limit", "reward_count_reset_id", "resin_usage"
    ];

    /// <summary>The original value of strategy_name when loading. </summary>
    private readonly string _originalStrategyNameValue;
    /// <summary>The original value of combat_strategy_path when loading. </summary>
    private readonly string _originalCombatStrategyPath;
    /// <summary>A snapshot of the battle strategy display name when loading (converted according to the actual strategy used in the mission). </summary>
    private readonly string _originalStrategyName;
    /// <summary>Snapshot of boss name when loading. </summary>
    private readonly string _originalBossName;
    /// <summary>Snapshot of team name when loading. </summary>
    private readonly string _originalTeamName;
    /// <summary>Snapshot of the statue switch when loading. </summary>
    private readonly bool _originalReturnToStatue;
    /// <summary>Snapshot of reward recognition on loading. </summary>
    private readonly bool _originalRewardRecognitionEnabled;
    /// <summary>Snapshot of the number of death retries while loading. </summary>
    private readonly int _originalReviveRetryCount;

    // The unified CombatStrategyPicker is responsible for the strategy directory and current value display.

    /// <summary>The name of the combat strategy used in this mission; write both strategy_name and combat_strategy_path when saving. </summary>
    [ObservableProperty] private string _strategyName;
    /// <summary>The name of the leader of the crusade. </summary>
    [ObservableProperty] private string _bossName;
    /// <summary>The name of the team switched before entering the battle. Leave it blank and will not change it. </summary>
    [ObservableProperty] private string _teamName;
    /// <summary>Whether to return to the Seven-Sky Statue after receiving the prize in each round. </summary>
    [ObservableProperty] private bool _returnToStatueAfterEachRound;
    /// <summary>Whether to enable reward name recognition. </summary>
    [ObservableProperty] private bool _rewardRecognitionEnabled;
    /// <summary>The number of resurrection retries after the character dies. </summary>
    [ObservableProperty] private int _reviveRetryCount;

    /// <summary>The maximum number of successful rewards accumulated across runs, 0 means no limit. </summary>
    [ObservableProperty] private int _totalRunCountLimit;
    /// <summary>The cumulative batch of the current draft. Clearing the cumulative batch is achieved by generating a new batch. It is not written to the storage before saving. </summary>
    private string _rewardCountResetId;
    /// <summary>Cumulative statistics storage, provided by DI; pure draft testing or new tasks do not require reading statistics. </summary>
    private readonly PuloniaTaskStore? _progressStore;
    /// The stable ID of the plan to which <summary> belongs. </summary>
    private string? _progressPlanId;
    /// The stable ID of the node to which <summary> belongs. </summary>
    private string? _progressTaskId;
    /// <summary>The account selected according to the overall design 5.6 (the interface displays the account of the route CD); when it is empty, the priority is not distinguished, and only the accounts with records are listed. </summary>
    private string? _progressAccountId;
    /// <summary>Displays the cumulative number of times for each account, and read errors remain on the interface. </summary>
    [ObservableProperty] private string _completedRunCountText = "The cumulative number of new tasks is 0.";

    /// <summary>Read the boss crusade configuration from the currently valid parameters. </summary>
    /// <param name="original">Snapshot of current valid parameters. </param>
    /// <param name="progressStore">Storage of accumulated times; new tasks or tests do not need to be provided. </param>
    public AutoBossSettingsViewModel(JObject original, PuloniaTaskStore? progressStore = null) : this(original, progressStore, null) { }

    /// <summary>Resin snapshot while loading. </summary>
    private readonly ResinUsage _originalResin;
    /// <summary>The resin setting entry of this node does not directly rewrite the global configuration. </summary>
    public ResinUsageEntryViewModel Resin { get; }

    /// <summary>Inject cumulative storage and optional resin pop-up service. </summary>
    [ActivatorUtilitiesConstructor]
    public AutoBossSettingsViewModel(JObject original, PuloniaTaskStore? progressStore = null, IResinSettingsDialogs? dialogs = null) : base(original)
    {
        _originalResin = ResinUsageViewModelSupport.Read(Original["resin_usage"], AutoBossTask.ResinCapability);
        Resin = new("Auto Boss Hunt", AutoBossTask.ResinCapability, _originalResin, dialogs);
        TrackEdits([Resin]);
        _progressStore = progressStore;
        _totalRunCountLimit = ReadInt(Original, PuloniaSoloTaskExecutor.BossTotalRunCountLimitParameter);
        _rewardCountResetId = ReadString(Original, PuloniaSoloTaskExecutor.BossRewardCountResetParameter);
        _originalStrategyNameValue = ReadString(Original, "strategy_name");
        _originalCombatStrategyPath = ReadString(Original, "combat_strategy_path");
        // The task first uses non-empty combat_strategy_path. When it is empty, it is generated according to strategy_name, and the display is consistent with it.
        _originalStrategyName = ToStrategyName(string.IsNullOrWhiteSpace(_originalCombatStrategyPath)
            ? _originalStrategyNameValue
            : _originalCombatStrategyPath);
        _originalBossName = ReadString(Original, "boss_name");
        _originalTeamName = ReadString(Original, "team_name");
        _originalReturnToStatue = ReadBool(Original, "return_to_statue_after_each_round");
        _originalRewardRecognitionEnabled = ReadBool(Original, "reward_recognition_enabled");
        _originalReviveRetryCount = ReadInt(Original, "revive_retry_count", 3);
        _strategyName = _originalStrategyName;
        _bossName = _originalBossName;
        _teamName = _originalTeamName;
        _returnToStatueAfterEachRound = _originalReturnToStatue;
        _rewardRecognitionEnabled = _originalRewardRecognitionEnabled;
        _reviveRetryCount = _originalReviveRetryCount;
    }

    /// <summary>Collect the real changes in the boss crusade configuration; the cumulative upper limit and clearing batches are orchestration parameters, and the completed times are maintained by storage. </summary>
    /// <param name="changes">Receive the changed object. </param>
    public override void CollectChanges(JObject changes)
    {
        if (Resin.Value != _originalResin) changes["resin_usage"] = JObject.Parse(SoloTaskJson.Serialize(Resin.Value));
        // When modifying the policy, both fields should be written as the policy name to prevent the old path from overwriting the new selection.
        if (!string.Equals(_originalStrategyName, StrategyName, StringComparison.Ordinal))
        {
            WriteString(changes, "strategy_name", _originalStrategyNameValue, StrategyName);
            WriteString(changes, "combat_strategy_path", _originalCombatStrategyPath, StrategyName);
        }
        WriteString(changes, "boss_name", _originalBossName, BossName);
        WriteString(changes, "team_name", _originalTeamName, TeamName);
        WriteBool(changes, "return_to_statue_after_each_round", _originalReturnToStatue, ReturnToStatueAfterEachRound);
        WriteBool(changes, "reward_recognition_enabled", _originalRewardRecognitionEnabled, RewardRecognitionEnabled);
        WriteInt(changes, "revive_retry_count", _originalReviveRetryCount, ReviveRetryCount);
        WriteInt(changes, PuloniaSoloTaskExecutor.BossTotalRunCountLimitParameter,
            ReadInt(Original, PuloniaSoloTaskExecutor.BossTotalRunCountLimitParameter), TotalRunCountLimit);
        WriteString(changes, PuloniaSoloTaskExecutor.BossRewardCountResetParameter,
            ReadString(Original, PuloniaSoloTaskExecutor.BossRewardCountResetParameter), _rewardCountResetId);
    }

    /// <summary>The host provides stable node identity and displays the account and asynchronously reads the accumulation; running statistics and setting drafts are saved separately. </summary>
    /// The stable ID of the plan to which <param name="planId"> belongs. </param>
    /// The stable ID of the node to which <param name="taskId"> belongs. </param>
    /// <param name="accountId">The account ID selected according to overall design 5.6 (the interface displays the account of the route CD); if it is empty, only the accounts with records will be listed. </param>
    public Task SetProgressScopeAsync(string planId, string taskId, string? accountId)
    {
        _progressPlanId = planId;
        _progressTaskId = taskId;
        _progressAccountId = accountId;
        return RefreshProgress();
    }

    /// <summary>
    /// Re-read the accumulation of each account: when there is only one account, only one line is displayed; when there are multiple accounts, the first line is the account selected according to 5.6 (indicate the account name, and it is also displayed 0 times).
    /// Other accounts with records are listed on a separate line. The pending save status will continue to appear when the draft has been cleared.
    /// </summary>
    [RelayCommand]
    private async Task RefreshProgress()
    {
        if (_rewardCountResetId != ReadString(Original, PuloniaSoloTaskExecutor.BossRewardCountResetParameter))
        {
            CompletedRunCountText = "After saving the settings, clear the accumulation and start over from 0.";
            return;
        }
        if (_progressStore is null || _progressPlanId is null || _progressTaskId is null) return;
        try
        {
            // 1. The number of times is stored in the boss-rewards.json of each account according to the running account: the number of times the current batch of this node is read one by one in the order of the account directory.
            var accounts = await _progressStore.LoadAccountSettingsAsync();
            var counts = new List<(string Id, string Name, int Count)>();
            foreach (var account in accounts.Accounts)
            {
                var count = await _progressStore.ReadBossRewardCountAsync(account.Id, _progressPlanId, _progressTaskId,
                    _rewardCountResetId);
                counts.Add((account.Id, account.Name, count));
            }
            // You may click Clear during reading, and the clearing prompt cannot be overwritten by old reading results.
            if (_rewardCountResetId != ReadString(Original, PuloniaSoloTaskExecutor.BossRewardCountResetParameter)) return;
            CompletedRunCountText = DescribeCounts(counts, _progressAccountId);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Newtonsoft.Json.JsonException
                                       or PuloniaTaskValidationException or InvalidOperationException)
        {
            CompletedRunCountText = "Failed to read accumulation:" + ex.Message;
        }
    }

    /// <summary>
    /// The display text of the cumulative number of times: when there is only one account, it is "Cumulative successful prize collection: N times."; when there are multiple accounts, the first line is "B: N times" for the main account.
    /// Other accounts with records are listed as "Other accounts: A 2 times, C 1 time". When the main account is unknown or no longer in the directory, only recorded accounts are listed in directory order.
    /// </summary>
    /// <param name="counts">The number of each account arranged in the order of the account directory. </param>
    /// <param name="primaryAccountId">Press 5.6 to select the account ID. </param>
    private static string DescribeCounts(IReadOnlyList<(string Id, string Name, int Count)> counts, string? primaryAccountId)
    {
        // 1. There is only one account: the account name does not appear, only one line is displayed.
        if (counts.Count == 1)
            return $"Cumulative success in receiving awards:{counts[0].Count}Second-rate.";
        // 2. The main account is unknown: continue to list the recorded times by account
        if (counts.FirstOrDefault(item => item.Id == primaryAccountId) is not { Id: not null } primary)
        {
            var recorded = counts.Where(item => item.Count > 0).ToArray();
            return recorded.Length == 0 ? "Cumulative number of successful rewards: 0 times."
                : string.Join(Environment.NewLine, recorded.Select(item => $"{item.Name}：{item.Count} times"));
        }
        // 3. The main account is on the first line, and other recorded accounts are merged into the second line.
        var others = counts.Where(item => item.Id != primary.Id && item.Count > 0).ToArray();
        var text = $"{primary.Name}：{primary.Count} times";
        return others.Length == 0 ? text
            : text + Environment.NewLine + "Other accounts:" + string.Join("、", others.Select(item => $"{item.Name} {item.Count} times"));
    }

    /// <summary>Clear the current accumulation of all accounts, only change the draft, canceling the pop-up window will not modify the saved accumulation. </summary>
    [RelayCommand]
    private void ResetProgress()
    {
        _rewardCountResetId = Guid.NewGuid().ToString("N");
        CompletedRunCountText = "After saving the settings, clear the accumulation and start over from 0.";
    }
}
