using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Helpers.DpiAwareness;
using BetterGenshinImpact.ViewModel.Windows;
using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Vanara.PInvoke;

namespace BetterGenshinImpact.View.Windows;

public partial class AutoComboTreeWindow : Window
{
    /// <summary>The padding between the left border of the floating window and the left edge of the game screen (1080p baseline DIP, scaled according to the resolution) </summary>
    private const double LeftMarginSize = 20;

    /// <summary>The padding of the top edge of the floating window from the top edge of the game screen (1080p benchmark DIP, scaled according to the resolution); the default position is approximately above the log mask </summary>
    private const double TopMarginSize = 240;

    public AutoComboTreeWindow()
    {
        InitializeComponent();
        DataContext = AutoComboTreeViewModel.Instance;
        this.InitializeDpiAwareness();
        ShowActivated = false;
        Opacity = 0;
        IsVisibleChanged += OnIsVisibleChanged;
    }

    /// <summary>
    /// Reposition according to the current position of the game window each time Show is performed (the position of the game window may change during windowed running)
    /// Verify that the screenshot capturer has been initialized before positioning, otherwise SystemInfo/CaptureAreaRect is null;
    /// And it needs to be delayed until the Dispatcher loading priority execution - when IsVisibleChanged is triggered, the WPF initial positioning process has not been completed, and the direct assignment of Left/Top will be overwritten.
    /// </summary>
    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is not true)
        {
            return;
        }

        // Reposition each time Show is executed; the screenshotter should be initialized at this time (the task is executed after TaskRunner.Init verification)
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, PositionToLogBox);
    }

    private void PositionToLogBox()
    {
        // This window is directly new by AutoComboTreeWindowService without going through DI, so the process-level GameRuntimeService is fetched from the container; it is read every time and is not cached.
        if (App.GetService<GameRuntimeService>()?.Current is not { } runtime)
        {
            return;
        }

        PositionNearGame(runtime.SystemInfo.CaptureAreaRect, runtime.Window.Handle);
        // After successful positioning, the display will fade in to ensure that the window is in the correct position from the moment it is visible.
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120)));
    }

    /// <summary>
    /// Absolute positioning (Left + Top system, consistent with PictureInPictureWindow.PositionNearGame):
    /// The capture rectangle (physical pixels) is scaled to WPF DIP according to the DPI of the monitor where the game is located, plus the left and top padding (scaled equally according to the 1080p benchmark);
    /// At the same time, apply LayoutTransform to the root container, so that the window content scales proportionally with the game resolution according to the 1080p benchmark (the relative game size of the floating window remains unchanged under 2K/4K)
    /// </summary>
    /// <param name="captureRect">Game screen area (physical pixels)</param>
    /// <param name="gameHandle">Game window handle, used to get the DPI of the monitor</param>
    private void PositionNearGame(RECT captureRect, nint gameHandle)
    {
        var dpi = DpiHelper.GetScaleY(gameHandle);
        // Scaling factor based on 1080p: the wider the game window, the larger the overall floating window
        var scale = captureRect.Width / dpi / 1920.0;

        if (RootBorder.LayoutTransform is ScaleTransform st)
        {
            st.ScaleX = scale;
            st.ScaleY = scale;
        }
        else
        {
            RootBorder.LayoutTransform = new ScaleTransform(scale, scale);
        }

        // The Width/Height of the Window needs to be enlarged simultaneously (LayoutTransform only acts on the Border content and does not affect the size of the window itself)
        Width = 465 * scale;
        Height = 550 * scale;

        Left = captureRect.Left / dpi + LeftMarginSize * scale;
        Top = captureRect.Top / dpi + TopMarginSize * scale;
    }

    private void OnCloseButtonClick(object sender, RoutedEventArgs e)
    {
        Close();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        var exStyle = User32.GetWindowLong(hwnd, User32.WindowLongFlags.GWL_EXSTYLE);
        _ = User32.SetWindowLong(hwnd, User32.WindowLongFlags.GWL_EXSTYLE, exStyle | (int)User32.WindowStylesEx.WS_EX_TOOLWINDOW);

        // The handle has been created but not yet displayed: assigning Left/Top at this time will take effect with CreateWindow, which is the standard time for Manual positioning.
        PositionToLogBox();
    }

    protected override void OnClosed(EventArgs e)
    {
        IsVisibleChanged -= OnIsVisibleChanged;
        base.OnClosed(e);
    }
}
