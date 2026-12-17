using BetterGenshinImpact.GameTask.Common.Resin;
using System.Runtime.CompilerServices;
using BetterGenshinImpact.GameTask.AutoBoss;
using BetterGenshinImpact.Pulonia.Executors;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.ViewModel.SoloTaskSettings;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.UnitTest.Pulonia;

/// <summary>The parameter saving of old and new settings and the cumulative behavior of bosses have returned, and applications or games will not be launched. </summary>
public sealed class PuloniaSoloSettingsParityTests
{

    /// <summary>The cumulative upper limit and the single upper limit take effect together; after the exhaustion mode is changed to the specified number of times, the replenishment switch is retained and the original shared value is not modified. </summary>
    [Theory]
    [InlineData(false, 1, 10, 7, true, 3)]
    [InlineData(true, 2, 10, 7, true, 2)]
    [InlineData(true, 5, 10, 7, true, 3)]
    [InlineData(true, 5, 10, 10, false, 5)]
    [InlineData(true, 5, 0, 10, true, 5)]
    public void BossLimit_RespectsRemainingAndPerRunLimits(bool specified, int runCount, int limit,
        int completed, bool expectedRun, int expectedCount)
    {
        // This method only operates on the count field, bypassing the dependency on the language service constructor of the running application.
        var boss = (AutoBossParam)RuntimeHelpers.GetUninitializedObject(typeof(AutoBossParam));
        boss.ResinUsage = ResinCapabilities.Boss.Defaults;
        boss.SpecifyRunCount = specified;
        boss.RunCount = runCount;
        boss.UseTransientResin = true;
        boss.UseFragileResin = true;
        var shared = boss.ResinUsage;
        var snapshot = shared.Clone();
        Assert.Equal(expectedRun, PuloniaSoloTaskExecutor.ApplyBossRewardLimit(boss, limit, completed));
        Assert.Equal(snapshot, shared);
        Assert.Equal(expectedCount, boss.RunCount);
        Assert.True(boss.UseTransientResin);
        Assert.True(boss.UseFragileResin);
        Assert.Equal(expectedRun && limit > 0 ? ResinUsageMode.RunCount : snapshot.Mode, boss.ResinUsage.Mode);

    }

    /// <summary>
    /// The accumulated boss-rewards.json is stored in each account by account, is persisted across storage instances, and is counted separately by task and clearing batch; clearing only generates a draft.
    /// Newly written entries have plans, nodes, and batches, and keys have the same hash algorithm as the old filenames.
    /// </summary>
    [Fact]
    public async Task BossProgress_PersistsAndSeparatesTasksAccountsAndResetDrafts()
    {
        var directory = Path.Combine(Path.GetTempPath(), "bgi-" + BetterGenshinImpact.Helpers.ShortId.Create(null, 8));
        try
        {
            const string accountA = "acc_aaaaaaaaaaaaaaaa";
            const string accountB = "acc_bbbbbbbbbbbbbbbb";
            using (var store = new PuloniaTaskStore(directory))
            {
                var settingsFile = await store.LoadAccountSettingsAsync();
                settingsFile.Accounts = [new PuloniaGenshinAccountProfile { Id = accountA, Name = "主号" },
                    new PuloniaGenshinAccountProfile { Id = accountB, Name = "小号", Uid = "100000002" }];
                await store.SaveAccountSettingsAsync(settingsFile);
                await store.IncrementBossRewardCountAsync(accountA, "plan", "task", "");
                await store.IncrementBossRewardCountAsync(accountA, "plan", "task", "");
                await store.IncrementBossRewardCountAsync(accountB, "plan", "task", "");
            }
            using var reopened = new PuloniaTaskStore(directory);
            Assert.Equal(2, await reopened.ReadBossRewardCountAsync(accountA, "plan", "task", ""));
            Assert.Equal(1, await reopened.ReadBossRewardCountAsync(accountB, "plan", "task", ""));
            Assert.Equal(0, await reopened.ReadBossRewardCountAsync(accountA, "plan", "other-task", ""));
            Assert.Equal(0, await reopened.ReadBossRewardCountAsync(accountA, "plan", "task", "new-generation"));
            var file = JObject.Parse(await File.ReadAllTextAsync(Path.Combine(directory, "accounts", accountA, "boss-rewards.json")));
            var entry = (JObject)Assert.Single((JArray)file["rewards"]!);
            Assert.Equal(PuloniaTaskStore.GetBossRewardKey("plan", "task", ""), entry.Value<string>("key"));
            Assert.Equal(("plan", "task", ""), (entry.Value<string>("plan_id"), entry.Value<string>("task_id"), entry.Value<string>("reset_id")));

            // Mainly the account that displays the route CD on the interface: the account is written in the first line (also displayed 0 times), and other accounts with records are listed separately.
            var settings = new AutoBossSettingsViewModel(new JObject(), reopened);
            await settings.SetProgressScopeAsync("plan", "task", accountB);
            Assert.Equal($"小号：1 次{Environment.NewLine}其他账户：主号 2 次", settings.CompletedRunCountText);
            await settings.SetProgressScopeAsync("plan", "other-task", accountB);
            Assert.Equal("小号：0 次", settings.CompletedRunCountText);
            // When the main account is unknown, the recorded accounts are listed in the order of the account directory.
            await settings.SetProgressScopeAsync("plan", "task", null);
            Assert.Equal($"主号：2 次{Environment.NewLine}小号：1 次", settings.CompletedRunCountText);
            await settings.SetProgressScopeAsync("plan", "task", accountA);
            Assert.Equal($"主号：2 次{Environment.NewLine}其他账户：小号 1 次", settings.CompletedRunCountText);
            settings.ResetProgressCommand.Execute(null);
            var changes = new JObject();
            settings.CollectChanges(changes);
            Assert.NotEmpty(changes.Value<string>(PuloniaSoloTaskExecutor.BossRewardCountResetParameter)!);
            Assert.Equal(2, await reopened.ReadBossRewardCountAsync(accountA, "plan", "task", ""));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
