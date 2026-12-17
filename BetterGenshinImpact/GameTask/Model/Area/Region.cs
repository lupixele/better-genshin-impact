using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.GameTask.Model.Area.Converter;
using BetterGenshinImpact.Core.Mask;
using OpenCvSharp;
using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using BetterGenshinImpact.GameTask.Common;
using Vanara.PInvoke;

namespace BetterGenshinImpact.GameTask.Model.Area;

/// <summary>
/// Area base class
/// Used to describe an area, which can be a rectangle or a point
/// </summary>
public class Region : IDisposable
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }

    public int Top
    {
        get => Y;
        set => Y = value;
    }

    /// <summary>
    /// Gets the y-coordinate that is the sum of the Y and Height property values of this Rect structure.
    /// </summary>
    public int Bottom => Y + Height;

    /// <summary>
    /// Gets the x-coordinate of the left edge of this Rect structure.
    /// </summary>
    public int Left
    {
        get => X;
        set => X = value;
    }

    /// <summary>
    /// Gets the x-coordinate that is the sum of X and Width property values of this Rect structure.
    /// </summary>
    public int Right => X + Width;

    /// <summary>
    /// Store the result text of OCR recognition
    /// </summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>
    /// Template matching score, the larger the value, the higher the degree of matching; the non-template matching result is null.
    /// </summary>
    public double? MatchScore { get; set; }

    public Region()
    {
    }

    public Region(int x, int y, int width, int height, Region? owner = null, INodeConverter? converter = null, IMaskWindowDrawingBoard? drawingBoard = null)
    {
        X = x;
        Y = y;
        Width = width;
        Height = height;
        Prev = owner;
        PrevConverter = converter;
        DrawingBoard = drawingBoard ?? owner?.DrawingBoard ?? NullMaskWindowDrawingBoard.Instance;
    }

    public Region(Rect rect, Region? owner = null, INodeConverter? converter = null) : this(rect.X, rect.Y, rect.Width, rect.Height, owner, converter)
    {
    }

    public Region? Prev { get; }

    /// <summary>
    /// Converter for the coordinates of nodes in this area to the previous area
    /// </summary>
    public INodeConverter? PrevConverter { get; }

    /// <summary>
    /// Mask window drawing entrance. Passed in when the root region is created, the sub-regions will be automatically inherited; Regions that are not under the screenshot area tree will be empty.
    /// </summary>
    public IMaskWindowDrawingBoard DrawingBoard { get; } = NullMaskWindowDrawingBoard.Instance;

    // public List<Region>? NextChildren { get; protected set; }

    /// <summary>
    /// Click the center of [yourself] in the background
    /// </summary>
    public void BackgroundClick()
    {
        User32.GetCursorPos(out var p);
        this.Move();  // The actual mouse must be moved (front channel)
        InputHub.Background.Mouse.LeftButtonClick(); // Backchannel click
        Thread.Sleep(10);
        DesktopRegion.DesktopRegionMove(p.X, p.Y); // Move the mouse back to its original position
    }

    /// <summary>
    /// Click the center of [yourself]
    /// region.Derive(x,y).Click() is equivalent to region.ClickTo(x,y)
    /// </summary>
    public Region Click()
    {
        // Relative to itself is 0, 0 coordinates
        ClickTo(0, 0, Width, Height);
        return this;
    }
    
    public Region DoubleClick()
    {
        // Relative to itself is 0, 0 coordinates
        ClickTo(0, 0, Width, Height);
        // Region does not hold the running environment and only has a fixed interval between two clicks.
        Thread.Sleep(60);
        ClickTo(0, 0, Width, Height);
        return this;
    }

    /// <summary>
    /// Click [specify location] in the area
    /// region.Derive(x,y).Click() is equivalent to region.ClickTo(x,y)
    /// </summary>
    /// <param name="x"></param>
    /// <param name="y"></param>
    public void ClickTo(int x, int y)
    {
        ClickTo(x, y, 0, 0);
    }

    public void ClickTo(double dx, double dy)
    {
        var x = (int)Math.Round(dx);
        var y = (int)Math.Round(dy);
        ClickTo(x, y, 0, 0);
    }

    /// <summary>
    /// Click the center of the [specified rectangular area] within the area
    /// </summary>
    /// <param name="x"></param>
    /// <param name="y"></param>
    /// <param name="w"></param>
    /// <param name="h"></param>
    /// <exception cref="Exception"></exception>
    public void ClickTo(int x, int y, int w, int h)
    {
        var res = ConvertRes<DesktopRegion>.ConvertPositionToTargetRegion(x, y, w, h, this);
        res.TargetRegion.DesktopRegionClick(res.X, res.Y, res.Width, res.Height);
    }

    /// <summary>
    /// Move to the center of [own]
    /// region.Derive(x,y).Move() is equivalent to region.MoveTo(x,y)
    /// </summary>
    public void Move()
    {
        // Relative to itself is 0, 0 coordinates
        MoveTo(0, 0, Width, Height);
    }

    /// <summary>
    /// Move to the area [specified location]
    /// region.Derive(x,y).Move() is equivalent to region.MoveTo(x,y)
    /// </summary>
    /// <param name="x"></param>
    /// <param name="y"></param>
    public void MoveTo(int x, int y)
    {
        MoveTo(x, y, 0, 0);
    }

    /// <summary>
    /// Move to the center of the [specified rectangular area] within the area
    /// </summary>
    /// <param name="x"></param>
    /// <param name="y"></param>
    /// <param name="w"></param>
    /// <param name="h"></param>
    /// <exception cref="Exception"></exception>
    public void MoveTo(int x, int y, int w, int h)
    {
        var res = ConvertRes<DesktopRegion>.ConvertPositionToTargetRegion(x, y, w, h, this);
        res.TargetRegion.DesktopRegionMove(res.X, res.Y, res.Width, res.Height);
    }

    /// <summary>
    /// Draw [yourself] directly in the mask window
    /// </summary>
    /// <param name="name">Draw group name</param>
    /// <param name="pen">Line style, if empty, use the default style </param>
    public void DrawSelf(string name, Pen? pen = null)
    {
        // Relative to itself is 0, 0 coordinates
        DrawRect(0, 0, Width, Height, name, pen);
    }

    /// <summary>
    /// Draw the [specified area] under the current area directly in the mask window
    /// </summary>
    public void DrawRect(int x, int y, int w, int h, string name, Pen? pen = null)
    {
        DrawingBoard.Set(name, ToMaskWindowDrawingRect(x, y, w, h, pen));
    }

    public void DrawRect(Rect rect, string name, Pen? pen = null)
    {
        DrawingBoard.Set(name, ToMaskWindowDrawingRect(rect.X, rect.Y, rect.Width, rect.Height, pen));
    }

    /// <summary>
    /// Convert [self] to the mask window to draw a rectangle
    /// </summary>
    public MaskWindowDrawingRect SelfToMaskWindowDrawingRect(Pen? pen = null)
    {
        // Relative to itself is 0, 0 coordinates
        return ToMaskWindowDrawingRect(0, 0, Width, Height, pen);
    }

    /// <summary>
    /// Convert [specified area] to the mask window to draw a rectangle
    /// </summary>
    public MaskWindowDrawingRect ToMaskWindowDrawingRect(Rect rect, Pen? pen = null)
    {
        return ToMaskWindowDrawingRect(rect.X, rect.Y, rect.Width, rect.Height, pen);
    }

    /// <summary>
    /// Convert [specified area] to the mask window to draw a rectangle, the coordinates are the physical pixels of the game capture area
    /// </summary>
    /// <exception cref="Exception">The current area is not under the game capture area tree</exception>
    public MaskWindowDrawingRect ToMaskWindowDrawingRect(int x, int y, int w, int h, Pen? pen = null)
    {
        var res = ConvertRes<GameCaptureRegion>.ConvertPositionToTargetRegion(x, y, w, h, this);
        return new MaskWindowDrawingRect(
            new System.Windows.Rect(res.X, res.Y, res.Width, res.Height),
            MaskWindowDrawingStroke.FromPen(pen));
    }

    /// <summary>
    /// Convert [specified straight line] to draw a straight line in the mask window, the coordinates are the physical pixels of the game capture area
    /// </summary>
    public MaskWindowDrawingLine ToMaskWindowDrawingLine(int x1, int y1, int x2, int y2, Pen? pen = null)
    {
        var res1 = ConvertRes<GameCaptureRegion>.ConvertPositionToTargetRegion(x1, y1, 0, 0, this);
        var res2 = ConvertRes<GameCaptureRegion>.ConvertPositionToTargetRegion(x2, y2, 0, 0, this);
        return new MaskWindowDrawingLine(
            new System.Windows.Point(res1.X, res1.Y),
            new System.Windows.Point(res2.X, res2.Y),
            MaskWindowDrawingStroke.FromPen(pen));
    }

    public void DrawLine(int x1, int y1, int x2, int y2, string name, Pen? pen = null)
    {
        DrawingBoard.Set(name, ToMaskWindowDrawingLine(x1, y1, x2, y2, pen));
    }

    public Rect ConvertSelfPositionToGameCaptureRegion()
    {
        return ConvertPositionToGameCaptureRegion(X, Y, Width, Height);
    }

    public Rect ConvertPositionToGameCaptureRegion(int x, int y, int w, int h)
    {
        var res = ConvertRes<GameCaptureRegion>.ConvertPositionToTargetRegion(x, y, w, h, this);
        return res.ToRect();
    }

    public (int, int) ConvertPositionToGameCaptureRegion(int x, int y)
    {
        var res = ConvertRes<GameCaptureRegion>.ConvertPositionToTargetRegion(x, y, 0, 0, this);
        return (res.X, res.Y);
    }

    public (int, int) ConvertPositionToDesktopRegion(int x, int y)
    {
        var res = ConvertRes<DesktopRegion>.ConvertPositionToTargetRegion(x, y, 0, 0, this);
        return (res.X, res.Y);
    }

    public Rect ToRect()
    {
        return new Rect(X, Y, Width, Height);
    }

    /// <summary>
    /// The scaling ratio of the screenshot frame (game capture area) to 1080P, which may be greater than 1.
    /// Deduced from the area tree, consistent with ISystemInfo.ScaleTo1080PRatio when binding; calculated according to the size of the tree root when not under the screenshot area tree
    /// </summary>
    public double GetScaleTo1080PRatio()
    {
        var root = GetCaptureFrame();
        return Math.Min(root.Width / 1920d, root.Height / 1080d);
    }

    /// <summary>
    /// The screenshot frame uses 1080P as the standard material scaling ratio, which will not be greater than 1. Consistent with ISystemInfo.AssetScale when binding
    /// </summary>
    public double GetAssetScale()
    {
        return Math.Min(1d, GetScaleTo1080PRatio());
    }

    /// <summary>
    /// The size of the screenshot frame after normalization to 1080P (scaled down when larger than 1080P), that is, the size of the entire frame actually processed by the task.
    /// Consistent with the width and height of ISystemInfo.ScaleMax1080PCaptureRect when binding
    /// </summary>
    public OpenCvSharp.Size GetScaleMax1080PFrameSize()
    {
        var root = GetCaptureFrame();
        if (root.Width > 1920 || root.Height > 1080)
        {
            var scale = Math.Min(root.Width / 1920d, root.Height / 1080d);
            return new OpenCvSharp.Size((int)(root.Width / scale), (int)(root.Height / scale));
        }

        return new OpenCvSharp.Size(root.Width, root.Height);
    }

    /// <summary>
    /// Find the game capture area (original screenshot frame) up the area tree; return to the root of the tree if not found
    /// </summary>
    private Region GetCaptureFrame()
    {
        var current = this;
        while (current is not GameCaptureRegion && current.Prev is { } prev)
        {
            current = prev;
        }

        return current;
    }

    /// <summary>
    /// Create a new region
    /// Please use using var newRegion
    /// </summary>
    /// <returns></returns>
    public ImageRegion ToImageRegion()
    {
        if (this is ImageRegion imageRegion)
        {
            Debug.WriteLine("ToImageRegion but already an ImageRegion");
            return imageRegion;
        }

        var res = ConvertRes<ImageRegion>.ConvertPositionToTargetRegion(0, 0, Width, Height, this);
        var newRegion = new ImageRegion(new Mat(res.TargetRegion.SrcMat, res.ToRect()), X, Y, Prev, PrevConverter);
        return newRegion;
    }

    public bool IsEmpty()
    {
        return Width == 0 && Height == 0 && X == 0 && Y == 0;
    }

    /// <summary>
    /// Semantic packaging
    /// </summary>
    /// <returns></returns>
    public bool IsExist()
    {
        return !IsEmpty();
    }

    public virtual void Dispose()
    {
        // Release all child nodes
        // NextChildren?.ForEach(x => x.Dispose());
    }

    /// <summary>
    /// Derive a region of point type
    /// </summary>
    /// <param name="x"></param>
    /// <param name="y"></param>
    /// <returns></returns>
    public Region Derive(int x, int y)
    {
        return Derive(x, y, 0, 0);
    }

    /// <summary>
    /// Derive an area of ​​type rectangle
    /// </summary>
    /// <param name="x"></param>
    /// <param name="y"></param>
    /// <param name="w"></param>
    /// <param name="h"></param>
    /// <returns></returns>
    public Region Derive(int x, int y, int w, int h)
    {
        return new Region(x, y, w, h, this, new TranslationConverter(x, y), DrawingBoard);
    }

    public Region Derive(Rect rect)
    {
        return Derive(rect.X, rect.Y, rect.Width, rect.Height);
    }
}
