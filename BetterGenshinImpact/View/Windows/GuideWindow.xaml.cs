using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using BetterGenshinImpact.Infrastructure.WebView;
using BetterGenshinImpact.Service.Guide;
using BetterGenshinImpact.View.Controls.Guide;
using BetterGenshinImpact.ViewModel.Windows;
using Microsoft.Extensions.Logging;
using Vanara.PInvoke;

namespace BetterGenshinImpact.View.Windows;

/// <summary>
/// Floating window: A web window that is transparent and does not receive focus by default (see Section 6 of Docs/design/guide-window.md).
/// Display, penetration, focus and other states are determined by <see cref="IGuideWindowService"/>, which is only responsible for window interaction: dragging, scaling, rounded corner cropping and Win32 positioning
/// </summary>
public partial class GuideWindow : Window, IGuideWindowView
{
    /// <summary>Corner radius (DIP) </summary>
    private const double CornerRadius = 8;

    /// <summary>
    /// Top-level HWND_TOPMOST
    /// </summary>
    private static readonly HWND HwndTopmost = new(-1);

    /// <summary>
    /// Web playback bridge
    /// </summary>
    private readonly GuidePlayerBridge _bridge;

    /// <summary>
    /// Allow shutdown when shutdown by service, other shutdown requests (e.g. Alt+F4 in interactive mode) are instead hidden
    /// </summary>
    private bool _allowClose;

    /// <summary>
    /// Window rectangle (physical pixels) when scaling starts
    /// </summary>
    private RECT _resizeStartBounds;

    /// <summary>
    /// Cursor position (physical pixels) when scaling starts
    /// </summary>
    private POINT _resizeStartCursor;

    /// <summary>
    /// Currently zoomed side or corner: L, R, T, B, TL, TR, BL, BR
    /// </summary>
    private string _resizeEdge = string.Empty;

    /// <param name="viewModel">Small window ViewModel</param>
    /// <param name="environmentProvider">WebView2 environment entrance, used when initializing the web page </param>
    /// <param name="bridgeLogger">Play Bridge Log</param>
    public GuideWindow(GuideWindowViewModel viewModel, IWebViewEnvironmentProvider environmentProvider,
        ILogger<GuidePlayerBridge> bridgeLogger)
    {
        DataContext = ViewModel = viewModel;
        InitializeComponent();
        _bridge = new GuidePlayerBridge(WebView, environmentProvider, bridgeLogger);
        Loaded += (_, _) => _ = _bridge.EnsureInitializedAsync();
        SizeChanged += OnSizeChanged;
        Activated += (_, _) => ViewModel.OnWindowActivated();
        Deactivated += (_, _) => ViewModel.OnWindowDeactivated();
    }

    /// <summary>
    /// Small window ViewModel
    /// </summary>
    public GuideWindowViewModel ViewModel { get; }

    #region IGuideWindowView

    /// <inheritdoc />
    public IGuidePlayer Player => _bridge;

    /// <inheritdoc />
    public nint Handle => new WindowInteropHelper(this).EnsureHandle();

    /// <inheritdoc />
    public bool IsShown => IsVisible;

    /// <inheritdoc />
    public void ShowWithoutActivation()
    {
        if (!IsVisible)
        {
            // ShowActivated is false: displayed in SW_SHOWNA, not grabbing game focus
            Show();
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
    public void SetBounds(RECT bounds)
    {
        _ = User32.SetWindowPos(Handle, HWND.NULL, bounds.Left, bounds.Top, bounds.Width, bounds.Height,
            User32.SetWindowPosFlags.SWP_NOZORDER | User32.SetWindowPosFlags.SWP_NOACTIVATE
                                                   | User32.SetWindowPosFlags.SWP_NOOWNERZORDER);
    }

    /// <inheritdoc />
    public bool TryGetBounds(out RECT bounds)
    {
        bounds = default;
        var handle = new WindowInteropHelper(this).Handle;
        return handle != IntPtr.Zero && User32.GetWindowRect(handle, out bounds) && bounds.Width > 0;
    }

    /// <inheritdoc />
    public void BringToTopmost()
    {
        if (!Topmost)
        {
            return;
        }

        _ = User32.SetWindowPos(Handle, HwndTopmost, 0, 0, 0, 0,
            User32.SetWindowPosFlags.SWP_NOMOVE | User32.SetWindowPosFlags.SWP_NOSIZE
                                                | User32.SetWindowPosFlags.SWP_NOACTIVATE);
    }

    /// <inheritdoc />
    public void ActivateForInput()
    {
        // WS_EX_NOACTIVATE has been removed from the extended style in interactive mode; shortcut keys or mouse clicks give this process the permission to set the foreground.
        Activate();
        _ = User32.SetForegroundWindow(Handle);
        if (!ViewModel.IsEditingAddress)
        {
            WebView.Focus();
        }
    }

    #endregion

    #region 拖动、地址框

    /// <summary>
    /// Drag the handle: move the small window
    /// </summary>
    private void OnDragHandleMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        DragAndCommit();
    }

    /// <summary>
    /// Window bar blank space: move small window
    /// </summary>
    private void OnBarMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.Handled)
        {
            return;
        }

        e.Handled = true;
        DragAndCommit();
    }

    /// <summary>
    /// Title: Press and hold to move the small window; when there is no movement, it is regarded as a click and the address starts to be edited.
    /// </summary>
    private void OnTitleMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (!DragAndCommit() && e.ClickCount == 1)
        {
            ViewModel.BeginEditAddressCommand.Execute(null);
        }
    }

    /// <summary>
    /// Use system drag to move the window; save when moved
    /// </summary>
    /// <returns> Whether the position has changed </returns>
    private bool DragAndCommit()
    {
        TryGetBounds(out var before);
        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // DragMove throws exception when mouse is released
            return false;
        }

        if (!TryGetBounds(out var after) || after.Left == before.Left && after.Top == before.Top)
        {
            return false;
        }

        ViewModel.CommitBounds();
        return true;
    }

    /// <summary>
    /// Get focus and select all when the address box is displayed
    /// </summary>
    private void OnAddressBoxIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                AddressBox.Focus();
                Keyboard.Focus(AddressBox);
                AddressBox.SelectAll();
            }));
        }
    }

    /// <summary>
    /// Address box lost focus: Cancel editing
    /// </summary>
    private void OnAddressBoxLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (ViewModel.IsEditingAddress)
        {
            ViewModel.CancelEditAddressCommand.Execute(null);
        }
    }

    #endregion

    #region 滚轮

    /// <summary>
    /// Scroll wheel in the blank space of the window bar: adjust opacity
    /// </summary>
    private void OnBarMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled)
        {
            return;
        }

        e.Handled = true;
        ViewModel.OnBarWheel(e.Delta);
    }

    /// <summary>
    /// Double speed button wheel: adjust the double speed
    /// </summary>
    private void OnRateMouseWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        ViewModel.OnRateWheel(e.Delta);
    }

    /// <summary>
    /// Volume button wheel: adjust the volume
    /// </summary>
    private void OnVolumeMouseWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        ViewModel.OnVolumeWheel(e.Delta);
    }

    #endregion

    #region 缩放

    /// <summary>
    /// Start scaling: record window rectangle and cursor position (physical pixels)
    /// </summary>
    private void OnResizeStarted(object sender, DragStartedEventArgs e)
    {
        _resizeEdge = (sender as FrameworkElement)?.Tag as string ?? string.Empty;
        TryGetBounds(out _resizeStartBounds);
        User32.GetCursorPos(out _resizeStartCursor);
    }

    /// <summary>
    /// Zooming: Calculate a new rectangle based on cursor displacement and limit the minimum size; maintain video proportions in immersive mode
    /// </summary>
    private void OnResizeDelta(object sender, DragDeltaEventArgs e)
    {
        if (_resizeEdge.Length == 0 || _resizeStartBounds.Width <= 0)
        {
            return;
        }

        User32.GetCursorPos(out var cursor);
        var dx = cursor.X - _resizeStartCursor.X;
        var dy = cursor.Y - _resizeStartCursor.Y;
        var start = _resizeStartBounds;
        int left = start.Left, top = start.Top, right = start.Right, bottom = start.Bottom;
        if (_resizeEdge.Contains('L')) left += dx;
        if (_resizeEdge.Contains('R')) right += dx;
        if (_resizeEdge.Contains('T')) top += dy;
        if (_resizeEdge.Contains('B')) bottom += dy;

        var scale = PixelsPerUnit();
        var minWidth = (int)Math.Round(GuideWindowService.MinWidthDip * scale);
        var minHeight = (int)Math.Round(GuideWindowService.MinHeightDip * scale);
        if (right - left < minWidth)
        {
            if (_resizeEdge.Contains('L')) left = right - minWidth; else right = left + minWidth;
        }

        if (bottom - top < minHeight)
        {
            if (_resizeEdge.Contains('T')) top = bottom - minHeight; else bottom = top + minHeight;
        }

        // Immersive mode scales according to the video aspect ratio to avoid black borders; when only dragging the upper and lower edges, the width is determined by the height
        if (ViewModel.State.IsImmersive && ViewModel.Config.LockAspectInImmersive && ViewModel.State.AspectRatio > 0)
        {
            var ratio = ViewModel.State.AspectRatio;
            if (_resizeEdge is "T" or "B")
            {
                var width = (int)Math.Round((bottom - top) * ratio);
                right = left + Math.Max(width, minWidth);
            }
            else
            {
                var height = (int)Math.Round((right - left) / ratio);
                height = Math.Max(height, minHeight);
                if (_resizeEdge.Contains('T')) top = bottom - height; else bottom = top + height;
            }
        }

        SetBounds(new RECT(left, top, right, bottom));
    }

    /// <summary>
    /// Zoom end: save position and size
    /// </summary>
    private void OnResizeCompleted(object sender, DragCompletedEventArgs e)
    {
        _resizeEdge = string.Empty;
        ViewModel.CommitBounds();
    }

    /// <summary>
    /// Conversion ratio between interface units and physical pixels
    /// </summary>
    private double PixelsPerUnit()
    {
        var source = PresentationSource.FromVisual(this);
        var scale = source?.CompositionTarget?.TransformToDevice.M11 ?? 1;
        return scale > 0 ? scale : 1;
    }

    #endregion

    /// <summary>
    /// Size changes: Updated corner cropping and window bar layout
    /// </summary>
    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        RootGrid.Clip = new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight), CornerRadius, CornerRadius);
        ViewModel.UpdateBarLayout(ActualWidth);
    }

    /// <summary>
    /// Only services can close small windows; in interactive mode, press Alt+F4 and other closing requests to hide them. WPF ignores cancellation when program exits
    /// </summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            ViewModel.OnCloseRequested();
        }

        base.OnClosing(e);
    }

    /// <summary>
    /// Release the web page after closing, stop playing and end the web page process
    /// </summary>
    protected override void OnClosed(EventArgs e)
    {
        ViewModel.Detach();
        _bridge.Dispose();
        base.OnClosed(e);
    }
}
