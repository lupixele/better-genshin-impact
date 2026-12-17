using OpenCvSharp;

namespace BetterGenshinImpact.GameTask.Common.Map.Maps.Base;

/// <summary>
/// Independent map interface
/// The naming using Scene is consistent with Genshin Impact’s internal naming.
/// Each independent map is a scene
/// </summary>
public interface ISceneMap
{
    void WarmUp();
    
    /// <summary>
    /// Get the position of the large map on the entire map
    /// </summary>
    /// <param name="greyBigMapMat"></param>
    /// <returns></returns>
    Point2f GetBigMapPosition(Mat greyBigMapMat);

    /// <summary>
    /// Narrow the matching range based on the expected center and obtain the position of the large map on the entire map
    /// </summary>
    Point2f GetBigMapPosition(Mat greyBigMapMat, Point2f expectedCenter);

    /// <summary>
    /// Get the position of the large map on the entire map (rectangle, including zoom information)
    /// </summary>
    /// <param name="greyBigMapMat"></param>
    /// <returns></returns>
    Rect GetBigMapRect(Mat greyBigMapMat);

    /// <summary>
    /// Get the position of the minimap on the entire map
    /// </summary>
    /// <param name="greyMiniMapMat"></param>
    /// <returns></returns>
    Point2f GetMiniMapPosition(Mat greyMiniMapMat);

    /// <summary>
    /// Get the position of the minimap on the entire map
    /// Narrow the matching range based on the coordinates of the previous position to speed up the acquisition speed
    /// </summary>
    /// <param name="greyMiniMapMat"></param>
    /// <param name="prevX"></param>
    /// <param name="prevY"></param>
    /// <returns></returns>
    Point2f GetMiniMapPosition(Mat greyMiniMapMat, float prevX, float prevY);

    #region 坐标系转换

    /// <summary>
    /// Map image coordinate system -> Genshin Impact game coordinate system
    /// </summary>
    /// <param name="imageCoordinates"></param>
    /// <returns></returns>
    Point2f? ConvertImageCoordinatesToGenshinMapCoordinates(Point2f imageCoordinates);
    
    Rect? ConvertImageCoordinatesToGenshinMapCoordinates(Rect rect);

    /// <summary>
    /// Genshin Impact Game Coordinate System -> Map Image Coordinate System
    /// </summary>
    /// <param name="genshinMapCoordinates"></param>
    /// <returns></returns>
    Point2f ConvertGenshinMapCoordinatesToImageCoordinates(Point2f? genshinMapCoordinates);
    
    Rect ConvertGenshinMapCoordinatesToImageCoordinates(Rect? rect);

    #endregion
}
