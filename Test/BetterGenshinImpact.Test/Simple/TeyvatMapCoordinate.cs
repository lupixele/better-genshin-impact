using BetterGenshinImpact.Core.Recognition.OpenCv;
using OpenCvSharp;
using System;

namespace BetterGenshinImpact.GameTask.Common.Map;

/// <summary>
/// Map coordinate system conversion
/// 1. Genshin Impact Game Coordinate System Game
/// 2. BetterGI main map 1024 block coordinate system Main1024
///
/// Deprecated, please use TeyvatMap instead
/// </summary>
[Obsolete]
public class TeyvatMapCoordinate
{
    #region 每次地图扩大都要更新的参数

    public static readonly int GameMapRows = 13; // The number of rows of map tiles in game coordinates
    public static readonly int GameMapCols = 18; // The number of columns of map tiles in game coordinates
    public static readonly int GameMapUpRows = 5; // The number of lines from the upper left corner to the map origin in game coordinates
    public static readonly int GameMapLeftCols = 11; // The number of columns from the upper left corner to the map origin in game coordinates
    
    public static readonly int Main2048Width = GameMapCols * 2048;
    public static readonly int Main2048Height = GameMapRows * 2048;
    
    public static readonly int Main256Width = GameMapCols * 256;
    public static readonly int Main256Height = GameMapRows * 256;

    #endregion 每次地图扩大都要更新的参数

    public static readonly int GameMapBlockWidth = 1024; // The length and width of the game map tiles

    /// <summary>
    /// Genshin Impact Game Coordinate System -> Main Map 1024 Block Coordinate System
    /// </summary>
    /// <param name="position">[a,b,c]</param>
    /// <returns></returns>
    public static Point GameToMain1024(decimal[] position)
    {
        // Round to even
        var a = (int)Math.Round(position[0]); // Up
        var c = (int)Math.Round(position[2]); // Left

        // Convert the 1024 block coordinates. The positive axis of the big map coordinate system is towards the upper left direction.
        // Write here the block coordinates of the upper-left corner (GameMapUpRows, GameMapLeftCols)/(top, left). As of version 4.5, the block coordinates of the upper-left corner are (5,7)

        return new Point((GameMapLeftCols + 1) * GameMapBlockWidth - c, (GameMapUpRows + 1) * GameMapBlockWidth - a);
    }

    /// <summary>
    /// Main map 1024 block coordinate system -> Genshin Impact game coordinate system
    /// </summary>
    /// <param name="point"></param>
    /// <returns></returns>
    public static Point Main1024ToGame(Point point)
    {
        return new Point((GameMapLeftCols + 1) * GameMapBlockWidth - point.X, (GameMapUpRows + 1) * GameMapBlockWidth - point.Y);
    }

    /// <summary>
    /// Genshin Impact Game Coordinate System -> Main Map 2048 Block Coordinate System
    /// </summary>
    /// <param name="position">[a,b,c]</param>
    /// <returns></returns>
    public static Point GameToMain2048(decimal[] position)
    {
        var a = position[0]; // Up
        var c = position[2]; // Left

        // Convert the 1024 block coordinates. The positive axis of the big map coordinate system is towards the upper left direction.
        // Write here the block coordinates of the upper-left corner (GameMapUpRows, GameMapLeftCols)/(top, left). As of version 4.5, the block coordinates of the upper-left corner are (5,7)

        return new Point((int)(((GameMapLeftCols + 1) * GameMapBlockWidth - c) * 2), (int)(((GameMapUpRows + 1) * GameMapBlockWidth - a) * 2));
    }

    /// <summary>
    /// Genshin Impact Game Coordinate System -> Main Map 2048 Block Coordinate System
    /// </summary>
    /// <param name="point">(c,a)</param>
    /// <returns></returns>
    public static Point GameToMain2048(Point point)
    {
        return new Point(((GameMapLeftCols + 1) * GameMapBlockWidth - point.X) * 2, ((GameMapUpRows + 1) * GameMapBlockWidth - point.Y) * 2);
    }

    /// <summary>
    /// Genshin Impact Game Coordinate System -> Main Map 2048 Block Coordinate System
    /// </summary>
    /// <returns></returns>
    public static (double x, double y) GameToMain2048(double c, double a)
    {
        // Convert the 1024 block coordinates. The positive axis of the big map coordinate system is towards the upper left direction.
        // Write here the block coordinates of the upper-left corner (GameMapUpRows, GameMapLeftCols)/(top, left). As of version 4.5, the block coordinates of the upper-left corner are (5,7)

        return new(((GameMapLeftCols + 1) * GameMapBlockWidth - c) * 2, ((GameMapUpRows + 1) * GameMapBlockWidth - a) * 2);
    }

    public static Rect GameToMain2048(Rect rect)
    {
        var center = rect.GetCenterPoint();
        // Convert center point coordinates
        (double newX, double newY) = GameToMain2048(center.X, center.Y);

        // Returns the converted rectangular coordinates
        return new Rect((int)Math.Round(newX) - rect.Width, (int)Math.Round(newY) - rect.Height, rect.Width * 2, rect.Height * 2);
    }

    /// <summary>
    /// Main map 2048 block coordinate system -> Genshin Impact game coordinate system
    /// </summary>
    /// <param name="point"></param>
    /// <returns></returns>
    public static Point Main2048ToGame(Point point)
    {
        return new Point((GameMapLeftCols + 1) * GameMapBlockWidth - point.X / 2, (GameMapUpRows + 1) * GameMapBlockWidth - point.Y / 2);
    }

    public static Point2f Main2048ToGame(Point2f point)
    {
        return new Point2f((GameMapLeftCols + 1) * GameMapBlockWidth - point.X / 2f, (GameMapUpRows + 1) * GameMapBlockWidth - point.Y / 2f);
    }

    /// <summary>
    /// Main map 2048 block coordinate system -> Genshin Impact game coordinate system
    /// </summary>
    /// <param name="rect"></param>
    /// <returns></returns>
    public static Rect Main2048ToGame(Rect rect)
    {
        var center = rect.GetCenterPoint();
        var point = Main2048ToGame(center);
        return new Rect(point.X - rect.Width / 4, point.Y - rect.Height / 4, rect.Width / 2, rect.Height / 2);
    }
}
