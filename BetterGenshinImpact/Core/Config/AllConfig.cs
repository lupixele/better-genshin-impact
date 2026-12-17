using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.AutoDomain;
using BetterGenshinImpact.GameTask.AutoBoss;
using BetterGenshinImpact.GameTask.AutoCombo.ComboBuild;
using BetterGenshinImpact.GameTask.AutoFight;
using BetterGenshinImpact.GameTask.AutoFishing;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation;
using BetterGenshinImpact.GameTask.AutoPick;
using BetterGenshinImpact.GameTask.AutoSkip;
using BetterGenshinImpact.GameTask.AutoWood;
using BetterGenshinImpact.GameTask.AutoMusicGame;
using BetterGenshinImpact.GameTask.QuickTeleport;
using BetterGenshinImpact.Service.Notification;
using CommunityToolkit.Mvvm.ComponentModel;
using Fischless.GameCapture;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.AutoTrackPath;
using BetterGenshinImpact.GameTask.AutoArtifactSalvage;
using BetterGenshinImpact.GameTask.AutoStygianOnslaught;
using BetterGenshinImpact.GameTask.GetGridIcons;
using BetterGenshinImpact.GameTask.AutoEat;
using BetterGenshinImpact.GameTask.AutoLeyLineOutcrop;
using BetterGenshinImpact.GameTask.AutoCook;
using BetterGenshinImpact.GameTask.MapMask;
using BetterGenshinImpact.GameTask.SkillCd;
using BetterGenshinImpact.GameTask.UseRedeemCode;

namespace BetterGenshinImpact.Core.Config;

/// <summary>
///     Better Genshin Impact configuration
/// </summary>
[Serializable]
public partial class AllConfig : ObservableObject
{
    /// <summary>
    ///     How to capture windows
    /// </summary>
    [ObservableProperty]
    private string _captureMode = CaptureModes.BitBlt.ToString();

    /// <summary>
    ///     Detailed error log
    /// </summary>
    [ObservableProperty]
    private bool _detailedErrorLogs;

    /// <summary>
    ///     Do not display the latest version of the new version prompt
    /// </summary>
    [ObservableProperty]
    private string _notShowNewVersionNoticeEndVersion = "";

    /// <summary>
    ///     Trigger firing frequency (ms)
    /// </summary>
    [ObservableProperty]
    private int _triggerInterval = 50;

    /// <summary>
    ///     WGC V2 frame rate upper limit (milliseconds, that is, the minimum update interval, limits the DWM push frame frequency to reduce GPU usage)
    ///     0 = Disable current limiting (default); only takes effect on Windows 11 24H2 and above systems
    /// </summary>
    [ObservableProperty]
    private int _wgcMinUpdateIntervalMs;

    /// <summary>
    ///     WGC V2 uses CPU color conversion (BGRA→BGR done by CPU CvtColor)
    ///     Off by default = GPU compute shader packs BGR24 (smaller readback, zero CPU conversion); takes effect after restarting capture
    /// </summary>
    [ObservableProperty]
    private bool _wgcV2UseCpuConvert;

    // /// <summary>
    // /// WGC uses bitmap caching
    // /// Under high frame rate conditions, it may cause lagging.
    // /// Yun Yuanshen may have a black screen
    // /// </summary>
    // [ObservableProperty]
    // private bool _wgcUseBitmapCache = true;

    /// <summary>
    /// Automatically fix the problem that the BitBlt screenshot method is not available under Win11
    /// </summary>
    [ObservableProperty]
    private bool _autoFixWin11BitBlt = true;

    // /// <summary>
    // /// Device used for inference
    // /// </summary>
    // [ObservableProperty]
    // private string _inferenceDevice = "CPU";

    [ObservableProperty]
    private List<ValueTuple<string, int, string, string>> _nextScheduledTask = [];
    
    /// <summary>
    /// Disable keyboard and mouse monitoring, need to restart
    /// </summary>
    [ObservableProperty]
    private bool _disableInputMonitor = false;

    /// <summary>
    /// When executing tasks continuously, execution starts from this task
    /// </summary>
    [JsonIgnore]
    public string NextScriptGroupName { get; set; }= string.Empty;
    
    /// <summary>
    /// Configuration selected for one-stop use
    /// </summary>
    [ObservableProperty]
    private string _selectedOneDragonFlowConfigName = string.Empty;

    /// <summary>
    ///     Mask window configuration
    /// </summary>
    public MaskWindowConfig MaskWindowConfig { get; set; } = new();

    /// <summary>
    ///     Common configuration
    /// </summary>
    public CommonConfig CommonConfig { get; set; } = new();

    /// <summary>
    ///     Genshin Impact startup configuration
    /// </summary>
    public GenshinStartConfig GenshinStartConfig { get; set; } = new();

    /// <summary>
    ///     Automatic pickup configuration
    /// </summary>
    public AutoPickConfig AutoPickConfig { get; set; } = new();

    /// <summary>
    ///     Automatic plot configuration
    /// </summary>
    public AutoSkipConfig AutoSkipConfig { get; set; } = new();

    /// <summary>
    ///     Automatic fishing configuration
    /// </summary>
    public AutoFishingConfig AutoFishingConfig { get; set; } = new();

    /// <summary>
    ///     Automatic combo configuration
    /// </summary>
    public AutoComboBuildConfig AutoComboBuildConfig { get; set; } = new();

    /// <summary>
    ///     Quick transfer configuration
    /// </summary>
    public QuickTeleportConfig QuickTeleportConfig { get; set; } = new();

    /// <summary>
    ///     Automatic card playing configuration
    /// </summary>
    public AutoGeniusInvokationConfig AutoGeniusInvokationConfig { get; set; } = new();

    /// <summary>
    ///     Automatic logging configuration
    /// </summary>
    public AutoWoodConfig AutoWoodConfig { get; set; } = new();

    /// <summary>
    ///     Automatic combat configuration
    /// </summary>
    public AutoFightConfig AutoFightConfig { get; set; } = new();

    /// <summary>
    ///     Automatic music configuration - Qianyin Yaji
    /// </summary>
    public AutoMusicGameConfig AutoMusicGameConfig { get; set; } = new();

    /// <summary>
    ///     Automatic secret realm configuration
    /// </summary>
    public AutoDomainConfig AutoDomainConfig { get; set; } = new();

    /// <summary>
    ///     Auto Boss Hunt Settings
    /// </summary>
    public AutoBossConfig AutoBossConfig { get; set; } = new();
    
    
    /// <summary>
    ///     Automatic secret realm configuration
    /// </summary>
    public AutoStygianOnslaughtConfig AutoStygianOnslaughtConfig { get; set; } = new();

    /// <summary>
    ///     Automatically decompose holy relic configuration
    /// </summary>
    public AutoArtifactSalvageConfig AutoArtifactSalvageConfig { get; set; } = new();

    /// <summary>
    ///     Automatic medication configuration
    /// </summary>
    public AutoEatConfig AutoEatConfig { get; set; } = new();

    /// <summary>
    ///     Automatic Leyline Flower Configuration
    /// </summary>
    public AutoLeyLineOutcropConfig AutoLeyLineOutcropConfig { get; set; } = new();

    public AutoCookConfig AutoCookConfig { get; set; } = new();
    
    /// <summary>
    ///   Map Overlay
    /// </summary>
    public MapMaskConfig MapMaskConfig { get; set; } = new();

    /// <summary>
    /// Skill CD Tips
    /// </summary>
    public SkillCdConfig SkillCdConfig { get; set; } = new();

    /// <summary>
    /// automatically used
    /// </summary>
    public AutoRedeemCodeConfig AutoRedeemCodeConfig { get; set; } = new();

    /// <summary>
    ///     Intercept item icon configuration
    /// </summary>
    public GetGridIconsConfig GetGridIconsConfig { get; set; } = new();

    /// <summary>
    ///     Macro Settings
    /// </summary>
    public MacroConfig MacroConfig { get; set; } = new();

    /// <summary>
    ///     Key macro global settings (macro content is saved in User/BgiMacro)
    /// </summary>
    public KeyMacroConfig KeyMacroConfig { get; set; } = new();

    public RecordConfig RecordConfig { get; set; } = new();

    /// <summary>
    /// Original piano performance configuration
    /// </summary>
    public MusicConfig MusicConfig { get; set; } = new();

    /// <summary>Genshin Impact’s automatic dubbing configuration shares the configuration persistence mechanism with other modules. </summary>
    public QuestVoiceConfig QuestVoiceConfig { get; set; } = new();

    /// <summary>
    /// Script configuration
    /// </summary>
    public ScriptConfig ScriptConfig { get; set; } = new();

    /// <summary>
    /// Map tracking configuration
    /// </summary>
    public PathingConditionConfig PathingConditionConfig { get; set; } = PathingConditionConfig.Default;

    /// <summary>
    ///     Shortcut key configuration
    /// </summary>
    public HotKeyConfig HotKeyConfig { get; set; } = new();

    /// <summary>
    ///     Notification configuration
    /// </summary>
    public NotificationConfig NotificationConfig { get; set; } = new();

    /// <summary>
    /// Genshin Impact key binding configuration
    /// </summary>
    public KeyBindingsConfig KeyBindingsConfig { get; set; } = new();

    /// <summary>
    /// Other configurations
    /// </summary>
    public OtherConfig OtherConfig { get; set; } = new();

    /// <summary>
    /// Transfer related configuration
    /// </summary>
    public TpConfig TpConfig { get; set; } = new();

    /// <summary>
    /// Developer configuration
    /// </summary>
    public DevConfig DevConfig { get; set; } = new();


    /// <summary>
    /// Hardware Acceleration
    /// </summary>
    public HardwareAccelerationConfig HardwareAccelerationConfig { get; set; } = new();

    /// <summary>
    /// Desktop clone configuration
    /// </summary>
    public ChildSessionConfig ChildSessionConfig { get; set; } = new();

    /// <summary>
    /// Native external access service configuration
    /// </summary>
    public ExternalAccessConfig ExternalAccessConfig { get; set; } = new();

    /// <summary>
    /// Network and proxy settings
    /// </summary>
    public NetworkConfig NetworkConfig { get; set; } = new();

    /// <summary>
    /// Storage settings
    /// </summary>
    public StorageConfig StorageConfig { get; set; } = new();

    /// <summary>
    /// Floating window configuration
    /// </summary>
    public GuideWindowConfig GuideWindowConfig { get; set; } = new();

    /// <summary>
    /// Plug-in and pluggable capability configuration: enabled plug-ins, selected implementation of each pluggable capability
    /// </summary>
    public PluginConfig PluginConfig { get; set; } = new();

    /// <summary>
    /// Callback after any configuration item is changed (set by ConfigService for anti-shake saving)
    /// </summary>
    [JsonIgnore]
    public Action? OnAnyChangedAction { get; set; }

    private ConfigChangeTracker? _changeTracker;

    /// <summary>
    /// Start tracking changes to the entire configuration object graph (including nested objects and collections), with no side effects when called repeatedly
    /// </summary>
    public void InitEvent()
    {
        if (_changeTracker != null)
        {
            return;
        }

        NotificationConfig.PropertyChanged += OnNotificationPropertyChanged;
        _changeTracker = new ConfigChangeTracker(OnConfigChanged);
        _changeTracker.Track(this);
    }

    /// <param name="sender">The object that triggered the change (a subconfiguration, nested object, or collection) </param>
    private void OnConfigChanged(object sender)
    {
        // Real-time triggers read configuration every frame and do not need to be notified here.
        // Clear the old recognition results when switching mask display-related switches. This is done by MaskWindowViewModel subscribing to MaskWindowConfig: the configuration object does not access the running environment.
        OnAnyChangedAction?.Invoke();
    }

    public void OnNotificationPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        NotificationService.Instance().RefreshNotifiers();
    }
}
