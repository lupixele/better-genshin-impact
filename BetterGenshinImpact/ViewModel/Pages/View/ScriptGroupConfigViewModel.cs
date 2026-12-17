using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Script.Group;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Threading.Tasks;
using Windows.System;
using Wpf.Ui.Violeta.Controls;

namespace BetterGenshinImpact.ViewModel.Pages.View;

public partial class ScriptGroupConfigViewModel : ObservableObject, IViewModel
{
    /// <summary>
    /// Whether to display walking, combat and food settings; the Shell node only displays the Shell configuration.
    /// </summary>
    [ObservableProperty]
    private bool _showPathingSettings = true;

    /// <summary>
    /// Whether to display Shell execution configuration.
    /// </summary>
    [ObservableProperty]
    private bool _showShellSettings = true;

    /// <summary>
    /// Whether to display the period and period settings of the old scheduler.
    /// </summary>
    [ObservableProperty]
    private bool _showLegacySchedulingSettings = true;

    /// <summary>
    /// Whether to display the inline title bar; closed when embedding a Pulonia dialog box with a title bar.
    /// </summary>
    [ObservableProperty]
    private bool _showTitleBar = true;

    /// <summary>
    /// Whether to use Pulonia's process timeout semantics.
    /// </summary>
    [ObservableProperty]
    private bool _isPulonia;

    [ObservableProperty]
    private AutoFightViewModel _autoFightViewModel;

    [ObservableProperty]
    private ScriptGroupConfig _scriptGroupConfig;

    [ObservableProperty]
    private PathingPartyConfig _pathingConfig;

    [ObservableProperty]
    private ShellConfig _shellConfig;

    [ObservableProperty]
    private bool _enableShellConfig;
    [ObservableProperty]
    private ObservableCollection<KeyValuePair<string, string>> _onlyPickEliteDropsSource  = new()
    {
        new KeyValuePair<string, string>("Closed", "Turn off features"),
        new KeyValuePair<string, string>("AllowAutoPickupForNonElite", "Non-elites are allowed to pick up automatically"),
        new KeyValuePair<string, string>("DisableAutoPickupForNonElite", "Non-elites turn off automatic pickup")
    };    
    [ObservableProperty]
    private ObservableCollection<KeyValuePair<RecoverTiming, string>> _recoverTimingSource = new()
    {
        new KeyValuePair<RecoverTiming, string>(RecoverTiming.AnyWaypoint, "any waypoint"),
        new KeyValuePair<RecoverTiming, string>(RecoverTiming.OnlyTeleport, "Only at teleport point"),
        new KeyValuePair<RecoverTiming, string>(RecoverTiming.Never, "No reply"),
    };
    public ScriptGroupConfigViewModel(AllConfig config, ScriptGroupConfig scriptGroupConfig)
    {
        ScriptGroupConfig = scriptGroupConfig;
        PathingConfig = scriptGroupConfig.PathingConfig;
        PathingConfig.PropertyChanged += OnPathingConfigPropertyChanged;
        AutoFightViewModel = new AutoFightViewModel(config);
        ShellConfig = scriptGroupConfig.ShellConfig;
        EnableShellConfig = scriptGroupConfig.EnableShellConfig;
    }

    // When the character on the road is Auto or Mavica, jump-related configurations are displayed.
    public bool IsHurryOnMwkOrAuto => PathingConfig.HurryOnAvatar is "automatic" or "Mavica";

    // When the character on the road is Auto/Mavica/Xianyun, the jump interval configuration is displayed.
    public bool IsHurryOnMwkOrAutoOrXianyun => PathingConfig.HurryOnAvatar is "automatic" or "Mavica" or "Xianyun";

    // Jump activation distance: only displayed when the character is Auto/Mavica and jump is enabled
    public bool IsJumpFlyDistanceVisible => IsHurryOnMwkOrAuto && PathingConfig.MwkJumpFlyEnabled;

    // Extra number of sprints before jumping: only displayed when the character is Auto/Mavica and jumping is enabled
    public bool IsJumpFlySprintCountVisible => IsHurryOnMwkOrAuto && PathingConfig.MwkJumpFlyEnabled;

    // Mavica disables sprinting in the car: only shown when the character is Auto/Mavica
    public bool IsDisableSprintVisible => IsHurryOnMwkOrAuto;

    // Cutting people on foot: only displayed when the character is automatic or a character with this option actually applied (Mavica/Xinonen)
    public bool IsSwitchToWalkVisible => PathingConfig.HurryOnAvatar is "automatic" or "Mavica" or "Xinonen";

    // Close parking distance: only displayed when the character is automatic or has close parking logic (Xianyun/Falga does not have this logic)
    public bool IsApproachStopDistanceVisible => PathingConfig.HurryOnAvatar is "automatic"
        or "Mavica" or "Xinonen" or "sandonie" or "Chaska" or "ifa" or "wanderer" or "night orchid";

    private void OnPathingConfigPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PathingPartyConfig.HurryOnAvatar) or nameof(PathingPartyConfig.MwkJumpFlyEnabled))
        {
            OnPropertyChanged(nameof(IsHurryOnMwkOrAuto));
            OnPropertyChanged(nameof(IsHurryOnMwkOrAutoOrXianyun));
            OnPropertyChanged(nameof(IsJumpFlyDistanceVisible));
            OnPropertyChanged(nameof(IsJumpFlySprintCountVisible));
            OnPropertyChanged(nameof(IsDisableSprintVisible));
            OnPropertyChanged(nameof(IsSwitchToWalkVisible));
            OnPropertyChanged(nameof(IsApproachStopDistanceVisible));
        }
    }

    [RelayCommand]
    private void OnStrategyDropDownOpened(string type)
    {
        AutoFightViewModel.OnStrategyDropDownOpened(type);
    }

    [RelayCommand]
    public void OnOpenLocalScriptRepo()
    {
        AutoFightViewModel.OnOpenLocalScriptRepo();
    }
    [RelayCommand]
    public void OnGetExecutionOrder()
    {
        var index = _pathingConfig.TaskCycleConfig.GetExecutionOrder();
        if (index == -1)
        {
            Toast.Error("Calculation failed, please check the parameters!");
        }
        else
        {
            Toast.Success("The current execution sequence number is:"+index);
        }
    }

    [RelayCommand]
    public void OnOpenFightFolder()
    {
        AutoFightViewModel.OnOpenFightFolder();
    }
    
    [RelayCommand]
    private void OnAutoFightEnabledChecked()
    {
        PathingConfig.Enabled = true;
    }

    [RelayCommand]
    private async Task OnGoToAutoEatUrlAsync()
    {
        await Launcher.LaunchUriAsync(new Uri("https://www.bettergi.com/dev/js/dispatcher.html#autoeat-自动吃食物"));
    }
}
