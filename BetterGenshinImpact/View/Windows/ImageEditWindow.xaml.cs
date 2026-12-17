using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Helpers.Ui;
using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BetterGenshinImpact.View.Windows;

/// <summary>
/// Background image editing dialog box: supports 90° step rotation and mouse drag and crop.
/// Rotation is achieved by reconstructing the bitmap through TransformedBitmap; the cropping box coordinates are always stored as "pixel coordinates of the currently edited bitmap".
/// To avoid coordinate misalignment after window scaling/rotation, directly map it to Int32Rect and hand it to CroppedBitmap when saving.
/// </summary>
public partial class ImageEditWindow
{
    private readonly string _sourcePath;
    private BitmapSource _originalImage = null!;
    private BitmapSource _editImage = null!; // Current editing status with rotation effect
    private int _rotation; // 0/90/180/270, applied to _editImage

    // Cropping area (editing bitmap pixel coordinates), Empty means no cropping
    private Rect _cropPx = Rect.Empty;

    // drag state
    private Point _dragStartPx; // Pixel coordinates when pressed
    private Rect _dragOrigPx; // Crop box when pressed
    private DragMode _mode;

    private enum DragMode
    {
        None,
        Create, // Create a new selection
        Move, // Move selection
        Resize // Edge scaling (while recording active edges)
    }

    private enum ResizeEdge
    {
        None = 0,
        Left = 1,
        Top = 2,
        Right = 4,
        Bottom = 8
    }

    private ResizeEdge _activeEdges;

    /// <summary>Editing result: The configured image path should eventually be written; null means cancel. </summary>
    public string? ResultImagePath { get; private set; }

    public ImageEditWindow(string imagePath)
    {
        _sourcePath = imagePath;
        InitializeComponent();
        SourceInitialized += (s, e) => WindowHelper.TryApplySystemBackdrop(this);
        Loaded += (_, _) => LoadImage();
    }

    private void LoadImage()
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad; // Immediately load into memory, the source file is not locked and can be overwritten and saved at any time
            bmp.UriSource = new Uri(_sourcePath);
            bmp.EndInit();
            bmp.Freeze();
            _originalImage = NormalizeDpi(bmp);
        }
        catch (Exception e)
        {
            ThemedMessageBox.Show($"Image loading failed: {e.Message}", "mistake", MessageBoxButton.OK, ThemedMessageBox.MessageBoxIcon.Error);
            DialogResult = false;
            return;
        }

        _editImage = _originalImage;
        PreviewImage.Source = _editImage;
        UpdateInfoText();
    }

    /// <summary>
    /// Normalizes the bitmap to 96 DPI (pixel data unchanged, only DPI metadata rewritten).
    /// WPF's Image control is laid out according to device-independent dimensions (PixelWidth × 96 / DpiX),
    /// Without normalization, the display aspect ratio of non-isometric DPI images (such as some scans) will not be consistent with the pixel aspect ratio.
    /// As a result, the cropping frame and the base image are misaligned, and the saved result does not match the user's selection area.
    /// After normalization, DIP size == pixel size, canvas coordinate mapping logic remains simple and correct.
    /// </summary>
    private static BitmapSource NormalizeDpi(BitmapSource source)
    {
        if (Math.Abs(source.DpiX - 96) < 0.5 && Math.Abs(source.DpiY - 96) < 0.5)
        {
            return source;
        }

        var format = source.Format;
        var stride = (source.PixelWidth * format.BitsPerPixel + 7) / 8;
        var buffer = new byte[stride * source.PixelHeight];
        source.CopyPixels(buffer, stride, 0);
        var normalized = BitmapSource.Create(source.PixelWidth, source.PixelHeight, 96, 96, format, source.Palette, buffer, stride);
        normalized.Freeze();
        return normalized;
    }

    private void UpdateInfoText()
    {
        var text = $"{_editImage.PixelWidth} × {_editImage.PixelHeight} px";
        if (!_cropPx.IsEmpty)
        {
            text += $"｜ Cropping area {(int)_cropPx.Width} × {(int)_cropPx.Height} px";
        }

        InfoText.Text = text;
    }

    #region 坐标映射（画布显示坐标 <-> 位图像素坐标）

    /// <summary>Uniform stretch, display coordinates = offset + pixel × scale. </summary>
    private (double scale, double offX, double offY) GetViewMapping()
    {
        var iw = (double)_editImage.PixelWidth;
        var ih = (double)_editImage.PixelHeight;
        var cw = CropCanvas.ActualWidth;
        var ch = CropCanvas.ActualHeight;
        if (iw <= 0 || ih <= 0 || cw <= 0 || ch <= 0)
        {
            return (1, 0, 0);
        }

        var s = Math.Min(cw / iw, ch / ih);
        return (s, (cw - iw * s) / 2, (ch - ih * s) / 2);
    }

    private Point DisplayToPixel(Point p)
    {
        var (s, ox, oy) = GetViewMapping();
        return new Point((p.X - ox) / s, (p.Y - oy) / s);
    }

    private Point PixelToDisplay(Point p)
    {
        var (s, ox, oy) = GetViewMapping();
        return new Point(p.X * s + ox, p.Y * s + oy);
    }

    /// <summary>Convert the pixel cropping box to the Rectangle position size on the canvas. </summary>
    private void UpdateCropVisual()
    {
        if (_cropPx.IsEmpty)
        {
            CropRect.Visibility = Visibility.Collapsed;
        }
        else
        {
            var tl = PixelToDisplay(new Point(_cropPx.X, _cropPx.Y));
            var br = PixelToDisplay(new Point(_cropPx.X + _cropPx.Width, _cropPx.Y + _cropPx.Height));
            Canvas.SetLeft(CropRect, Math.Min(tl.X, br.X));
            Canvas.SetTop(CropRect, Math.Min(tl.Y, br.Y));
            CropRect.Width = Math.Abs(br.X - tl.X);
            CropRect.Height = Math.Abs(br.Y - tl.Y);
            CropRect.Visibility = CropRect.Width > 4 && CropRect.Height > 4
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
    }

    #endregion

    #region 裁剪框鼠标交互

    private void CropCanvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_originalImage is not { }) return;

        var mouse = e.GetPosition(CropCanvas);
        var px = DisplayToPixel(mouse);

        if (_cropPx.IsEmpty)
        {
            _mode = DragMode.Create;
            _dragStartPx = px;
            _cropPx = new Rect(px, px);
        }
        else
        {
            _activeEdges = HitTestEdges(px);
            if (_activeEdges != ResizeEdge.None)
            {
                _mode = DragMode.Resize;
            }
            else if (RectContains(_cropPx, px))
            {
                _mode = DragMode.Move;
            }
            else
            {
                // Click outside the box: reopen a selection
                _mode = DragMode.Create;
                _dragStartPx = px;
                _cropPx = new Rect(px, px);
            }

            _dragOrigPx = _cropPx;
        }

        _dragStartPx = px;
        CropCanvas.CaptureMouse();
        UpdateCropVisual();
        e.Handled = true;
    }

    private void CropCanvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (_mode == DragMode.None || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var px = DisplayToPixel(e.GetPosition(CropCanvas));
        var imgW = (double)_editImage.PixelWidth;
        var imgH = (double)_editImage.PixelHeight;

        switch (_mode)
        {
            case DragMode.Create:
            {
                var x1 = Math.Clamp(Math.Min(_dragStartPx.X, px.X), 0, imgW);
                var y1 = Math.Clamp(Math.Min(_dragStartPx.Y, px.Y), 0, imgH);
                var x2 = Math.Clamp(Math.Max(_dragStartPx.X, px.X), 0, imgW);
                var y2 = Math.Clamp(Math.Max(_dragStartPx.Y, px.Y), 0, imgH);
                _cropPx = new Rect(x1, y1, x2 - x1, y2 - y1);
                break;
            }
            case DragMode.Move:
            {
                var dx = px.X - _dragStartPx.X;
                var dy = px.Y - _dragStartPx.Y;
                var nx = Math.Clamp(_dragOrigPx.X + dx, 0, imgW - _dragOrigPx.Width);
                var ny = Math.Clamp(_dragOrigPx.Y + dy, 0, imgH - _dragOrigPx.Height);
                _cropPx = new Rect(nx, ny, _dragOrigPx.Width, _dragOrigPx.Height);
                break;
            }
            case DragMode.Resize:
            {
                var r = _dragOrigPx;
                var left = r.X;
                var top = r.Y;
                var right = r.X + r.Width;
                var bottom = r.Y + r.Height;
                if (_activeEdges.HasFlag(ResizeEdge.Left)) left = Math.Clamp(px.X, 0, right - MinPx);
                if (_activeEdges.HasFlag(ResizeEdge.Top)) top = Math.Clamp(px.Y, 0, bottom - MinPx);
                if (_activeEdges.HasFlag(ResizeEdge.Right)) right = Math.Clamp(px.X, left + MinPx, imgW);
                if (_activeEdges.HasFlag(ResizeEdge.Bottom)) bottom = Math.Clamp(px.Y, top + MinPx, imgH);
                _cropPx = new Rect(left, top, right - left, bottom - top);
                break;
            }
        }

        UpdateCropVisual();
        UpdateInfoText();
        e.Handled = true;
    }

    private void CropCanvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_mode == DragMode.None)
        {
            return;
        }

        CropCanvas.ReleaseMouseCapture();
        // If the selection is too small, it will be regarded as an accidental touch and will be cleared directly.
        if (!_cropPx.IsEmpty && (_cropPx.Width < MinPx || _cropPx.Height < MinPx))
        {
            _cropPx = Rect.Empty;
        }

        _mode = DragMode.None;
        _activeEdges = ResizeEdge.None;
        UpdateCropVisual();
        UpdateInfoText();
        e.Handled = true;
    }

    private void CropCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateCropVisual(); // After the window is scaled, the cropping box is redrawn according to the new mapping ratio.
    }

    /// <summary>Minimum selection (pixels) to prevent 1px waste box from being dragged out. </summary>
    private const double MinPx = 8;

    /// <summary> Determine whether the point hits a certain side of the cropping box (the tolerance is converted into image pixels based on display pixels). </summary>
    private ResizeEdge HitTestEdges(Point px)
    {
        if (_cropPx.IsEmpty) return ResizeEdge.None;

        var (s, _, _) = GetViewMapping();
        var tol = Math.Max(4 / s, MinPx / 2); // 4 Display pixel hit tolerance
        var r = _cropPx;
        var edges = ResizeEdge.None;
        if (Math.Abs(px.X - r.X) <= tol && px.Y >= r.Y - tol && px.Y <= r.Y + r.Height + tol) edges |= ResizeEdge.Left;
        if (Math.Abs(px.X - (r.X + r.Width)) <= tol && px.Y >= r.Y - tol && px.Y <= r.Y + r.Height + tol) edges |= ResizeEdge.Right;
        if (Math.Abs(px.Y - r.Y) <= tol && px.X >= r.X - tol && px.X <= r.X + r.Width + tol) edges |= ResizeEdge.Top;
        if (Math.Abs(px.Y - (r.Y + r.Height)) <= tol && px.X >= r.X - tol && px.X <= r.X + r.Width + tol) edges |= ResizeEdge.Bottom;
        return edges;
    }

    private static bool RectContains(Rect r, Point p)
    {
        return p.X >= r.X && p.X <= r.X + r.Width && p.Y >= r.Y && p.Y <= r.Y + r.Height;
    }

    #endregion

    #region 工具栏按钮

    private void RotateLeft_Click(object sender, RoutedEventArgs e) => Rotate(-90);

    private void RotateRight_Click(object sender, RoutedEventArgs e) => Rotate(90);

    private void Rotate(int delta)
    {
        if (_originalImage is not { }) return;

        _rotation = ((_rotation + delta) % 360 + 360) % 360;
        if (_rotation == 0)
        {
            _editImage = _originalImage;
        }
        else
        {
            var tb = new TransformedBitmap(_originalImage, new RotateTransform(_rotation));
            tb.Freeze();
            _editImage = tb;
        }

        PreviewImage.Source = _editImage;
        _cropPx = Rect.Empty; // The meaning of the area changes after rotation, and reset cropping is more intuitive
        UpdateCropVisual();
        UpdateInfoText();
    }

    private void ResetCrop_Click(object sender, RoutedEventArgs e)
    {
        _cropPx = Rect.Empty;
        UpdateCropVisual();
        UpdateInfoText();
    }

    #endregion

    #region 底部操作按钮

    private void UseOriginalButton_Click(object sender, RoutedEventArgs e)
    {
        ResultImagePath = _sourcePath;
        DialogResult = true;
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        if (_originalImage is not { }) return;

        BitmapSource final;
        if (!_cropPx.IsEmpty && _cropPx.Width >= MinPx && _cropPx.Height >= MinPx)
        {
            var rc = new Int32Rect(
                (int)Math.Floor(_cropPx.X),
                (int)Math.Floor(_cropPx.Y),
                (int)Math.Ceiling(_cropPx.Width),
                (int)Math.Ceiling(_cropPx.Height));
            // cross-border protection
            rc = new Int32Rect(
                Math.Clamp(rc.X, 0, _editImage.PixelWidth - 1),
                Math.Clamp(rc.Y, 0, _editImage.PixelHeight - 1),
                Math.Min(rc.Width, _editImage.PixelWidth - rc.X),
                Math.Min(rc.Height, _editImage.PixelHeight - rc.Y));
            var cb = new CroppedBitmap(_editImage, rc);
            cb.Freeze();
            final = cb;
        }
        else
        {
            final = _editImage;
        }

        var saved = TrySave(final);
        if (saved == null)
        {
            ThemedMessageBox.Show("Failed to save the editing results. Please check the disk permissions or try again with a different picture.", "mistake", MessageBoxButton.OK, ThemedMessageBox.MessageBoxIcon.Error);
            return;
        }

        ResultImagePath = saved;
        DialogResult = true;
    }

    /// <summary>
    /// Saving strategy: Prioritize saving to the same directory as the source file (visible to users and easy to manage);
    /// When the directory is unwritable, it will be demoted to the program User\Background directory (persistent and will not be deleted by the system for temporary cleanup).
    /// The file name has a timestamp: when the same picture is edited repeatedly, the output path will inevitably change.
    /// This ensures that the configuration PropertyChanged event is triggered and the main window is reloaded with new results.
    /// Always save a copy and never overwrite the user's original image.
    /// </summary>
    private string? TrySave(BitmapSource image)
    {
        var dir = Path.GetDirectoryName(_sourcePath);
        var baseName = Path.GetFileNameWithoutExtension(_sourcePath);
        var fileName = $"{baseName}_bg_{DateTime.Now:yyyyMMddHHmmssfff}.png";

        if (!string.IsNullOrEmpty(dir))
        {
            try
            {
                var path = Path.Combine(dir, fileName);
                Encode(image, path);
                return path;
            }
            catch
            {
                // The source directory is not writable, so take the downgrade path.
            }
        }

        try
        {
            var fallbackDir = Global.Absolute("User\\Background");
            Directory.CreateDirectory(fallbackDir);
            var fallback = Path.Combine(fallbackDir, fileName);
            Encode(image, fallback);
            return fallback;
        }
        catch
        {
            return null;
        }
    }

    private static void Encode(BitmapSource image, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
        encoder.Save(fs);
    }

    #endregion
}
