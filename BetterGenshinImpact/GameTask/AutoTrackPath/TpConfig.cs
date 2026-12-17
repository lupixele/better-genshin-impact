using CommunityToolkit.Mvvm.ComponentModel;
using System;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using BetterGenshinImpact.GameTask.AutoTrackPath.Model;

namespace BetterGenshinImpact.GameTask.AutoTrackPath;

public partial class TpConfig : ObservableValidator
{
    public const int MinTeleportOperationDelayMilliseconds = 2;
    public const int MaxTeleportOperationDelayMilliseconds = 100;
    public const int DefaultTeleportOperationDelayMilliseconds = 20;

    [ObservableProperty]
    private bool _mapZoomEnabled = true; // Map zoom switch

    [ObservableProperty]
    private bool _mapDragUseRelativeMove = false; // Large map dragging using relative mouse movement

    [ObservableProperty]
    [NotifyDataErrorInfo] 
    [Range(600, Int32.MaxValue, ErrorMessage = "Minimum distance for proper map zooming: >= 600")]
    private int _mapZoomOutDistance = 1000; // Minimum distance for map reduction, unit: pixel
    partial void OnMapZoomOutDistanceChanged(int value)
    {
        // If validation fails and the current value is not the default
        if (value < 600)
        {
            MapZoomOutDistance = 1000;
        }
    }
    
    [ObservableProperty]
    [NotifyDataErrorInfo] 
    [Range(200, 600, ErrorMessage = "Minimum distance for proper map zoom: 200-600")]
    private int _mapZoomInDistance = 400; // The maximum distance the map can be zoomed into, unit: pixels
    partial void OnMapZoomInDistanceChanged(int value)
    {
        if (value is < 200 or > 600)
        {
            MapZoomInDistance = 400;
        }
    }
    
    [ObservableProperty]
    [NotifyDataErrorInfo] 
    [Range(MinTeleportOperationDelayMilliseconds, MaxTeleportOperationDelayMilliseconds, ErrorMessage = "Proper transmission operation interval: 2-100")]
    private int _teleportOperationDelayMilliseconds = DefaultTeleportOperationDelayMilliseconds; // Transmission operation speed reference interval, unit: ms

    [JsonIgnore]
    public int TeleportOperationDelayPercentage =>
        TeleportOperationDelayMilliseconds * 100 / DefaultTeleportOperationDelayMilliseconds;

    partial void OnTeleportOperationDelayMillisecondsChanged(int value)
    {
        if (value is < MinTeleportOperationDelayMilliseconds or > MaxTeleportOperationDelayMilliseconds)
        {
            TeleportOperationDelayMilliseconds = DefaultTeleportOperationDelayMilliseconds;
        }

        OnPropertyChanged(nameof(TeleportOperationDelayPercentage));
    }

    /// <summary>
    /// Old configuration migration field: It originally only controlled the mouse drag step interval, but now it has been migrated to a unified transmission operation interval.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int StepIntervalMilliseconds
    {
        get => 0;
        set
        {
            if (value == 0)
            {
                return;
            }

            TeleportOperationDelayMilliseconds = value is < MinTeleportOperationDelayMilliseconds or > MaxTeleportOperationDelayMilliseconds
                ? DefaultTeleportOperationDelayMilliseconds
                : value;
        }
    }
    [ObservableProperty]
    [NotifyDataErrorInfo] 
    [Range(1.0, 6.0)]
    private double _maxZoomLevel = 5.0; // Maximum zoom level

    [ObservableProperty]
    private double _reviveStatueOfTheSevenPointX = 2296.4; // The X coordinate of the seven-day statue point

    [ObservableProperty]
    private double _reviveStatueOfTheSevenPointY = -824.4; // Y coordinate of the seven-day statue point
    
    [ObservableProperty] 
    private string _reviveStatueOfTheSevenArea = "Dao Chenglin";  // The area where the Seven Heavenly Gods Statue is located

    [ObservableProperty] 
    private string _reviveStatueOfTheSevenCountry = "Sumeru";  // The country where the Seven Heavenly Gods Statue is located
    
    [ObservableProperty]
    [property: JsonIgnore]
    private bool _isReviveInNearestStatueOfTheSeven = false; // Whether to reply nearby

    [ObservableProperty] 
    private GiTpPosition? _reviveStatueOfTheSeven;
    
    [ObservableProperty]
    [property: JsonIgnore]
    private bool _shouldMove = false;  // Do you need to move before returning blood?

    [ObservableProperty]
    [NotifyDataErrorInfo] 
    [Range(1.0, 30.0, ErrorMessage = "Proper blood recovery waiting time: 1.0-30.0")]
    private double _hpRestoreDuration = 5.0;  // Waiting time for blood return

    partial void OnHpRestoreDurationChanged(double value)
    {
        if (value is < 1.0 or > 30.0)
        {
            HpRestoreDuration = 5.0;
        }
    }
    // Map zoom level button interval 35 related to screenshots, button height 2
    
    /// <summary>
    /// The top y coordinate of the zoom button (when the map is maximized, and the coordinate is the center of the button)
    /// </summary>
    [ObservableProperty]
    [property: JsonIgnore]
    private int _zoomStartY = 468; // y-coordinate for zoom start

    /// <summary>
    /// The bottom y coordinate of the zoom button (when the map is minimized and the coordinate is the center of the button)
    /// </summary>
    [ObservableProperty]
    [property: JsonIgnore]
    private int _zoomEndY = 612; // y-coordinate for zoom end

    [ObservableProperty]
    [NotifyDataErrorInfo] 
    [Range(50, 500)]
    private double _tolerance = 200; // Allowable movement error

    [ObservableProperty]
    [NotifyDataErrorInfo] 
    [Range(10, 500)]
    private int _maxIterations = 30; // Maximum number of moves

    [ObservableProperty]
    private double _mapScaleFactor = 2.361;  // Game coordinates and pixel scale factor when mapZoomLevel=1.
    
    [ObservableProperty]
    [property: JsonIgnore]
    private double _precisionThreshold = 0.05;
}
