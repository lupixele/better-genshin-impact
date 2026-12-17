using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.AutoEat;
using BetterGenshinImpact.GameTask.AutoFight;
using BetterGenshinImpact.Service;
using CommunityToolkit.Mvvm.ComponentModel;
using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace BetterGenshinImpact.Core.Config;

public enum RecoverTiming
{
    AnyWaypoint,
    OnlyTeleport,
    Never
}

/// <summary>
/// Migrated from the old field OnlyInTeleportRecover to the shared method of the RecoverTiming enumeration
/// </summary>
internal static class RecoverTimingMigration
{
    public static RecoverTiming Migrate(bool onlyInTeleportRecover)
        => onlyInTeleportRecover ? RecoverTiming.OnlyTeleport : RecoverTiming.AnyWaypoint;
}

[Serializable]
public partial class PathingPartyConfig : ObservableObject
{
    // Configure whether to enable it. If not enabled, the conditional configuration in map tracking will be used.
    [ObservableProperty]
    private bool _enabled = true;
    
    // Whether to enable automatic picking
    [ObservableProperty]
    private bool _autoPickEnabled = true;
    // Switch to team name
    [ObservableProperty]
    private string _partyName = string.Empty;

    [JsonIgnore]
    public bool SkipPartySwitch { get; set; }

    /// <summary>
    /// Only set by Pulonia shared settings at runtime: team name, walking position and survival position are selected according to the map tracking condition configuration,
    /// The remaining fields (combat, rush, pickup, food, recovery time) maintain the values ​​of this configuration. The old scheduler's <see cref="Enabled"/>=false still falls back completely.
    /// </summary>
    [JsonIgnore]
    public bool PartyByCondition { get; set; }
    
    // Whether to go to the Xumi Seven Heavens Statue before switching teams
    [ObservableProperty]
    private bool _isVisitStatueBeforeSwitchParty = false;
        
    // Main walking tracking character number
    [ObservableProperty]
    private string _mainAvatarIndex = string.Empty;

    // [Shield Horn] Character number that uses elemental combat skills
    [ObservableProperty]
    private string _guardianAvatarIndex = string.Empty;

    // [Shield Horn] Time interval for using elemental combat skills (s)
    [ObservableProperty]
    private string _guardianElementalSkillSecondInterval = string.Empty;

    // [Shield Horn] How to use elemental combat skills long press/short press
    [ObservableProperty]
    private bool _guardianElementalSkillLongPress = false;

    // //Normal_attack configures which position
    // [ObservableProperty]
    // private string _normalAttackAvatarIndex = string.Empty;
    //
    // // elemental_skill configuration number
    // [ObservableProperty]
    // private string _elementalSkillAvatarIndex = string.Empty;

    // // hydro_collect configuration number
    // [ObservableProperty]
    // private string _hydroCollectAvatarIndex = string.Empty;
    //
    // // electro_collect configuration number
    // [ObservableProperty]
    // private string _electroCollectAvatarIndex = string.Empty;
    //
    // // anemo_collect configuration number
    // [ObservableProperty]
    // private string _anemoCollectAvatarIndex = string.Empty;

    [JsonIgnore]
    public List<string> AvatarIndexList { get; } = ["", "1", "2", "3", "4"];

    // Only resurrected when teleporting
    [ObservableProperty]
    private bool _onlyInTeleportRecover = false;

    // Low HP Recovery Timing
    private RecoverTiming? _recoverTiming;

    public RecoverTiming RecoverTiming
    {
        get
        {
            if (_recoverTiming is null)
            {
                // Automatic migration from old fields on first read
                _recoverTiming = RecoverTimingMigration.Migrate(_onlyInTeleportRecover);
            }
            return _recoverTiming.Value;
        }
        set => SetProperty(ref _recoverTiming, value);
    }

    //Allow this map tracking configuration to be used in jsScript scripts
    [ObservableProperty]
    private bool _jsScriptUseEnabled = true;
    
    //Allows the combat strategy in this tracking configuration to be used when calling automatic combat tasks in this scheduler (usually in a JS script)
    [ObservableProperty]
    private bool _soloTaskUseFightEnabled = true;
    
    //Don't Run at Time
    [ObservableProperty] 
    private string _skipDuring = "";
    
    // The time interval between using props
    [ObservableProperty]
    private int _useGadgetIntervalMs = 0;

    // Enable automatic exit after entering the plot
    [ObservableProperty]
    private bool _autoSkipEnabled = true;
    
    // Auto sprint enabled
    [ObservableProperty]
    private bool _autoRunEnabled = true;
    
    // Enable automatic medication taking
    [ObservableProperty]
    private bool _autoEatEnabled = false;

    /// <summary>
    /// Automatically eat food configuration
    /// For use by JS scripts
    /// </summary>
    [ObservableProperty]
    private AutoEatConfig _autoEatConfig = new();

    //Whether to hide during continuous execution
    [ObservableProperty]
    private bool _hideOnRepeat = false;
    
    //Cycle Settings
    [ObservableProperty]
    private PathingPartyTaskCycleConfig _taskCycleConfig = new();
    
    //Enable automatic combat configuration
    [ObservableProperty]
    private bool _autoFightEnabled = true;

    [ObservableProperty]
    private AutoFightConfig _autoFightConfig = new();
    // General critical distance for rushing (meters). When the node is smaller than this distance, the approach/switching mode is triggered.
    [ObservableProperty]
    private int _distance = 45;

    /// <summary>
    /// Approach stopping distance (meters), forced to be less than or equal to <see cref="Distance"/>, the value of Distance is automatically used when crossing the boundary.
    /// </summary>
    [ObservableProperty]
    private int _approachStopDistance = 25;

    partial void OnDistanceChanged(int value)
    {
        if (ApproachStopDistance > value)
        {
            ApproachStopDistance = value;
        }
        if (MwkJumpFlyDistance <= value)
        {
            MwkJumpFlyDistance = value + 1;
        }
    }

    partial void OnApproachStopDistanceChanged(int value)
    {
        if (value > Distance)
        {
            _approachStopDistance = Distance;
        }
    }

    partial void OnMwkJumpFlyDistanceChanged(int value)
    {
        if (value <= Distance)
        {
            MwkJumpFlyDistance = Distance + 1;
        }
    }

    /// <summary>
    /// Instructions for selecting characters on the road:
    /// - Empty selection (""): No rushing action, only normal running map
    /// - Select a specific character: only use the rush logic of that character
    /// - Select "Auto": Give priority to using the walking position (MainAvatarIndex) character running map. If the walking position does not support rushing, try to use other characters in the team in the order of the support list.
    /// Supported character list: Mavica, Varesa, Xianyun, Sandone, Chaska, Wanderer, Ifa, Xinonen, Falga, Yelan
    /// </summary>
    [JsonIgnore]
    public List<string> HurryOnAvatarList { get; } = ["","automatic","Mavica","Varesa","Xianyun","sandonie","Chaska","wanderer","ifa","Xinonen","Falga","night orchid"];

    [JsonIgnore]
    public List<string> TravelModeList { get; } = ["Accurate approach","Continuously rushing"];

    [ObservableProperty]
    private string _hurryOnAvatar = "";

    /// <summary>
    /// Override the rush frame interval (ms), default 100. It takes effect when there is a valid character in a hurry. The effective range is 1-150, which exceeds automatic clamping.
    /// When the character on the road is Varesha, the upper limit is forced to 50ms (the E window detection of Night Soul Rush relies on high-frequency frames, and larger values ​​will not take effect).
    /// </summary>
    [ObservableProperty]
    private int _hurryOnFrameInterval = 100;

    [ObservableProperty]
    private string _travelMode = "Accurate approach";

    /// <summary>
    /// Cut off people walking when approaching a node
    /// </summary>
    [ObservableProperty]
    private bool _switchToWalkEnabled = false;

    /// <summary>
    /// Mavica jump switch
    /// </summary>
    [ObservableProperty]
    private bool _mwkJumpFlyEnabled = true;

    /// <summary>
    /// Mavica's jumping activation distance (meters) must be greater than <see cref="Distance"/>. When crossing the boundary, the value of Distance+1 is automatically used.
    /// </summary>
    [ObservableProperty]
    private int _mwkJumpFlyDistance = 75;

    /// <summary>
    /// Jump interval (seconds), Xianyun uses 1/2 of its value
    /// </summary>
    [ObservableProperty]
    private double _mwkJumpFlyIntervalSeconds = 1;

    /// <summary>
    /// Mavica disables sprinting in the car. If Mavica has 0 life, check it as appropriate to save night soul points.
    /// </summary>
    [ObservableProperty]
    private bool _mwkDisableSprintEnabled = false;

    /// <summary>
    /// Extra dashes before jumping. Mavica with 6 lives is optional. Each time you get into the car, the first few jumps will be changed to sprint jumps. The speed is faster and the night soul value consumption is higher. 3 times are recommended.
    /// 0 means no dash jump is used.
    /// </summary>
    [ObservableProperty]
    private int _mwkJumpFlySprintCount = 0;

    public static PathingPartyConfig BuildDefault()
    {
        // Runtime fallback configuration remains disabled, ensuring continued use of map tracking conditions and independent battle configurations
        // The static method of the data class does not have a creator that can pass parameters and temporarily read the configuration root (see section 5 of task-context-removal.md)
        var pathingConditionConfig = ConfigService.Config!.PathingConditionConfig;
        return new PathingPartyConfig
        {
            Enabled = false,
            AutoFightEnabled = false,
            OnlyInTeleportRecover = pathingConditionConfig.OnlyInTeleportRecover,
            RecoverTiming = pathingConditionConfig.RecoverTiming,
            UseGadgetIntervalMs = pathingConditionConfig.UseGadgetIntervalMs,
            AutoEatEnabled = pathingConditionConfig.AutoEatEnabled
        };
    }
}
