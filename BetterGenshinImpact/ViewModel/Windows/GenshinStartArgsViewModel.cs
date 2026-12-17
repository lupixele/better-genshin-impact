using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Service.I18n;
using BetterGenshinImpact.Service.Instance;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace BetterGenshinImpact.ViewModel.Windows;

/// <param name="Mode">Display mode</param>
/// <param name="Title">Name</param>
/// <param name="Description">Description</param>
/// The startup parameters corresponding to <param name="Argument"> are only used to display </param>
public sealed record GenshinDisplayModeOption(GenshinDisplayMode Mode, string Title, string Description, string Argument)
{
    public bool HasArgument => !string.IsNullOrEmpty(Argument);
}

public enum GenshinResolutionKind
{
    /// <summary>
    /// Not specified
    /// </summary>
    None,

    /// <summary>
    /// fixed resolution in list
    /// </summary>
    Fixed,

    /// <summary>
    /// Custom
    /// </summary>
    Custom
}

public sealed record GenshinResolutionOption(GenshinResolutionKind Kind, int Width, int Height, string Title, string Hint)
{
    public bool HasHint => !string.IsNullOrEmpty(Hint);
}

/// <param name="Index">The monitor serial number starting from 1, null means not specifying </param>
public sealed record GenshinMonitorOption(int? Index, string Title);

/// <summary>
/// Start the parameter setting window. Interface options and final parameter strings are synchronized in two directions: changing options will re-splice the parameters, and manually editing parameters will be de-parsed to the options.
/// </summary>
public partial class GenshinStartArgsViewModel : ViewModel
{
    public const string PresetBorderless1080 = "Borderless1080";
    public const string PresetWindowed1080 = "Windowed1080";
    public const string PresetBorderlessNative = "BorderlessNative";

    private const int RecommendedWidth = 1920;
    private const int RecommendedHeight = 1080;

    private readonly GenshinStartConfig _config;
    private readonly IReadOnlyList<DisplayMonitorInfo> _monitors;
    private readonly ObservableCollection<GenshinMonitorOption> _monitorOptions;

    /// <summary>
    /// The changes on one side are being synchronized to the other side, and the attribute change callbacks are ignored during this process.
    /// </summary>
    private bool _syncing;

    /// <summary>
    /// Request to close the window, the parameter indicates whether to save
    /// </summary>
    public event Action<bool>? RequestClose;

    public IReadOnlyList<GenshinDisplayModeOption> DisplayModes { get; }

    public IReadOnlyList<GenshinResolutionOption> Resolutions { get; }

    public ObservableCollection<GenshinMonitorOption> Monitors => _monitorOptions;

    [ObservableProperty]
    private GenshinDisplayModeOption _selectedDisplayMode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustomResolution))]
    private GenshinResolutionOption _selectedResolution;

    [ObservableProperty]
    private double? _customWidth;

    [ObservableProperty]
    private double? _customHeight;

    [ObservableProperty]
    private GenshinMonitorOption _selectedMonitor;

    [ObservableProperty]
    private string _extraArguments = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasArguments))]
    private string _finalArguments = string.Empty;

    /// <summary>
    /// Allow manual editing of final parameters, closed by default
    /// </summary>
    [ObservableProperty]
    private bool _isManualEditEnabled;

    [ObservableProperty]
    private bool _restoreDisplaySettingsAfterLaunch;

    public bool IsCustomResolution => SelectedResolution.Kind == GenshinResolutionKind.Custom;

    public bool HasArguments => !string.IsNullOrWhiteSpace(FinalArguments);

    public bool IsChildSession { get; }

    /// <summary>
    /// Description of the resolution used by the current resolution borderless window default
    /// </summary>
    public string NativeResolutionText
    {
        get
        {
            var monitor = GetTargetMonitor();
            return $"{monitor.Width} × {monitor.Height}";
        }
    }

    public bool IsPresetBorderless1080Active => IsPresetActive(PresetBorderless1080);

    public bool IsPresetWindowed1080Active => IsPresetActive(PresetWindowed1080);

    public bool IsPresetBorderlessNativeActive => IsPresetActive(PresetBorderlessNative);

    /// <summary>
    /// When the width or height of the monitor is consistent with 1080P, the 1080P borderless window covers exactly one direction, which is recommended; otherwise, if the screen is larger, the 1080P window is recommended
    /// </summary>
    public bool IsPresetBorderless1080Recommended
    {
        get
        {
            var monitor = GetTargetMonitor();
            return monitor.Width == RecommendedWidth || monitor.Height == RecommendedHeight;
        }
    }

    public bool IsPresetWindowed1080Recommended => !IsPresetBorderless1080Recommended;

    /// <summary>
    /// Resolution-related reminders will not be displayed when empty.
    /// </summary>
    public string ResolutionWarning { get; private set; } = string.Empty;

    public bool HasResolutionWarning => !string.IsNullOrEmpty(ResolutionWarning);

    /// <summary>
    /// Reminder corresponding one-click correction button copy
    /// </summary>
    public string ResolutionFixText { get; private set; } = string.Empty;

    /// <summary>
    /// Correct display mode and resolution to apply with one click
    /// </summary>
    private (GenshinDisplayMode Mode, int Width, int Height)? _resolutionFix;

    /// <summary>
    /// 16:9 resolutions, from largest to smallest, used to correct for non-16:9 resolutions
    /// </summary>
    private static readonly (int Width, int Height)[] Standard16By9Resolutions =
        [(3840, 2160), (2560, 1440), (1920, 1080), (1600, 900), (1280, 720)];

    public GenshinStartArgsViewModel(GenshinStartConfig config)
    {
        _config = config;
        _monitors = DisplayMonitorHelper.GetMonitors();
        IsChildSession = InstanceBootstrap.Current.Context.InstanceType == BetterGiInstanceType.ChildSession;

        DisplayModes = CreateDisplayModes();
        Resolutions = CreateResolutions(_monitors.First(m => m.IsPrimary || m.Index == 1));
        _monitorOptions = CreateMonitorOptions(_monitors);

        _selectedDisplayMode = DisplayModes[0];
        _selectedResolution = Resolutions[0];
        _selectedMonitor = _monitorOptions[0];
        _restoreDisplaySettingsAfterLaunch = config.RestoreDisplaySettingsAfterLaunch;

        _syncing = true;
        FinalArguments = config.GenshinStartArgs?.Trim() ?? string.Empty;
        _syncing = false;
        LoadOptions(FinalArguments);
    }

    /// <summary>
    /// Summary of startup parameters for home page display
    /// </summary>
    public static string GetSummary(string? arguments)
    {
        if (string.IsNullOrWhiteSpace(arguments))
        {
            return I18nService.Instance.Translate("Not set; uses the in-game display settings");
        }

        var options = GenshinStartArguments.Parse(arguments);
        var parts = new List<string>();
        var mode = CreateDisplayModes().FirstOrDefault(m => m.Mode == options.DisplayMode && m.Mode != GenshinDisplayMode.Default);
        if (mode != null)
        {
            parts.Add(mode.Title);
        }

        if (options.Width != null || options.Height != null)
        {
            parts.Add($"{options.Width?.ToString() ?? "?"} × {options.Height?.ToString() ?? "?"}");
        }

        if (options.Monitor != null)
        {
            parts.Add(string.Format(I18nService.Instance.Translate("Monitor {0}"), options.Monitor));
        }

        if (!string.IsNullOrWhiteSpace(options.ExtraArguments))
        {
            parts.Add(I18nService.Instance.Translate("Other Arguments"));
        }

        return string.Join(" · ", parts);
    }

    partial void OnSelectedDisplayModeChanged(GenshinDisplayModeOption value) => OnOptionsChanged();

    partial void OnSelectedResolutionChanged(GenshinResolutionOption value)
    {
        if (!_syncing && value.Kind == GenshinResolutionKind.Custom && CustomWidth == null && CustomHeight == null)
        {
            // When switching to customization, use the current screen resolution as the initial value to facilitate modifications on this basis.
            var monitor = GetTargetMonitor();
            _syncing = true;
            CustomWidth = monitor.Width;
            CustomHeight = monitor.Height;
            _syncing = false;
        }

        OnOptionsChanged();
    }

    partial void OnCustomWidthChanged(double? value) => OnOptionsChanged();

    partial void OnCustomHeightChanged(double? value) => OnOptionsChanged();

    partial void OnSelectedMonitorChanged(GenshinMonitorOption value)
    {
        OnPropertyChanged(nameof(NativeResolutionText));
        OnPropertyChanged(nameof(IsPresetBorderless1080Recommended));
        OnPropertyChanged(nameof(IsPresetWindowed1080Recommended));
        OnOptionsChanged();
    }

    partial void OnExtraArgumentsChanged(string value) => OnOptionsChanged();

    partial void OnFinalArgumentsChanged(string value)
    {
        if (_syncing)
        {
            return;
        }

        // Manually edit final parameters: reverse parse to interface options, do not write text back, and avoid cursor jumping when typing
        LoadOptions(value);
    }

    [RelayCommand]
    private void ApplyPreset(string? preset)
    {
        var (mode, width, height) = GetPreset(preset);
        if (mode == null)
        {
            return;
        }

        _syncing = true;
        SelectedDisplayMode = DisplayModes.First(m => m.Mode == mode);
        SetResolution(width, height);
        _syncing = false;
        OnOptionsChanged();
    }

    /// <summary>
    /// Plan correction given by resolution reminder
    /// </summary>
    [RelayCommand]
    private void FixResolution()
    {
        if (_resolutionFix is not { } fix)
        {
            return;
        }

        var (mode, width, height) = fix;

        _syncing = true;
        SelectedDisplayMode = DisplayModes.First(m => m.Mode == mode);
        SetResolution(width, height);
        _syncing = false;
        OnOptionsChanged();
    }

    [RelayCommand]
    private void Reset()
    {
        _syncing = true;
        SelectedDisplayMode = DisplayModes[0];
        SelectedResolution = Resolutions[0];
        CustomWidth = null;
        CustomHeight = null;
        SelectedMonitor = _monitorOptions[0];
        ExtraArguments = string.Empty;
        _syncing = false;
        OnOptionsChanged();
    }

    [RelayCommand]
    private void Save()
    {
        _config.GenshinStartArgs = FinalArguments.Trim();
        _config.RestoreDisplaySettingsAfterLaunch = RestoreDisplaySettingsAfterLaunch;
        RequestClose?.Invoke(true);
    }

    [RelayCommand]
    private void Cancel()
    {
        RequestClose?.Invoke(false);
    }

    /// <summary>
    /// Interface option changes: Re-splicing final parameters
    /// </summary>
    private void OnOptionsChanged()
    {
        if (_syncing)
        {
            return;
        }

        _syncing = true;
        FinalArguments = GenshinStartArguments.Build(CurrentOptions());
        _syncing = false;
        RefreshDerivedState();
    }

    /// <summary>
    /// Parse parameter strings into interface options
    /// </summary>
    private void LoadOptions(string arguments)
    {
        var options = GenshinStartArguments.Parse(arguments);
        _syncing = true;
        SelectedDisplayMode = DisplayModes.First(m => m.Mode == options.DisplayMode);
        SetResolution(options.Width, options.Height);
        SelectedMonitor = GetOrAddMonitorOption(options.Monitor);
        ExtraArguments = options.ExtraArguments;
        _syncing = false;
        RefreshDerivedState();
    }

    private GenshinStartOptions CurrentOptions()
    {
        var (width, height) = GetEffectiveResolution();
        return new GenshinStartOptions
        {
            DisplayMode = SelectedDisplayMode.Mode,
            Width = width,
            Height = height,
            Monitor = SelectedMonitor.Index,
            ExtraArguments = ExtraArguments
        };
    }

    private (int? Width, int? Height) GetEffectiveResolution()
    {
        return SelectedResolution.Kind switch
        {
            GenshinResolutionKind.Fixed => (SelectedResolution.Width, SelectedResolution.Height),
            GenshinResolutionKind.Custom => (ToPositiveInt(CustomWidth), ToPositiveInt(CustomHeight)),
            _ => (null, null)
        };
    }

    private static int? ToPositiveInt(double? value)
    {
        return value is >= 1 and <= 100000 ? (int)Math.Round(value.Value) : null;
    }

    private void SetResolution(int? width, int? height)
    {
        if (width == null && height == null)
        {
            SelectedResolution = Resolutions[0];
            return;
        }

        var match = Resolutions.FirstOrDefault(r => r.Kind == GenshinResolutionKind.Fixed && r.Width == width && r.Height == height);
        if (match != null)
        {
            SelectedResolution = match;
            return;
        }

        SelectedResolution = Resolutions.First(r => r.Kind == GenshinResolutionKind.Custom);
        CustomWidth = width;
        CustomHeight = height;
    }

    private GenshinMonitorOption GetOrAddMonitorOption(int? index)
    {
        if (index == null)
        {
            return _monitorOptions[0];
        }

        var option = _monitorOptions.FirstOrDefault(m => m.Index == index);
        if (option != null)
        {
            return option;
        }

        // The parameters specify a monitor that is not currently connected. Keep this option to avoid changing the parameters when opening the window.
        option = new GenshinMonitorOption(index, string.Format(I18nService.Instance.Translate("Monitor {0} (not connected)"), index));
        _monitorOptions.Add(option);
        return option;
    }

    private DisplayMonitorInfo GetTargetMonitor()
    {
        return _monitors.FirstOrDefault(m => m.Index == SelectedMonitor?.Index)
               ?? _monitors.First(m => m.IsPrimary || m.Index == 1);
    }

    private (GenshinDisplayMode? Mode, int Width, int Height) GetPreset(string? preset)
    {
        var monitor = GetTargetMonitor();
        return preset switch
        {
            PresetBorderless1080 => (GenshinDisplayMode.Borderless, RecommendedWidth, RecommendedHeight),
            PresetWindowed1080 => (GenshinDisplayMode.Windowed, RecommendedWidth, RecommendedHeight),
            PresetBorderlessNative => (GenshinDisplayMode.Borderless, monitor.Width, monitor.Height),
            _ => (null, 0, 0)
        };
    }

    private bool IsPresetActive(string preset)
    {
        var (mode, width, height) = GetPreset(preset);
        var (currentWidth, currentHeight) = GetEffectiveResolution();
        return SelectedDisplayMode.Mode == mode && currentWidth == width && currentHeight == height;
    }

    private void RefreshDerivedState()
    {
        (ResolutionWarning, ResolutionFixText, _resolutionFix) = EvaluateResolution();
        OnPropertyChanged(nameof(ResolutionWarning));
        OnPropertyChanged(nameof(HasResolutionWarning));
        OnPropertyChanged(nameof(ResolutionFixText));
        OnPropertyChanged(nameof(IsPresetBorderless1080Active));
        OnPropertyChanged(nameof(IsPresetWindowed1080Active));
        OnPropertyChanged(nameof(IsPresetBorderlessNativeActive));
    }

    /// <summary>
    /// Check the current display mode and resolution, return reminders, correct button copy and correction plans
    /// </summary>
    private (string Warning, string FixText, (GenshinDisplayMode Mode, int Width, int Height)? Fix) EvaluateResolution()
    {
        var (width, height) = GetEffectiveResolution();
        if (width == null || height == null)
        {
            return (string.Empty, string.Empty, null);
        }

        var monitor = GetTargetMonitor();
        var mode = SelectedDisplayMode.Mode;
        if (mode == GenshinDisplayMode.Windowed && (width >= monitor.Width || height >= monitor.Height))
        {
            // If it is still beyond the screen after changing to borderless, it will continue to prompt "Change to screen resolution"
            return (I18nService.Instance.Translate("In windowed mode, a resolution as large as the screen makes the title bar push the window off-screen. Use a borderless window or a smaller resolution."),
                I18nService.Instance.Translate("Switch to borderless window"),
                (GenshinDisplayMode.Borderless, width.Value, height.Value));
        }

        if (width > monitor.Width || height > monitor.Height)
        {
            return (I18nService.Instance.Translate("The resolution exceeds the monitor's resolution; part of the game may be cut off."),
                FormatChangeTo(monitor.Width, monitor.Height),
                (mode, monitor.Width, monitor.Height));
        }

        if (Math.Abs((double)width.Value / height.Value - 16d / 9d) > 0.01)
        {
            // Choose the largest 16:9 resolution that will fit on the screen; leave room for the title bar in windowed mode
            var (fixWidth, fixHeight) = Standard16By9Resolutions.FirstOrDefault(r => mode == GenshinDisplayMode.Windowed
                ? r.Width < monitor.Width && r.Height < monitor.Height
                : r.Width <= monitor.Width && r.Height <= monitor.Height);
            if (fixWidth == 0)
            {
                (fixWidth, fixHeight) = Standard16By9Resolutions[^1];
            }

            return (I18nService.Instance.Translate("BetterGI recognition is based on a 16:9 image; other aspect ratios may cause some features to misrecognize."),
                FormatChangeTo(fixWidth, fixHeight),
                (mode, fixWidth, fixHeight));
        }

        return (string.Empty, string.Empty, null);
    }

    private static string FormatChangeTo(int width, int height)
    {
        return string.Format(I18nService.Instance.Translate("Change to {0}"), $"{width} × {height}");
    }

    private static List<GenshinDisplayModeOption> CreateDisplayModes()
    {
        return
        [
            new(GenshinDisplayMode.Default,
                I18nService.Instance.Translate("Not specified"),
                I18nService.Instance.Translate("Use the in-game display mode setting"),
                string.Empty),
            new(GenshinDisplayMode.Borderless,
                I18nService.Instance.Translate("Borderless window"),
                I18nService.Instance.Translate("A window without title bar or border. At screen resolution it looks like fullscreen but switches windows more smoothly."),
                GenshinStartArguments.PopupWindow),
            new(GenshinDisplayMode.Windowed,
                I18nService.Instance.Translate("Window"),
                I18nService.Instance.Translate("A normal window with a title bar that can be moved. Handy when using the PC while BetterGI runs."),
                $"{GenshinStartArguments.ScreenFullscreen} 0"),
            new(GenshinDisplayMode.Fullscreen,
                I18nService.Instance.Translate("Fullscreen"),
                I18nService.Instance.Translate("The game fills the whole screen"),
                $"{GenshinStartArguments.ScreenFullscreen} 1"),
            new(GenshinDisplayMode.ExclusiveFullscreen,
                I18nService.Instance.Translate("Exclusive fullscreen"),
                I18nService.Instance.Translate("The game takes exclusive control of the display. Incompatible with the in-game browser and slow to Alt+Tab. Don't choose it unless you know what it does."),
                $"{GenshinStartArguments.WindowMode} exclusive {GenshinStartArguments.ScreenFullscreen} 1")
        ];
    }

    private static List<GenshinResolutionOption> CreateResolutions(DisplayMonitorInfo primary)
    {
        var recommended = I18nService.Instance.Translate("Recommended");
        var fixedList = new List<(int Width, int Height, string Hint)>
        {
            (1280, 720, "720P"),
            (1600, 900, string.Empty),
            (1920, 1080, $"1080P · {recommended}"),
            (2560, 1440, "2K"),
            (3840, 2160, "4K"),
            (1920, 1200, "16:10"),
            (2560, 1600, "16:10"),
            (2560, 1080, "21:9"),
            (3440, 1440, "21:9"),
        };

        var currentScreen = I18nService.Instance.Translate("Current screen");
        var index = fixedList.FindIndex(r => r.Width == primary.Width && r.Height == primary.Height);
        if (index >= 0)
        {
            var item = fixedList[index];
            fixedList[index] = item with { Hint = string.IsNullOrEmpty(item.Hint) ? currentScreen : $"{item.Hint} · {currentScreen}" };
        }
        else
        {
            fixedList.Add((primary.Width, primary.Height, currentScreen));
        }

        var result = new List<GenshinResolutionOption>
        {
            new(GenshinResolutionKind.None, 0, 0, I18nService.Instance.Translate("Not specified"),
                I18nService.Instance.Translate("Use in-game setting"))
        };
        result.AddRange(fixedList.Select(r => new GenshinResolutionOption(GenshinResolutionKind.Fixed, r.Width, r.Height,
            $"{r.Width} × {r.Height}", r.Hint)));
        result.Add(new GenshinResolutionOption(GenshinResolutionKind.Custom, 0, 0, I18nService.Instance.Translate("Custom"),
            I18nService.Instance.Translate("Enter width and height")));
        return result;
    }

    private static ObservableCollection<GenshinMonitorOption> CreateMonitorOptions(IReadOnlyList<DisplayMonitorInfo> monitors)
    {
        var result = new ObservableCollection<GenshinMonitorOption>
        {
            new(null, I18nService.Instance.Translate("Not specified (monitor the game last used)"))
        };

        foreach (var monitor in monitors)
        {
            var title = string.Format(I18nService.Instance.Translate("Monitor {0}"), monitor.Index);
            if (monitor.IsPrimary)
            {
                title += I18nService.Instance.Translate(" (primary)");
            }

            result.Add(new GenshinMonitorOption(monitor.Index, $"{title} · {monitor.Width} × {monitor.Height}"));
        }

        return result;
    }
}
