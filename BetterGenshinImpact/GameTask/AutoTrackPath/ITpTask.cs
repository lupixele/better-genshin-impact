using System.Collections.Generic;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.AutoTrackPath.Model;
using BetterGenshinImpact.GameTask.Model.Area;
using OpenCvSharp;

namespace BetterGenshinImpact.GameTask.AutoTrackPath;

/// <summary>
/// Teleportation tasks: large map transmission, as well as large map operations such as opening the large map, switching areas, moving and zooming the map, identifying map locations, etc.
/// The caller is created through <see cref="ITpTaskFactory"/>, and each instance is bound to the running environment, configuration and cancellation token when created.
/// </summary>
/// <remarks>
/// The built-in implementation is <see cref="TpTask"/>, and plugins can provide a complete set of other implementations.
/// State is shared between calls on the same instance (e.g. country center remembered after switching regions, zoom calibration), and callers are called sequentially, not concurrently.
/// There needs to be a delay between the internal keyboard and mouse operations and screenshots according to the project agreement (the game response is about 30 to 60 ms, and input too fast at 30 fps will be lost).
/// </remarks>
public interface ITpTask
{
    /// <summary>
    /// Teleport to the Seven-Heaven God Statue specified in the configuration (or the nearest Seven-Heaven God Statue), move to the statue according to the configuration and wait for blood to return.
    /// </summary>
    Task TpToStatueOfTheSeven();

    /// <summary>
    /// Release all keys and open the big map interface; return directly when already on the big map. Throws an exception on failure.
    /// </summary>
    /// <param name="retryCount">Number of retries. </param>
    /// <param name="mapName">The name of the map to be opened. Some maps are opened slowly; when it is null, it will be processed as Tewatt. </param>
    Task OpenBigMapUi(int retryCount = 3, string? mapName = null);

    /// <summary>
    /// Make sure you are in the big map interface and open it when you are not there; if the opening fails, return to the main interface and try again. If it still fails, an exception will be thrown.
    /// </summary>
    /// <param name="mapName">The name of the map to be opened; if it is null, it will be processed as Teyvat. </param>
    Task CheckInBigMapUi(string? mapName = null);

    /// <summary>
    /// Teleport to the nearest teleport point from (tpX, tpY) through the big map. It contains timeout and retry internally, and ends in the main interface.
    /// </summary>
    /// <param name="tpX">Target x coordinate (Genshin Impact coordinate system). </param>
    /// <param name="tpY">Target y coordinate (Genshin Impact coordinate system). </param>
    /// <param name="mapName">Map name. </param>
    /// <param name="force">Force (tpX, tpY) as the click target instead of taking the nearest teleport point. </param>
    /// <returns>The coordinates actually transmitted. </returns>
    Task<(double, double)> Tp(double tpX, double tpY, string mapName = "Teyvat", bool force = false);

    /// <summary>
    /// Move the large map so that the specified coordinates enter the clickable area. The movement may not be accurate, the caller can try again.
    /// </summary>
    /// <param name="x">Target x-coordinate. </param>
    /// <param name="y">Target y coordinate. </param>
    /// <param name="mapName">Map name. </param>
    /// <param name="finalZoomLevel">The minimum zoom level to reach the target point, only takes effect when map zoom is enabled. </param>
    Task MoveMapTo(double x, double y, string mapName, double finalZoomLevel = 2);

    /// <summary>
    /// Move the target to the clickable area and click the specified coordinates on the big map. An exception is thrown when the target does not move into the clickable area.
    /// </summary>
    /// <param name="x">Target x-coordinate. </param>
    /// <param name="y">Target y coordinate. </param>
    /// <param name="mapName">Map name. </param>
    Task ClickMapPoint(double x, double y, string mapName);

    /// <summary>
    /// Hold down the left button and drag from (x1, y1) to (x2, y2). The coordinates are the coordinates of the game area under 1080P.
    /// </summary>
    Task MouseClickAndMove(int x1, int y1, int x2, int y2);

    /// <summary>
    /// Adjust the large map zoom level from zoomLevel to targetZoomLevel.
    /// 1.0 is the largest map (the top of the zoom bar), and 6.0 is the smallest map (the bottom).
    /// </summary>
    /// <param name="zoomLevel">Current zoom level; re-identify if invalid value. </param>
    /// <param name="targetZoomLevel">Target zoom level. </param>
    Task AdjustMapZoomLevel(double zoomLevel, double targetZoomLevel);

    /// <summary>
    /// Identify the center coordinates of the large map and throw an exception if it fails.
    /// </summary>
    /// <param name="mapName">Map name. </param>
    Point2f GetPositionFromBigMap(string mapName);

    /// <summary>
    /// Identify the center coordinates of the large map and return null if failed.
    /// </summary>
    /// <param name="mapName">Map name. </param>
    Point2f? GetPositionFromBigMapNullable(string mapName);

    /// <summary>
    /// Identify the range of the current big map field of view in the entire map (Genshin Impact coordinate system), and throw an exception after multiple failed retries.
    /// </summary>
    /// <param name="mapName">Map name. </param>
    Rect GetBigMapRect(string mapName);

    /// <summary>
    /// Identify the center coordinates of the large map and throw an exception if it fails.
    /// </summary>
    /// <param name="mapName">Map name. </param>
    Point2f GetBigMapCenterPoint(string mapName);

    /// <summary>
    /// Get the n teleport points closest to (x, y).
    /// </summary>
    /// <param name="x">x coordinate. </param>
    /// <param name="y">y coordinate. </param>
    /// <param name="mapName">Map name. </param>
    /// <param name="n">Quantity, at least 1. </param>
    List<GiTpPosition> GetNearestNTpPoints(double x, double y, string mapName, int n = 1);

    /// <summary>
    /// Switch to the country closest to (x, y) by distance; do not switch when the current field of view is already very close.
    /// </summary>
    /// <param name="x">Target x-coordinate. </param>
    /// <param name="y">Target y coordinate. </param>
    /// <param name="forceCountry">The country to be used when switching is required. If it is null, select based on distance. </param>
    /// <returns>Whether the region has been switched. </returns>
    Task<bool> SwitchRecentlyCountryMap(double x, double y, string? forceCountry = null);

    /// <summary>
    /// Switch areas in the big map (country, independent map, Dust Song Pot, etc.), and throw an exception when it fails.
    /// </summary>
    /// <param name="areaName">The Chinese name of the region, such as "Mond", "Strata Rock Abyss" and "Chen Song Pot". </param>
    Task SwitchArea(string areaName);

    /// <summary>
    /// Identifies zoom level from large map screenshot, 1.0 to 6.0.
    /// </summary>
    /// <param name="region">Screenshot of the big map. </param>
    double GetBigMapZoomLevel(ImageRegion region);
}
