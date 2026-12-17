using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Service.Guide;
using BetterGenshinImpact.ViewModel.Windows;
using Vanara.PInvoke;

namespace BetterGenshinImpact.View.Windows;

/// <summary>
/// Subtitle floating window: transparent on top, mouse penetration, placed in the game screen according to the proportion in the configuration (see Section 11 of Docs/design/guide-window.md).
/// In adjustment mode, you can drag the position, adjust the width and font size, and at the end convert the position into a ratio and write it into the configuration.
/// </summary>
public partial class GuideSubtitleWindow : Window, IGuideSubtitleView
{
    /// <summary>
    /// Top-level HWND_TOPMOST
    /// </summary>
    private static readonly HWND HwndTopmost = new(-1);

    /// <summary>
    /// Positioning reference area (physical pixels)
    /// </summary>
    private RECT _anchor;

    /// <summary>
    /// Allow shutdown when shutdown by service
    /// </summary>
    private bool _allowClose;

    /// <param name="viewModel">Subtitle floating window ViewModel</param>
    public GuideSubtitleWindow(GuideSubtitleWindowViewModel viewModel)
    {
        DataContext = ViewModel = viewModel;
        InitializeComponent();
        SizeChanged += (_, _) => Reposition();
        viewModel.Config.PropertyChanged += OnConfigChanged;
    }

    /// <summary>
    /// Subtitle floating window ViewModel
    /// </summary>
    public GuideSubtitleWindowViewModel ViewModel { get; }

    /// <summary>
    /// Window handle, make sure it has been created when calling
    /// </summary>
    private nint Handle => new WindowInteropHelper(this).EnsureHandle();

    #region IGuideSubtitleView

    /// <inheritdoc />
    public bool IsShown => IsVisible;

    /// <inheritdoc />
    public void ShowWithoutActivation()
    {
        if (!IsVisible)
        {
            Show();
            Reposition();
        }
    }

    /// <inheritdoc />
    public void HideWindow()
    {
        if (IsVisible)
        {
            Hide();
        }
    }

    /// <inheritdoc />
    public void CloseWindow()
    {
        _allowClose = true;
        Close();
    }

    /// <inheritdoc />
    public void UpdateAnchor(RECT anchor)
    {
        if (anchor.Width <= 0 || anchor.Height <= 0)
        {
            return;
        }

        _anchor = anchor;
        var maxWidthPx = anchor.Width * Math.Clamp(ViewModel.Config.SubtitleWidthRatio, 0.2, 1);
        ViewModel.MaxTextWidth = Math.Max(200, maxWidthPx / PixelsPerUnit());
        Reposition();
    }

    /// <inheritdoc />
    public void BringToTopmost()
    {
        _ = User32.SetWindowPos(Handle, HwndTopmost, 0, 0, 0, 0,
            User32.SetWindowPosFlags.SWP_NOMOVE | User32.SetWindowPosFlags.SWP_NOSIZE | User32.SetWindowPosFlags.SWP_NOACTIVATE);
    }

    #endregion

    /// <summary>
    /// Placed proportionally in the configuration: the horizontal center is at the specified proportion of the reference area width, and the bottom margin is at the specified proportion of the reference area bottom
    /// </summary>
    private void Reposition()
    {
        if (_anchor.Width <= 0 || !User32.GetWindowRect(Handle, out var rect) || rect.Width <= 0)
        {
            return;
        }

        var config = ViewModel.Config;
        var centerX = _anchor.Left + _anchor.Width * Math.Clamp(config.SubtitleCenterXRatio, 0, 1);
        var bottom = _anchor.Bottom - _anchor.Height * Math.Clamp(config.SubtitleBottomRatio, 0, 1);
        var left = (int)Math.Round(centerX - rect.Width / 2d);
        var top = (int)Math.Round(bottom - rect.Height);
        left = Math.Clamp(left, _anchor.Left, Math.Max(_anchor.Left, _anchor.Right - rect.Width));
        top = Math.Clamp(top, _anchor.Top, Math.Max(_anchor.Top, _anchor.Bottom - rect.Height));
        if (left == rect.Left && top == rect.Top)
        {
            return;
        }

        _ = User32.SetWindowPos(Handle, HWND.NULL, left, top, 0, 0,
            User32.SetWindowPosFlags.SWP_NOSIZE | User32.SetWindowPosFlags.SWP_NOZORDER | User32.SetWindowPosFlags.SWP_NOACTIVATE);
    }

    /// <summary>
    /// Re-typesetting when font size, width, and position configuration changes
    /// </summary>
    private void OnConfigChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(GuideWindowConfig.SubtitleWidthRatio))
        {
            UpdateAnchor(_anchor);
        }
        else if (e.PropertyName is nameof(GuideWindowConfig.SubtitleCenterXRatio)
                 or nameof(GuideWindowConfig.SubtitleBottomRatio))
        {
            Reposition();
        }
    }

    /// <summary>
    /// Adjustment mode: Press and hold the drag position, release it and save it as a ratio
    /// </summary>
    private void OnRootMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!ViewModel.IsAdjusting || e.Handled)
        {
            return;
        }

        e.Handled = true;
        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            return;
        }

        SavePosition();
    }

    /// <summary>
    /// Adjustment mode: Ctrl+Scroll wheel to adjust font size
    /// </summary>
    private void OnRootMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!ViewModel.IsAdjusting || (Keyboard.Modifiers & ModifierKeys.Control) == 0)
        {
            return;
        }

        e.Handled = true;
        var config = ViewModel.Config;
        config.SubtitleFontSize = Math.Clamp(config.SubtitleFontSize + Math.Sign(e.Delta) * 2, 12, 48);
    }

    /// <summary>
    /// Adjustment mode: Drag the right edge to adjust the maximum width
    /// </summary>
    private void OnWidthDragDelta(object sender, DragDeltaEventArgs e)
    {
        ViewModel.MaxTextWidth = Math.Max(200, Root.ActualWidth + e.HorizontalChange);
    }

    /// <summary>
    /// Width adjustment completed: saved as the ratio of the reference area width
    /// </summary>
    private void OnWidthDragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (_anchor.Width > 0)
        {
            ViewModel.Config.SubtitleWidthRatio = Math.Clamp(ViewModel.MaxTextWidth * PixelsPerUnit() / _anchor.Width, 0.2, 1);
        }

        SavePosition();
    }

    /// <summary>
    /// Convert the current position to the proportion within the reference area and write it into the configuration
    /// </summary>
    private void SavePosition()
    {
        if (_anchor.Width <= 0 || _anchor.Height <= 0 || !User32.GetWindowRect(Handle, out var rect))
        {
            return;
        }

        var config = ViewModel.Config;
        config.SubtitleCenterXRatio = Math.Clamp(((rect.Left + rect.Right) / 2d - _anchor.Left) / _anchor.Width, 0, 1);
        config.SubtitleBottomRatio = Math.Clamp((_anchor.Bottom - rect.Bottom) / (double)_anchor.Height, 0, 1);
    }

    /// <summary>
    /// Conversion ratio between interface units and physical pixels
    /// </summary>
    private double PixelsPerUnit()
    {
        var source = PresentationSource.FromVisual(this);
        var scale = source?.CompositionTarget?.TransformToDevice.M11 ?? DpiFallback();
        return scale > 0 ? scale : 1;
    }

    /// <summary>
    /// Converted by system DPI when window is not yet displayed
    /// </summary>
    private static double DpiFallback() => DpiHelper.GetScale().X;

    /// <summary>
    /// Only services can close the subtitle floating window
    /// </summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            HideWindow();
        }

        base.OnClosing(e);
    }

    /// <summary>
    /// Unsubscribe after closing
    /// </summary>
    protected override void OnClosed(EventArgs e)
    {
        ViewModel.Config.PropertyChanged -= OnConfigChanged;
        ViewModel.Detach();
        base.OnClosed(e);
    }
}
