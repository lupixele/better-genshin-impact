using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.AutoPathing.Model;
using BetterGenshinImpact.GameTask.AutoPathing.Model.Enum;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.Map;
using BetterGenshinImpact.View.Controls.Webview;
using BetterGenshinImpact.ViewModel.Pages;
using Microsoft.Extensions.Logging;
using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using BetterGenshinImpact.Core.Script.WebView;
using BetterGenshinImpact.GameTask.Common.Map.Maps;
using BetterGenshinImpact.GameTask.Common.Map.Maps.Base;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Model;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Service;
using Microsoft.Web.WebView2.Core;

namespace BetterGenshinImpact.GameTask.AutoPathing;

public class PathRecorder : Singleton<PathRecorder>
{
    /// <summary>
    /// Configure root. Singletons without a creator can pass parameters and temporarily read the configuration root (see section 5 of task-context-removal.md)
    /// </summary>
    private static AllConfig Config => ConfigService.Config!;

    private WebpageWindow? _webWindow;

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, // Underline
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private PathingTask _pathingTask = new();


    private string GetMapName()
    {
        var mapName = Config.DevConfig.RecordMapName;
        if (string.IsNullOrEmpty(mapName))
        {
            mapName = nameof(MapTypes.Teyvat);
        }

        return mapName;
    }

    /// <summary>
    /// Start recording waypoints, using the current location as the initial transfer point
    /// </summary>
    /// <param name="runtime">The running environment used in the screenshot</param>
    public void Start(GameRuntime runtime)
    {
        var matchingMethod = Config.PathingConditionConfig.MapMatchingMethod;
        Navigation.WarmUp(matchingMethod);
        _pathingTask = new PathingTask();
        TaskControl.Logger.LogInformation("Start waypoint recording");
        if (GetMapName() == nameof(MapTypes.Teyvat))
        {
            TaskControl.Logger.LogInformation("If you need to switch to other maps, please switch in {Msg}", "Map Tracking - Developer Tools");
        }

        var waypoint = new Waypoint();
        using var screen = runtime.CaptureToRectArea();
        var position = Navigation.GetPositionStable(screen, GetMapName(), matchingMethod);
        var nullablePosition = MapManager.GetMap(GetMapName(), matchingMethod).ConvertImageCoordinatesToGenshinMapCoordinates(position);
        if (nullablePosition == null)
        {
            TaskControl.Logger.LogWarning("Current location not recognized!");
            return;
        }
        else
        {
            position = nullablePosition.Value;
        }
        waypoint.X = position.X;
        waypoint.Y = position.Y;
        waypoint.Type = WaypointType.Teleport.Code;
        waypoint.MoveMode = MoveModeEnum.Walk.Code;
        _pathingTask.Positions.Add(waypoint);
        if (_webWindow == null)
        {
            TaskControl.Logger.LogInformation("Initial waypoints created ({x},{y})", waypoint.X, waypoint.Y);
        }
        else
        {
            TaskControl.Logger.LogInformation("Way points ({x},{y}) have been added", waypoint.X, waypoint.Y);
            AddPosToEditor(waypoint.X, waypoint.Y);
        }
    }

    /// <summary>
    /// Add a waypoint with the current location
    /// </summary>
    /// <param name="runtime">The running environment used in the screenshot</param>
    /// <param name="waypointType">Waypoint type, if empty, it is passing point</param>
    public void AddWaypoint(GameRuntime runtime, string waypointType = "")
    {
        Waypoint waypoint = new();
        using var screen = runtime.CaptureToRectArea();
        var matchingMethod = Config.PathingConditionConfig.MapMatchingMethod;
        var position = Navigation.GetPositionStable(screen, GetMapName(), matchingMethod);
        var nullablePosition = MapManager.GetMap(GetMapName(), matchingMethod).ConvertImageCoordinatesToGenshinMapCoordinates(position);
        if (nullablePosition == null)
        {
            TaskControl.Logger.LogWarning("Current location not recognized!");
            return;
        }
        else
        {
            position = nullablePosition.Value;
        }

        waypoint.X = position.X;
        waypoint.Y = position.Y;
        waypoint.Type = string.IsNullOrEmpty(waypointType) ? WaypointType.Path.Code : waypointType;
        _pathingTask.Positions.Add(waypoint);
        TaskControl.Logger.LogInformation("Way points ({x},{y}) have been added", waypoint.X, waypoint.Y);
        AddPosToEditor(waypoint.X, waypoint.Y);
    }

    public void Save()
    {
        if (_webWindow == null)
        {
            var matchingMethod = Config.PathingConditionConfig.MapMatchingMethod;
            _pathingTask.Info = new PathingTaskInfo
            {
                Name = "unnamed route",
                Type = PathingTaskType.Collect.Code,
                MapName = GetMapName(),
                MapMatchMethod = matchingMethod,
                BgiVersion = Global.Version
            };
            var name = $@"{DateTime.Now:yyyyMMdd_HHmmss}.json";
            _pathingTask.SaveToFile(Path.Combine(MapPathingViewModel.PathJsonPath, name));
            TaskControl.Logger.LogInformation("The recording editor is not opened and the path point record is saved directly:{Name}", name);
        }
        else
        {
            TaskControl.Logger.LogInformation("Waypoint recording ends, please view and edit the results in the recording editor");
            TaskControl.Logger.LogInformation("If you want to re-record a new path, please delete the existing path or create a new path in the recording editor");
            TaskControl.Logger.LogInformation("After modification, be sure to remember to export the path!");
        }
    }

    private void AddPosToEditor(double x, double y)
    {
        if (_webWindow != null)
        {
            UIDispatcherHelper.Invoke(() => { _webWindow.WebView.ExecuteScriptAsync($"addNewPoint({x},{y})"); });
        }
    }

    public void OpenEditorInWebView(string mapName = "Teyvat")
    {
        if (_webWindow is not { IsVisible: true })
        {
            _webWindow = new WebpageWindow
            {
                Title = "Map waypoint editor",
                Width = 1366,
                Height = 768,
                // Owner = Application.Current.MainWindow,
                WindowState = WindowState.Maximized
            };
            _webWindow.Closed += (s, e) => _webWindow = null;
            _webWindow.Panel!.DownloadFolderPath = MapPathingViewModel.PathJsonPath;

            var htmlPath = Global.Absolute(@"Assets\Map\Editor\index.html");
            var uri = new UriBuilder(htmlPath);
            var query = System.Web.HttpUtility.ParseQueryString(string.Empty);
            query["map"] = mapName;
            uri.Query = query.ToString();
            _webWindow.NavigateToFile(uri.ToString());
            _webWindow.Panel!.OnWebViewInitializedAction = () =>
            {
                // The life cycle of the editor window is independent of the running environment (the screenshot can be opened without starting the screenshot), and the bridge object only receives configuration
                _webWindow.Panel!.WebView.CoreWebView2.AddHostObjectToScript("mapEditorWebBridge", new MapEditorWebBridge(Config));
                _webWindow.Panel!.WebView.CoreWebView2.AddHostObjectToScript("fileAccessBridge", new FileAccessBridge(Global.Absolute("User/AutoPathing")));
            };
            _webWindow.Show();
        }
        else
        {
            _webWindow.Activate();
        }
    }
}
