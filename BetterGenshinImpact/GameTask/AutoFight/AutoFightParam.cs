using BetterGenshinImpact.GameTask.AutoFight.Strategy;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.Model;
using BetterGenshinImpact.Service;

namespace BetterGenshinImpact.GameTask.AutoFight;






public class AutoFightParam : BaseTaskParam
{
    /// <summary>
    /// Configure root. Parameter classes can be directly new by scripts and interfaces. No creator can pass the configuration and temporarily read the configuration root (see section 5 of task-context-removal.md).
    /// </summary>
    private static AllConfig Config => ConfigService.Config!;

    /// <summary>
    /// The fixed name of the automatic combo (LLM behavior tree) strategy; this name does not correspond to any strategy file.
    /// Routed by ComboCombatTaskFactory to AutoComboRunTask on hit and reuses this name as CombatStrategyPath
    /// </summary>
    public const string ComboStrategyName = "Automatic combo (experimental)";

    public class FightFinishDetectConfig
    {
        public bool FastCheckEnabled = false;
        public string FastCheckParams = "";
        public bool CheckAfterSwitchAvatar = false;
        public string CheckEndDelay = "";
        public string BeforeDetectDelay = "";
        public bool RotateFindEnemyEnabled = false;
        public bool SkipFightEndCheckWhenEnemyVisible = false;
        public double BlockCheckBeforeBattleSeconds = 0;
        public bool PaimonEndCheckEnabled = true;
        public double PaimonEndCheckDelay = 0.075;
    }

    public AutoFightParam(string path, AutoFightConfig autoFightConfig) : base(null)
    {
        CombatStrategyPath = path;
        ApplyConfig(autoFightConfig);
    }

    public FightFinishDetectConfig FinishDetectConfig { get; set; } = new();

    public string CombatStrategyPath { get; set; }

    public bool FightFinishDetectEnabled { get; set; } = false;
    public bool PickDropsAfterFightEnabled { get; set; } = true;
    public int PickDropsAfterFightSeconds { get; set; } = 15;
    public int BattleThresholdForLoot { get; set; } = -1;
    public int Timeout { get; set; } = 120;

    public bool KazuhaPickupEnabled = true;
    public string ActionSchedulerByCd = "";
    public string KazuhaPartyName;
    public string OnlyPickEliteDropsMode = "";
    public string GuardianAvatar { get; set; } = string.Empty;
    public bool GuardianCombatSkip { get; set; } = false;
    public bool GuardianAvatarHold = false;
    
    public bool CheckBeforeBurst { get; set; } = false;
    public bool IsFirstCheck { get; set; } = true;    
    public int RotaryFactor { get; set; } = 10;
    public bool BurstEnabled { get; set; } = false;
    
    public bool QinDoublePickUp { get; set; } = false;
    public static bool SwimmingEnabled  { get; set; } = false;
    public bool EnableCombatTargeting { get; set; } = false;
    public int TargetingDetectionInterval { get; set; } = 50;
    public bool DrawRecognitionResults { get; set; } = true;
    public double LockLostWaitTime { get; set; } = 0.5;
    public DamageNumberRecognitionMode DamageNumberRecognitionMode { get; set; } = DamageNumberRecognitionMode.Color;

    /// <summary>
    /// Determine whether to perform post-battle pickup based on experience value
    /// </summary>
    public bool ExpBasedPickupEnabled { get; set; } = false;

    /// <summary>
    /// Public no-argument construct: uses the strategies and settings in the global auto-fight configuration, and behaves exactly the same as <c>AutoFightParam((string?)null)</c>.
    /// Used by parameter JSON deserialization, new() constraints of independent task contracts, and <c>new AutoFightParam()</c> / object initializers in scripts and C#.
    /// </summary>
    public AutoFightParam() : this((string?)null)
    {
    }

    public AutoFightParam(string? strategyName = null) : base(null)
    {
        SetCombatStrategyPath(strategyName);
        SetDefault();
    }

    /// <summary>  
    /// Set combat strategy path
    /// </summary>  
    /// <param name="strategyName">Policy Name</param>  
    public void SetCombatStrategyPath(string? strategyName = null)
    {
        if (string.IsNullOrEmpty(strategyName))
        {
            strategyName = Config.AutoFightConfig.StrategyName;
        }

        CombatStrategyPath = CombatStrategyResolver.Parse(strategyName).Path;
    }

    /// <summary>
    /// Parses the policy file path, detects .json first, and falls back to .txt if it fails; it also supports automatic selection, combos, and keyboard and mouse recording.
    /// </summary>
    /// <param name="strategyName">Policy name, canonical reference value, or absolute path. </param>
    /// <returns>Full path and type identifier (json/txt/combo/keymouse). </returns>
    public static (string path, string type) ResolveStrategyPath(string strategyName)
    {
        var strategy = CombatStrategyResolver.Parse(strategyName);
        return (strategy.Path, strategy.Kind switch
        {
            CombatStrategyKind.Json => "json",
            CombatStrategyKind.Combo => "combo",
            CombatStrategyKind.KeyMouse => "keymouse",
            _ => "txt",
        });
    }

    public void SetDefault()
    {
        ApplyConfig(Config.AutoFightConfig);
    }

    private void ApplyConfig(AutoFightConfig autoFightConfig)
    {
        Timeout = autoFightConfig.Timeout;
        FightFinishDetectEnabled = autoFightConfig.FightFinishDetectEnabled;
        PickDropsAfterFightEnabled = autoFightConfig.PickDropsAfterFightEnabled;
        PickDropsAfterFightSeconds = autoFightConfig.PickDropsAfterFightSeconds;
        KazuhaPickupEnabled = autoFightConfig.KazuhaPickupEnabled;
        ActionSchedulerByCd = autoFightConfig.ActionSchedulerByCd;

        FinishDetectConfig.FastCheckEnabled = autoFightConfig.FinishDetectConfig.FastCheckEnabled;
        FinishDetectConfig.FastCheckParams = autoFightConfig.FinishDetectConfig.FastCheckParams;
        FinishDetectConfig.CheckAfterSwitchAvatar = autoFightConfig.FinishDetectConfig.CheckAfterSwitchAvatar;
        FinishDetectConfig.CheckEndDelay = autoFightConfig.FinishDetectConfig.CheckEndDelay;
        FinishDetectConfig.BeforeDetectDelay = autoFightConfig.FinishDetectConfig.BeforeDetectDelay;
        FinishDetectConfig.RotateFindEnemyEnabled = autoFightConfig.FinishDetectConfig.RotateFindEnemyEnabled;
        FinishDetectConfig.SkipFightEndCheckWhenEnemyVisible = autoFightConfig.FinishDetectConfig.SkipFightEndCheckWhenEnemyVisible;
        FinishDetectConfig.BlockCheckBeforeBattleSeconds = autoFightConfig.FinishDetectConfig.BlockCheckBeforeBattleSeconds;
        FinishDetectConfig.PaimonEndCheckEnabled = autoFightConfig.FinishDetectConfig.PaimonEndCheckEnabled;
        FinishDetectConfig.PaimonEndCheckDelay = autoFightConfig.FinishDetectConfig.PaimonEndCheckDelay;

        KazuhaPartyName = autoFightConfig.KazuhaPartyName;
        OnlyPickEliteDropsMode = autoFightConfig.OnlyPickEliteDropsMode;
        BattleThresholdForLoot = autoFightConfig.BattleThresholdForLoot ?? BattleThresholdForLoot;

        GuardianAvatar = autoFightConfig.GuardianAvatar;
        GuardianCombatSkip = autoFightConfig.GuardianCombatSkip;
        GuardianAvatarHold = autoFightConfig.GuardianAvatarHold;
        BurstEnabled = autoFightConfig.BurstEnabled;
        CheckBeforeBurst = autoFightConfig.FinishDetectConfig.CheckBeforeBurst;
        IsFirstCheck = autoFightConfig.FinishDetectConfig.IsFirstCheck;
        RotaryFactor = autoFightConfig.FinishDetectConfig.RotaryFactor;
        SwimmingEnabled = autoFightConfig.SwimmingEnabled;
        QinDoublePickUp = autoFightConfig.QinDoublePickUp;
        EnableCombatTargeting = autoFightConfig.EnableCombatTargeting;
        TargetingDetectionInterval = autoFightConfig.TargetingDetectionInterval;
        DrawRecognitionResults = autoFightConfig.DrawRecognitionResults;
        LockLostWaitTime = autoFightConfig.LockLostWaitTime;
        DamageNumberRecognitionMode = autoFightConfig.DamageNumberRecognitionMode;
        ExpBasedPickupEnabled = autoFightConfig.ExpBasedPickupEnabled;
    }
}
