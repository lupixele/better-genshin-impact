using System.Reflection;
using System.Text.Json;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.AutoBoss;
using BetterGenshinImpact.GameTask.AutoDomain;
using BetterGenshinImpact.GameTask.Common.Resin;
using BetterGenshinImpact.Service;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.ResinTests;

/// <summary>Verify migration of global configuration old JSON, new configuration defaults, and migration idempotence. </summary>
public sealed class ResinConfigMigrationTests
{

    /// <summary>After the global configuration containing only the old fields is read and migrated, the gears, targets, and supplementary switches conform to the old field mappings. </summary>
    [Fact]
    public void LegacyAllConfigJson_MigratesEveryTask()
    {
        const string json = """
        {
          "autoDomainConfig": { "specifyResinUse": true, "originalResinUseCount": 0,
            "originalResin20UseCount": 0, "originalResin40UseCount": 3, "condensedResinUseCount": 2 },
          "autoStygianOnslaughtConfig": { "specifyResinUse": true, "originalResinUseCount": 4,
            "condensedResinUseCount": 2, "transientResinUseCount": 1, "fragileResinUseCount": 3 },
          "autoBossConfig": { "useTransientResin": true, "useFragileResin": true,
            "specifyRunCount": false, "runCount": 6 },
          "autoLeyLineOutcropConfig": { "isResinExhaustionMode": true, "openModeCountMin": true,
            "count": 9, "useTransientResin": true, "useFragileResin": false }
        }
        """;
        var config = JsonSerializer.Deserialize<AllConfig>(json, ConfigService.JsonOptions)!;
        MigrateReadResult(config);
        Assert.Equal(ResinUsageLegacyMapper.FromDomain(true, 0, 2, 0, 0, 0, 3, out _), config.AutoDomainConfig.ResinUsage);
        Assert.Equal(ResinUsageLegacyMapper.FromStygian(true, 4, 2, 1, 3), config.AutoStygianOnslaughtConfig.ResinUsage);
        Assert.Equal(ResinUsageLegacyMapper.FromBoss(false, 6, true, true), config.AutoBossConfig.ResinUsage);
        Assert.Equal(ResinUsageLegacyMapper.FromLeyLine(true, true, 9, true, false), config.AutoLeyLineOutcropConfig.ResinUsage);
        var restored = JsonSerializer.Deserialize<AllConfig>(JsonSerializer.Serialize(config, ConfigService.JsonOptions), ConfigService.JsonOptions)!;
        MigrateReadResult(restored);
        Assert.Equal(config.AutoDomainConfig.ResinUsage, restored.AutoDomainConfig.ResinUsage);
        Assert.Equal(config.AutoBossConfig.ResinUsage, restored.AutoBossConfig.ResinUsage);
    }

    /// <summary>The existing unified setting takes precedence over the old field, and repeated migration will not replace its reference. </summary>
    [Fact]
    public void Migration_PreservesNewValuesAndIsIdempotent()
    {
        var config = JsonSerializer.Deserialize<AllConfig>("""
        { "autoDomainConfig": { "specifyResinUse": true, "originalResinUseCount": 99,
            "resinUsage": { "mode": "RunCount", "runCount": 6,
              "allowed": { "original": true }, "originalTier": "Only20" } } }
        """, ConfigService.JsonOptions)!;
        var usage = config.AutoDomainConfig.ResinUsage!;
        MigrateReadResult(config);
        Assert.Same(usage, config.AutoDomainConfig.EnsureResinUsage());
        Assert.Equal(ResinUsageMode.RunCount, usage.Mode);
        Assert.Equal(6, usage.RunCount);
        Assert.Equal(OriginalResinTier.Only20, usage.OriginalTier);
        config.AutoDomainConfig.OriginalResinUseCount = 88;
        config.AutoDomainConfig.MigrateLegacyResinUsage();
        Assert.Same(usage, config.AutoDomainConfig.ResinUsage);
        Assert.Equal(0, usage.Counts.Original);
    }

    /// <summary>Configurations not created by the configuration service can be migrated lazily, and mixed gears hidden in non-specified modes will not affect the current gear. </summary>
    [Fact]
    public void EnsureResinUsage_MigratesOnDemandAndIgnoresInactiveTier()
    {
        var domain = new AutoDomainConfig { SpecifyResinUse = false, OriginalResinUseCount = 4,
            OriginalResin20UseCount = 2, OriginalResin40UseCount = 3 };
        var usage = domain.EnsureResinUsage();
        Assert.Equal(9, usage.Counts.Original);
        Assert.Equal(OriginalResinTier.Default, usage.OriginalTier);
        Assert.Same(usage, domain.EnsureResinUsage());
        domain.ResinUsage = null;
        domain.SpecifyResinUse = true;
        Assert.Equal(OriginalResinTier.Default, domain.EnsureResinUsage().OriginalTier);
        Assert.Equal(9, domain.ResinUsage!.Counts.Original);
    }

    /// <summary>The old supplementary switch of the leader will still be retained after it is turned off for the specified number of times, and the original lower limit linkage will continue to take effect. </summary>
    [Fact]
    public void BossConfig_DoesNotClearSupplementSwitches()
    {
        var config = new AutoBossConfig { SpecifyRunCount = true, UseTransientResin = true, UseFragileResin = true };
        config.SpecifyRunCount = false;
        Assert.True(config.UseTransientResin);
        Assert.True(config.UseFragileResin);
        config.RunCount = 0;
        Assert.Equal(1, config.RunCount);
        var usage = config.EnsureResinUsage();
        Assert.Equal(ResinUsageMode.Exhaust, usage.Mode);
        Assert.True(usage.Allowed.Transient);
        Assert.True(usage.Allowed.Fragile);
    }

    /// <summary>Call Read. The migration function common to each return branch does not read or write the actual user configuration. </summary>
    private static void MigrateReadResult(AllConfig config)
    {
        var migrate = typeof(ConfigService).GetMethod("MigrateLegacyConfig", BindingFlags.Static | BindingFlags.NonPublic)!;
        Assert.Same(config, migrate.Invoke(null, [config]));
    }
}
