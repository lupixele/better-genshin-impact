using CommunityToolkit.Mvvm.ComponentModel;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BetterGenshinImpact.Core.Config;

/// <summary>
///     Mask window configuration
/// </summary>
[Serializable]
public partial class MaskWindowConfig : ObservableObject
{
    public const string DefaultOverlayWindowBackgroundColor = "#01000000";
    public const string DefaultWineOverlayBackgroundColor = "#11000000";
    public const string DefaultTransparentColor = "#00000000";
    public const string DefaultPanelBorderColor = "#33000000";
    public const string DefaultLogTextColor = "LightGray";
    public const string DefaultStatusDisabledTextColor = "LightGray";
    public const string DefaultStatusEnabledTextColor = "LightGreen";
    public const string DefaultDirectionTextColor = "White";
    public const string DefaultShadowColor = "#FF000000";
    public const string DefaultStatusShadowColor = "LightGray";
    public const string DefaultRecognitionStrokeColor = "Red";
    public const string DefaultRecognitionTextColor = "Black";
    public const string DefaultOverlayMonoFontFamily = "Cascadia Mono, Consolas, Courier New, monospace, /Resources/Fonts/MiSans-Regular.ttf#MiSans";
    public const int MinCrosshairLineWidth = 1;
    public const int MaxCrosshairLineWidth = 100;
    public const int MinCrosshairSize = 1;
    public const int MaxCrosshairSize = 1000;
    public const int MinCrosshairGap = 0;
    public const int MaxCrosshairGap = 1000;

    /// <summary>
    ///     Whether the orientation prompt is enabled
    /// </summary>
    [ObservableProperty]
    private bool _directionsEnabled;

    /// <summary>
    ///     Whether to display recognition results on the mask window
    /// </summary>
    [ObservableProperty]
    private bool _displayRecognitionResultsOnMask = true;

    /// <summary>
    ///     Whether to enable the mask window
    /// </summary>
    [ObservableProperty]
    private bool _maskEnabled = true;

    ///// <summary>
    /////Show mask window border
    ///// </summary>
    //[ObservableProperty] private bool _showMaskBorder = false;

    /// <summary>
    ///     show log window
    /// </summary>
    [ObservableProperty]
    private bool _showLogBox = true;

    /// <summary>
    ///     Display status indication
    /// </summary>
    [ObservableProperty]
    private bool _showStatus = true;

    /// <summary>
    ///     Whether UID masking is enabled
    /// </summary>
    [ObservableProperty]
    private bool _uidCoverEnabled;

    /// <summary>
    ///     Position and size of UID mask under 1080p
    /// </summary>
    [NonSerialized]
    public static readonly Rect UidCoverRightBottomRect = new(1920 - 1685, 1080 - 1053, 178, 22);

    /// <summary>
    ///     Is crosshair enabled?
    /// </summary>
    [ObservableProperty]
    private bool _crosshairEnabled;

    /// <summary>
    ///     Crosshair Type
    /// </summary>
    [ObservableProperty]
    private CrosshairType _crosshairType = CrosshairType.Crosshair;

    /// <summary>
    ///     Crosshair color (hex)
    /// </summary>
    [ObservableProperty]
    private string _crosshairColor = "#FFFFFF";

    /// <summary>
    ///     Front sight line width
    /// </summary>
    [ObservableProperty]
    private int _crosshairLineWidth = 4;

    /// <summary>
    ///     Front sight size
    /// </summary>
    [ObservableProperty]
    private int _crosshairSize = 30;

    /// <summary>
    ///     The distance between the center point and the crosshairs (DotCrosshair type only)
    /// </summary>
    [ObservableProperty]
    private int _crosshairGap = 10;

    partial void OnCrosshairLineWidthChanged(int value)
    {
        var clampedValue = Math.Clamp(value, MinCrosshairLineWidth, MaxCrosshairLineWidth);
        if (value != clampedValue)
        {
            CrosshairLineWidth = clampedValue;
        }
    }

    partial void OnCrosshairSizeChanged(int value)
    {
        var clampedValue = Math.Clamp(value, MinCrosshairSize, MaxCrosshairSize);
        if (value != clampedValue)
        {
            CrosshairSize = clampedValue;
        }
    }

    partial void OnCrosshairGapChanged(int value)
    {
        var clampedValue = Math.Clamp(value, MinCrosshairGap, MaxCrosshairGap);
        if (value != clampedValue)
        {
            CrosshairGap = clampedValue;
        }
    }

    /// <summary>
    ///     Customize the crosshair image path
    /// </summary>
    [ObservableProperty]
    private string? _crosshairImagePath;

    /// <summary>
    ///     Customize image zoom method
    /// </summary>
    [ObservableProperty]
    private CrosshairScaleMode _crosshairScaleMode = CrosshairScaleMode.Original;

    /// <summary>
    /// Show FPS
    /// </summary>
    [ObservableProperty]
    private bool _showFps = false;

    /// <summary>
    /// Show mask indicator bar
    /// </summary>
    [ObservableProperty]
    private bool _showOverlayMetrics = false;

    // The string key is used in the configuration file to facilitate compatibility with older versions. After reading, it is constrained back to the fixed enumeration collection by EnsureOverlayMetricItems.
    public Dictionary<string, bool> OverlayMetricItems { get; set; } = OverlayMetricItemDefaults.CreateDefaultItems();

    /// <summary>
    /// Mask text transparency (0.0-1.0)
    /// </summary>
    [ObservableProperty]
    private double _textOpacity = 1.0;

    /// <summary>
    /// Whether to enable mask UI scaling. After closing, the base size of each mask element is used directly.
    /// </summary>
    [ObservableProperty]
    private bool _overlayScalingEnabled = false;

    /// <summary>
    /// Mask UI scaling (0.5-3.0), superimposed on the base font size of logs, status, and FPS.
    /// </summary>
    [ObservableProperty]
    private double _logFontScale = 1.0;

    /// <summary>The minimum value allowed for the mask log zoom rate. </summary>
    public const double MinLogFontScale = 0.5;

    /// <summary>The maximum value allowed for the mask log zoom rate. </summary>
    public const double MaxLogFontScale = 3.0;

    /// <summary>
    /// Pure function: Clip any zoom ratio to [MinLogFontScale, MaxLogFontScale]. No side effects for PBT.
    /// NaN is considered illegal and falls back to 1.0.
    /// </summary>
    public static double ComputeClampedScale(double scale)
    {
        if (double.IsNaN(scale))
        {
            return 1.0;
        }
        return Math.Clamp(scale, MinLogFontScale, MaxLogFontScale);
    }

    /// <summary>
    /// Pure function: calculates the actual rendering size of the mask UI.
    /// Directly returns the effective base size when scaling is disabled.
    /// = baseSize × clamp(scale) × scaleTo1080pRatio / displayDpiScale, AwayFromZero rounded.
    /// Multiply by ScaleTo1080PRatio to adapt to different game resolutions, and divide by DisplayDpiScale to offset WPF automatic DPI scaling.
    /// </summary>
    public static double ComputeEffectiveSize(double baseSize, double scale, double scaleTo1080pRatio,
        double displayDpiScale, bool scalingEnabled)
    {
        var safeBaseSize = double.IsFinite(baseSize) && baseSize > 0 ? baseSize : 1.0;
        if (!scalingEnabled)
        {
            return safeBaseSize;
        }

        var resolutionScale = double.IsFinite(scaleTo1080pRatio) ? Math.Max(scaleTo1080pRatio, 0.1) : 1.0;
        var dpiScale = double.IsFinite(displayDpiScale) ? Math.Max(displayDpiScale, 0.1) : 1.0;
        var result = Math.Round(safeBaseSize * ComputeClampedScale(scale) * resolutionScale / dpiScale,
            MidpointRounding.AwayFromZero);
        return Math.Max(result, 1.0);
    }

    /// <summary>
    /// Pure function: Calculate the overall scaling factor of the mask element typed according to the 1080p basic size. It only adapts to the game resolution and offsets the DPI scaling of WPF. It does not superimpose the user scaling rate.
    /// Returns 1 when scaling is disabled, handled by WPF's own DPI scaling.
    /// </summary>
    public static double ComputeEffectiveScale(double scaleTo1080pRatio, double displayDpiScale, bool scalingEnabled)
    {
        if (!scalingEnabled)
        {
            return 1.0;
        }

        var resolutionScale = double.IsFinite(scaleTo1080pRatio) ? Math.Max(scaleTo1080pRatio, 0.1) : 1.0;
        var dpiScale = double.IsFinite(displayDpiScale) ? Math.Max(displayDpiScale, 0.1) : 1.0;
        return resolutionScale / dpiScale;
    }

    /// <summary>
    /// Zoom rate change hook: only write back the clamped value when the incoming value is out of bounds (to prevent setter recursion).
    /// </summary>
    partial void OnLogFontScaleChanged(double value)
    {
        var clamped = ComputeClampedScale(value);
        if (value != clamped)
        {
            LogFontScale = clamped;
        }
    }

    [ObservableProperty]
    private string _overlayWindowBackgroundColor = DefaultOverlayWindowBackgroundColor;

    [ObservableProperty]
    private string _wineOverlayBackgroundColor = DefaultWineOverlayBackgroundColor;

    [ObservableProperty]
    private string _logPanelBackgroundColor = DefaultTransparentColor;

    [ObservableProperty]
    private string _logPanelBorderColor = DefaultPanelBorderColor;

    [ObservableProperty]
    private double _logPanelBorderThickness = 0;

    [ObservableProperty]
    private string _logTextColor = DefaultLogTextColor;

    [ObservableProperty]
    private string _logFontFamily = DefaultOverlayMonoFontFamily;

    [ObservableProperty]
    private double _logFontSize = 12;

    [ObservableProperty]
    private bool _logShadowEnabled = true;

    [ObservableProperty]
    private string _logShadowColor = DefaultShadowColor;

    [ObservableProperty]
    private double _logShadowOpacity = 0.4;

    [ObservableProperty]
    private double _logShadowBlurRadius = 4;

    [ObservableProperty]
    private string _statusPanelBackgroundColor = DefaultTransparentColor;

    [ObservableProperty]
    private string _statusPanelBorderColor = DefaultPanelBorderColor;

    [ObservableProperty]
    private double _statusPanelBorderThickness = 0;

    [ObservableProperty]
    private string _statusDisabledTextColor = DefaultStatusDisabledTextColor;

    [ObservableProperty]
    private string _statusEnabledTextColor = DefaultStatusEnabledTextColor;

    [ObservableProperty]
    private double _statusFontSize = 12;

    [ObservableProperty]
    private bool _statusShadowEnabled = true;

    [ObservableProperty]
    private string _statusShadowColor = DefaultStatusShadowColor;

    [ObservableProperty]
    private double _statusShadowOpacity = 0.4;

    [ObservableProperty]
    private double _statusShadowBlurRadius = 4;

    [ObservableProperty]
    private string _directionTextColor = DefaultDirectionTextColor;

    [ObservableProperty]
    private double _directionFontSize = 34;

    [ObservableProperty]
    private bool _directionShadowEnabled = true;

    [ObservableProperty]
    private string _directionShadowColor = DefaultShadowColor;

    [ObservableProperty]
    private double _directionShadowOpacity = 0.4;

    [ObservableProperty]
    private double _directionShadowBlurRadius = 8;

    [ObservableProperty]
    private bool _recognitionUseDrawableStyle = false;

    [ObservableProperty]
    private string _recognitionRectStrokeColor = DefaultRecognitionStrokeColor;

    [ObservableProperty]
    private double _recognitionRectStrokeThickness = 2;

    [ObservableProperty]
    private string _recognitionLineStrokeColor = DefaultRecognitionStrokeColor;

    [ObservableProperty]
    private double _recognitionLineStrokeThickness = 2;

    [ObservableProperty]
    private string _recognitionTextColor = DefaultRecognitionTextColor;

    [ObservableProperty]
    private double _recognitionTextFontSize = 36;

    [ObservableProperty]
    private bool _customHtmlMaskEnabled = false;

    [ObservableProperty]
    private bool _customHtmlMaskClickThrough = true;

    [ObservableProperty]
    private bool _customHtmlMaskAutoReloadOnSave = true;

    [ObservableProperty]
    private bool _overlayLayoutEditEnabled = false;

    [ObservableProperty]
    private double _logTextBoxLeftRatio = 20.0 / 1920;

    [ObservableProperty]
    private double _logTextBoxTopRatio = 822.0 / 1080;

    [ObservableProperty]
    private double _logTextBoxWidthRatio = 480.0 / 1920;

    [ObservableProperty]
    private double _logTextBoxHeightRatio = 188.0 / 1080;

    [ObservableProperty]
    private double _statusListLeftRatio = 20.0 / 1920;

    [ObservableProperty]
    private double _statusListTopRatio = 790.0 / 1080;

    [ObservableProperty]
    private double _statusListWidthRatio = 480.0 / 1920;

    [ObservableProperty]
    private double _statusListHeightRatio = 24.0 / 1080;

    #region 剧情简介

    // Plot synopsis style default value, color uses WPF’s #AARRGGBB format
    public const string DefaultSynopsisTextColor = "#FFE6F0FF";
    public const string DefaultSynopsisBackgroundColor = "#D9161B26";
    public const string DefaultSynopsisAccentColor = "#FFE0C38C";
    public const double DefaultSynopsisFontSize = 26;
    public const double MinSynopsisFontSize = 10;
    public const double MaxSynopsisFontSize = 72;

    // The plot synopsis display area is saved according to the 1920x1080 conversion ratio. The panel shrinks according to the content within the area. The text that exceeds the height of the area is truncated with an ellipsis.
    public const double DefaultSynopsisLeftRatio = 420.0 / 1920;
    public const double DefaultSynopsisTopRatio = 40.0 / 1080;
    public const double DefaultSynopsisWidthRatio = 1080.0 / 1920;
    public const double DefaultSynopsisHeightRatio = 360.0 / 1080;

    /// <summary>
    ///     Plot synopsis text color
    /// </summary>
    [ObservableProperty]
    private string _synopsisTextColor = DefaultSynopsisTextColor;

    /// <summary>
    ///     Plot introduction base plate color (including transparency)
    /// </summary>
    [ObservableProperty]
    private string _synopsisBackgroundColor = DefaultSynopsisBackgroundColor;

    /// <summary>
    ///     Synopsis accent colors: titles, borders and keywords
    /// </summary>
    [ObservableProperty]
    private string _synopsisAccentColor = DefaultSynopsisAccentColor;

    /// <summary>
    ///     Basic font size of plot synopsis, converted to actual font size according to mask font scaling rules
    /// </summary>
    [ObservableProperty]
    private double _synopsisFontSize = DefaultSynopsisFontSize;

    /// <summary>
    ///     Synopsis zoom rate (0.5-3.0), enable mask font scaling and superimpose it on the synopsis font size
    /// </summary>
    [ObservableProperty]
    private double _synopsisFontScale = 1.0;

    /// <summary>
    ///     The abscissa of the upper left corner of the plot synopsis display area (ratio relative to the mask width)
    /// </summary>
    [ObservableProperty]
    private double _synopsisLeftRatio = DefaultSynopsisLeftRatio;

    /// <summary>
    ///     The ordinate of the upper left corner of the plot synopsis display area (ratio relative to the mask height)
    /// </summary>
    [ObservableProperty]
    private double _synopsisTopRatio = DefaultSynopsisTopRatio;

    /// <summary>
    ///     Maximum width of plot synopsis display area (ratio to mask width)
    /// </summary>
    [ObservableProperty]
    private double _synopsisWidthRatio = DefaultSynopsisWidthRatio;

    /// <summary>
    ///     Maximum height of plot synopsis display area (ratio relative to mask height)
    /// </summary>
    [ObservableProperty]
    private double _synopsisHeightRatio = DefaultSynopsisHeightRatio;

    partial void OnSynopsisFontSizeChanged(double value)
    {
        var clamped = double.IsFinite(value)
            ? Math.Clamp(value, MinSynopsisFontSize, MaxSynopsisFontSize)
            : DefaultSynopsisFontSize;
        if (value != clamped)
        {
            SynopsisFontSize = clamped;
        }
    }

    partial void OnSynopsisFontScaleChanged(double value)
    {
        var clamped = ComputeClampedScale(value);
        if (value != clamped)
        {
            SynopsisFontScale = clamped;
        }
    }

    /// <summary>
    ///     Restore the default position and size of the synopsis display area
    /// </summary>
    public void ResetSynopsisLayout()
    {
        SynopsisLeftRatio = DefaultSynopsisLeftRatio;
        SynopsisTopRatio = DefaultSynopsisTopRatio;
        SynopsisWidthRatio = DefaultSynopsisWidthRatio;
        SynopsisHeightRatio = DefaultSynopsisHeightRatio;
    }

    #endregion

    public void ResetOverlayStyle()
    {
        TextOpacity = 1.0;
        OverlayScalingEnabled = false;
        LogFontScale = 1.0;
        OverlayWindowBackgroundColor = DefaultOverlayWindowBackgroundColor;
        WineOverlayBackgroundColor = DefaultWineOverlayBackgroundColor;

        LogPanelBackgroundColor = DefaultTransparentColor;
        LogPanelBorderColor = DefaultPanelBorderColor;
        LogPanelBorderThickness = 0;
        LogTextColor = DefaultLogTextColor;
        LogFontFamily = DefaultOverlayMonoFontFamily;
        LogFontSize = 12;
        LogShadowEnabled = true;
        LogShadowColor = DefaultShadowColor;
        LogShadowOpacity = 0.4;
        LogShadowBlurRadius = 4;

        StatusPanelBackgroundColor = DefaultTransparentColor;
        StatusPanelBorderColor = DefaultPanelBorderColor;
        StatusPanelBorderThickness = 0;
        StatusDisabledTextColor = DefaultStatusDisabledTextColor;
        StatusEnabledTextColor = DefaultStatusEnabledTextColor;
        StatusFontSize = 12;
        StatusShadowEnabled = true;
        StatusShadowColor = DefaultStatusShadowColor;
        StatusShadowOpacity = 0.4;
        StatusShadowBlurRadius = 4;

        DirectionTextColor = DefaultDirectionTextColor;
        DirectionFontSize = 34;
        DirectionShadowEnabled = true;
        DirectionShadowColor = DefaultShadowColor;
        DirectionShadowOpacity = 0.4;
        DirectionShadowBlurRadius = 8;

        RecognitionUseDrawableStyle = false;
        RecognitionRectStrokeColor = DefaultRecognitionStrokeColor;
        RecognitionRectStrokeThickness = 2;
        RecognitionLineStrokeColor = DefaultRecognitionStrokeColor;
        RecognitionLineStrokeThickness = 2;
        RecognitionTextColor = DefaultRecognitionTextColor;
        RecognitionTextFontSize = 36;

        SynopsisTextColor = DefaultSynopsisTextColor;
        SynopsisBackgroundColor = DefaultSynopsisBackgroundColor;
        SynopsisAccentColor = DefaultSynopsisAccentColor;
        SynopsisFontSize = DefaultSynopsisFontSize;
        SynopsisFontScale = 1.0;
    }

    public void EnsureOverlayMetricItems()
    {
        // The old configuration may lack new indicators or residual obsolete indicators. Here, we will uniformly fill in the default items and remove illegal keys to prevent the UI from rendering arbitrary strings.
        OverlayMetricItems ??= [];

        // The obsolete TriggerInterval, PeakProcessingCost, and TriggerCost will not be migrated and will be removed by illegal key cleaning below.
        foreach (var item in OverlayMetricItemDefaults.AllItems)
        {
            var key = item.ToString();
            if (!OverlayMetricItems.ContainsKey(key))
            {
                OverlayMetricItems[key] = OverlayMetricItemDefaults.IsEnabledByDefault(item);
            }
        }

        var validKeys = OverlayMetricItemDefaults.AllItems.Select(item => item.ToString()).ToHashSet();
        foreach (var key in OverlayMetricItems.Keys.Where(key => !validKeys.Contains(key)).ToList())
        {
            OverlayMetricItems.Remove(key);
        }

        if (ShowFps)
        {
            ShowOverlayMetrics = true;
            OverlayMetricItems[OverlayMetricItem.GameFps.ToString()] = true;
            ShowFps = false;
            OnPropertyChanged(nameof(OverlayMetricItems));
        }
    }

    public bool IsOverlayMetricEnabled(OverlayMetricItem item)
    {
        return OverlayMetricItems != null && OverlayMetricItems.TryGetValue(item.ToString(), out var enabled)
            ? enabled
            : OverlayMetricItemDefaults.IsEnabledByDefault(item);
    }

    public void SetOverlayMetricEnabled(OverlayMetricItem item, bool enabled)
    {
        EnsureOverlayMetricItems();
        OverlayMetricItems[item.ToString()] = enabled;
        OnPropertyChanged(nameof(OverlayMetricItems));
    }
}

/// <summary>
///     Crosshair Type
/// </summary>
public enum CrosshairType
{
    Crosshair,
    Diagonal,
    Dot,
    DotCrosshair,
    Custom
}

/// <summary>
///     Customize the crosshair image zoom method
/// </summary>
public enum CrosshairScaleMode
{
    Original,
    Fit
}
