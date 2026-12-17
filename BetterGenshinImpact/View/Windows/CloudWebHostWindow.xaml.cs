using BetterGenshinImpact.Core.Input.Backends.WebSdk;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Helpers.DpiAwareness;
using BetterGenshinImpact.Infrastructure.WebView;
using BetterGenshinImpact.Service.Instance;
using BetterGenshinImpact.Service.Interface;
using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.Core;
using System;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Vanara.PInvoke;

namespace BetterGenshinImpact.View.Windows;

/// <summary>
/// Yuanyuanshen web version rendering host: hosts the page, injects the input SDK, and polls the SDK status to determine whether the game is ready.
/// <para>
/// The web version instance also has the BetterGI main interface; this window is placed outside the virtual screen by default, and is moved to the screen after the user clicks from the home page Banner.
/// Created and held by WebPageRuntimeProvider, closing will still exit the current instance.
/// </para>
/// <para>
/// The client area is fixed at 1920x1080 physical pixels (does not scale with DPI), and screenshots and image recognition work directly at 1080P.
/// The page is also fixedly rendered at 100% and does not follow the system scaling (see <see cref="ConfigureController"/>).
/// WPF's WebView2 control does not expose CoreWebView2Controller and cannot turn off system scaling, so the Controller is hosted directly on the window handle.
/// </para>
/// <para>
/// Note: After the RTC is disconnected (disconnected from the network, kicked offline, etc.), it will only change <see cref="IsGameReady"/> to false, and the screenshot maker will stop;
/// The page will not be automatically refreshed here, nor will it be automatically rebinded; users can restart the startup process from the BetterGI main interface.
/// Or close this window and restart the entire Yuanshin instance from the main instance.
/// </para>
/// </summary>
public partial class CloudWebHostWindow : Window
{
    /// <summary>
    /// Client area size (physical pixels), locked to 1080P
    /// </summary>
    private const int ClientWidth = 1920;
    private const int ClientHeight = 1080;

    /// <summary>
    /// After it is ready, how many consecutive queries are not ready before it is judged as disconnected, to avoid stopping the task after a single query failure.
    /// </summary>
    private const int DisconnectThreshold = 3;

    /// <summary>
    /// Yunyuanshen web version address. autobegin=1 allows the game to start automatically after the page is loaded (enter the queue), without the need to manually click "Start Game"
    /// </summary>
    private const string CloudGameUrl = "https://ys.mihoyo.com/cloud/?autobegin=1";

    private readonly string _instanceName;
    private readonly ILogger<CloudWebHostWindow> _logger;

    /// <summary>
    /// WebView2 environment portal; Yuanyuanshen's browser parameters (disable occlusion detection and background frequency reduction) are defined in the environment portal
    /// </summary>
    private readonly IWebViewEnvironmentProvider _environmentProvider;

    /// <summary>
    /// Whether the web page process is being prompted to exit abnormally to avoid multiple dialog boxes popping up when crashing continuously.
    /// </summary>
    private bool _processFailedPromptShown;
    private readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    /// <summary>
    /// WebView2, which is directly hosted on the handle of this window, is available after the page initialization is completed and is released when the window is closed. Accessed only on UI thread
    /// </summary>
    private CoreWebView2Controller? _controller;

    private volatile bool _isGameReady;
    private volatile bool _isClosed;
    private bool _stoppingCaptureForClose;
    private bool _captureStoppedForClose;
    private bool _polling;
    private bool _showAsBackgroundHost;
    private int _notReadyCount;
    private string? _lastNotReadyReason;

    public CloudWebHostWindow(InstanceBootstrap bootstrap, IWebViewEnvironmentProvider environmentProvider,
        ILogger<CloudWebHostWindow> logger)
    {
        _instanceName = bootstrap.Context.InstanceName
                        ?? throw new InvalidOperationException("Only the web version instance can open the Yunyuanshen host window");
        _environmentProvider = environmentProvider;
        _logger = logger;

        InitializeComponent();
        // The host window still actively enables Per-Monitor DPI awareness to prevent it from being blocked by Windows after the main window initialization timing changes.
        // Virtualize client area dimensions and coordinates to ensure 1920x1080 does not change with system scaling.
        this.InitializeDpiAwareness();
        Title = $"Yunyuan Shen · {_instanceName}";

        _statusTimer.Tick += OnStatusTimerTick;
        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        SizeChanged += (_, _) => UpdateControllerBounds();
        // Drop-down boxes, input method candidate boxes, etc. on the page need to know that the window has moved.
        LocationChanged += (_, _) => _controller?.NotifyParentWindowPositionChanged();
        // When the window is activated, give the keyboard focus to the page, otherwise the user will not be able to input when logging in.
        Activated += (_, _) => _controller?.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
        Closing += OnClosing;
        Closed += OnClosed;
    }

    /// <summary>
    /// Window handle, available after SourceInitialized
    /// </summary>
    public nint Handle { get; private set; }

    /// <summary>
    /// Enter the SDK call bridge, which will be available after the page initialization is completed. Released when window closes
    /// </summary>
    public WebView2InputBridge? Bridge { get; private set; }

    /// <summary>
    /// Stop WGC and screenshot scheduling before closing the window, provided by the runtime environment.
    /// </summary>
    public Func<Task>? StopCaptureBeforeCloseAsync { get; set; }

    /// <summary>
    /// The RTC data channel is open and game data has started. Readable by any thread.
    /// Binding will not be automatically restored after disconnection, see class comments
    /// </summary>
    public bool IsGameReady => _isGameReady && !_isClosed;

    public bool IsClosed => _isClosed;

    /// <summary>
    /// Display the window as a background rendering host: retain the captureable top-level window and the full 1080P client area, but do not occupy the visible desktop.
    /// </summary>
    public void ShowAsBackgroundHost()
    {
        _showAsBackgroundHost = true;
        Show();
    }

    /// <summary>
    /// Move the original 1080P web page host to the screen where the BetterGI main window is located, allowing users to complete login or direct operations.
    /// </summary>
    public void ShowForInteraction()
    {
        if (_isClosed)
        {
            return;
        }

        _showAsBackgroundHost = false;
        ShowInTaskbar = true;
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        ApplyClientSize(center: true);
        Activate();
        Focus();
        _controller?.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
    }

    /// <summary>
    /// Wait for the game to be ready (it may take a few minutes to log in and queue, there is no timeout).
    /// Returns true when ready; returns false when the window is closed; throws <see cref="OperationCanceledException"/> when cancelled.
    /// </summary>
    public async Task<bool> WaitGameReadyAsync(CancellationToken ct)
    {
        while (!_isClosed)
        {
            if (IsGameReady)
            {
                return true;
            }

            await Task.Delay(500, ct);
        }

        return false;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        Handle = new WindowInteropHelper(this).Handle;
        ApplyClientSize(center: !_showAsBackgroundHost);
        if (_showAsBackgroundHost)
        {
            MoveOutsideVirtualScreen();
        }
    }

    /// <summary>
    /// Place the background host on the left side of the entire virtual desktop. The window remains displayed, so WebView2 and WGC continue to have a stable rendering surface.
    /// </summary>
    private void MoveOutsideVirtualScreen()
    {
        if (Handle == 0 || !User32.GetWindowRect(Handle, out var windowRect))
        {
            return;
        }

        var virtualScreen = System.Windows.Forms.SystemInformation.VirtualScreen;
        var x = virtualScreen.Left - windowRect.Width - 32;
        var y = virtualScreen.Top;
        _ = User32.SetWindowPos(
            Handle,
            HWND.NULL,
            x,
            y,
            windowRect.Width,
            windowRect.Height,
            User32.SetWindowPosFlags.SWP_NOZORDER | User32.SetWindowPosFlags.SWP_NOACTIVATE);
    }

    /// <summary>
    /// When switching to a monitor with a different DPI, WPF will scale the window according to DIP. Here, the client area is re-locked according to physical pixels.
    /// </summary>
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => ApplyClientSize(center: false));
    }

    /// <summary>
    /// Set the client area to 1920x1080 according to physical pixels: outer frame size = current border + target client area, set directly with SetWindowPos to avoid rounding errors in DIP conversion
    /// </summary>
    private void ApplyClientSize(bool center)
    {
        if (Handle == 0 || WindowState != WindowState.Normal
                        || !User32.GetWindowRect(Handle, out var windowRect)
                        || !User32.GetClientRect(Handle, out var clientRect))
        {
            return;
        }

        var width = windowRect.Width - clientRect.Width + ClientWidth;
        var height = windowRect.Height - clientRect.Height + ClientHeight;
        var flags = User32.SetWindowPosFlags.SWP_NOZORDER | User32.SetWindowPosFlags.SWP_NOACTIVATE;
        int x = 0, y = 0;
        if (center)
        {
            // Process is Per-Monitor DPI aware, WinForms Screen returns physical pixels
            var mainWindow = Application.Current?.MainWindow;
            var anchorHandle = mainWindow != null && !ReferenceEquals(mainWindow, this)
                ? new WindowInteropHelper(mainWindow).Handle
                : Handle;
            var workArea = System.Windows.Forms.Screen.FromHandle(anchorHandle).WorkingArea;
            if (width > workArea.Width || height > workArea.Height)
            {
                _logger.LogWarning("The current monitor work area {W}x{H} is smaller than the Yuanyuanshen window {WW}x{WH}, and the window will exceed the screen", workArea.Width,
                    workArea.Height, width, height);
            }

            x = workArea.Left + Math.Max(0, (workArea.Width - width) / 2);
            y = workArea.Top + Math.Max(0, (workArea.Height - height) / 2);
        }
        else
        {
            if (clientRect.Width == ClientWidth && clientRect.Height == ClientHeight)
            {
                return;
            }

            flags |= User32.SetWindowPosFlags.SWP_NOMOVE;
        }

        _ = User32.SetWindowPos(Handle, HWND.NULL, x, y, width, height, flags);
    }

    /// <summary>
    /// WebView fills the client area (physical pixels). When minimized, the client area is empty and retains its original size.
    /// </summary>
    private void UpdateControllerBounds()
    {
        if (_controller == null || !User32.GetClientRect(Handle, out var clientRect)
                                || clientRect.Width <= 0 || clientRect.Height <= 0)
        {
            return;
        }

        _controller.Bounds = new System.Drawing.Rectangle(0, 0, clientRect.Width, clientRect.Height);
    }

    /// <summary>
    /// The page must fill the 1920x1080 client area at a 1:1 ratio and have a consistent layout regardless of system scaling:
    /// <list type="bullet">
    /// <item>Does not follow the system scaling: WebView2 sets the RasterizationScale according to the monitor DPI by default (at 150%, the page viewport is only 1280x720 CSS pixels,
    /// The page's own floating menu, login box, etc. will also be enlarged). Here, detection is turned off and fixed to 1. The page viewport is always 1920x1080 CSS pixels and devicePixelRatio is 1; </item>
    /// <item>Bounds are given in physical pixels, consistent with the client area; </item>
    /// <item>Disable Ctrl + Scroll Wheel / Ctrl + +/- zoom and fix it to 100%, close the link status bar in the lower left corner (will be cut into the screen); </item>
    /// <item>Developer tools are only available under Debug; the input bridge relies on WebMessage and is explicitly enabled. </item>
    /// </list>
    /// </summary>
    private void ConfigureController(CoreWebView2Controller controller)
    {
        controller.ShouldDetectMonitorScaleChanges = false;
        controller.RasterizationScale = 1d;
        controller.BoundsMode = CoreWebView2BoundsMode.UseRawPixels;
        controller.DefaultBackgroundColor = System.Drawing.Color.Black;
        controller.ZoomFactor = 1d;
        controller.IsVisible = true;

        var settings = controller.CoreWebView2.Settings;
        settings.AreDevToolsEnabled = RuntimeHelper.IsDebug;
        settings.IsWebMessageEnabled = true;
        settings.IsStatusBarEnabled = false;
        settings.IsZoomControlEnabled = false;

        _controller = controller;
        UpdateControllerBounds();
        if (IsActive)
        {
            controller.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
        }
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var environment = await _environmentProvider.CreateCloudGameAsync(_instanceName);
            if (_isClosed) return;

            var controller = await environment.CreateCoreWebView2ControllerAsync(Handle);
            if (_isClosed)
            {
                controller.Close();
                return;
            }

            ConfigureController(controller);
            controller.CoreWebView2.ProcessFailed += OnProcessFailed;

            Bridge = await WebView2InputBridge.InstallAsync(controller.CoreWebView2);
            if (_isClosed) return;

            controller.CoreWebView2.Navigate(CloudGameUrl);
            _statusTimer.Start();
            _logger.LogInformation("Yunyuanshen web version '{Name}' has been opened {Url}, please log in in the window and enter the game", _instanceName, CloudGameUrl);
        }
        catch (Exception ex) when (_isClosed)
        {
            // The window is closed during the initialization process, and WebView2 will end with E_ABORT
            _logger.LogDebug(ex, "The Yunyuanshen host window has been closed and the WebView2 initialization has been cancelled.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Yunyuanshen host window initialization failed");
            await ThemedMessageBox.ErrorAsync($"Yunyuanshen page initialization failed: {ex.Message}\n Please confirm that Microsoft Edge WebView2 Runtime is installed.");
            Close();
        }
    }

    /// <summary>
    /// The web page process exits abnormally: it is immediately marked as not ready (the screenshot maker stops accordingly), and is no longer discovered by readiness polling alone;
    /// When the rendering process exits, it asks whether to reload. After the browser process exits, you can only close the instance and reopen it.
    /// </summary>
    private async void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        _environmentProvider.ReportProcessFailed($"Yunyuan Shen · {_instanceName}", e);
        if (e.ProcessFailedKind is not (CoreWebView2ProcessFailedKind.RenderProcessExited
            or CoreWebView2ProcessFailedKind.BrowserProcessExited))
        {
            return;
        }

        _isGameReady = false;
        if (_isClosed || _processFailedPromptShown)
        {
            return;
        }

        _processFailedPromptShown = true;
        try
        {
            if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
            {
                await ThemedMessageBox.ErrorAsync($"The web page process of Yunyuanshen '{_instanceName}' has exited. Please close the instance and reopen it.");
                return;
            }

            var result = await ThemedMessageBox.QuestionAsync(
                $"The page process of Yun Yuanshen '{_instanceName}' exited abnormally and screenshots have been stopped. \nReload the page? Login status will be retained.",
                "Yunyuanshen page is abnormal", MessageBoxButton.OKCancel, MessageBoxResult.OK);
            if (result == MessageBoxResult.OK && !_isClosed)
            {
                _controller?.CoreWebView2.Navigate(CloudGameUrl);
            }
        }
        finally
        {
            _processFailedPromptShown = false;
        }
    }

    private async void OnStatusTimerTick(object? sender, EventArgs e)
    {
        if (_polling || Bridge == null || _isClosed)
        {
            return;
        }

        _polling = true;
        try
        {
            var status = await Bridge.GetStatusAsync();
            UpdateReadyState(status);
        }
        finally
        {
            _polling = false;
        }
    }

    private void UpdateReadyState(WebSdkStatus status)
    {
        if (status.IsReady)
        {
            _notReadyCount = 0;
            _lastNotReadyReason = null;
            if (!_isGameReady)
            {
                _isGameReady = true;
                _logger.LogInformation("Yunyuanshen web version '{Name}' has entered the game", _instanceName);
            }

            return;
        }

        if (_isGameReady)
        {
            if (++_notReadyCount < DisconnectThreshold)
            {
                return;
            }

            // Only marks disconnection, does not automatically refresh the page or automatically rebind (see class comments)
            _isGameReady = false;
            _logger.LogWarning("The connection to Yunyuanshen web version '{Name}' has been disconnected (RTC: {State}), and the screenshot maker will stop",
                _instanceName, status.RtcDataChannelState ?? status.Error ?? "unknown");
        }

        // The reason for not being ready is only recorded when it changes to avoid flushing the log every second (for example, page update causes the ClientCore module to not be found)
        var reason = status.Error ?? $"rtc={status.RtcDataChannelState ?? "null"}, gameDataStarted={status.GameDataStarted?.ToString() ?? "null"}";
        if (reason != _lastNotReadyReason)
        {
            _lastNotReadyReason = reason;
            _logger.LogDebug("The web version of Yunyuanshen is not ready yet: {Reason}", reason);
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!_captureStoppedForClose && StopCaptureBeforeCloseAsync is { } stopCapture)
        {
            e.Cancel = true;
            if (_stoppingCaptureForClose)
            {
                return;
            }

            _stoppingCaptureForClose = true;
            _isClosed = true; // Let the startup process waiting for the game to be ready exit so that StopAsync can obtain the startup lock.
            _statusTimer.Stop();
            _isGameReady = false;
            _ = StopCaptureAndCloseAsync(stopCapture);
            return;
        }

        _statusTimer.Stop();
        _isGameReady = false;
    }

    private async Task StopCaptureAndCloseAsync(Func<Task> stopCapture)
    {
        try
        {
            await stopCapture();
            _captureStoppedForClose = true;
            // Avoid StopAsync reentranting Close inside the Closing event when synchronization is complete.
            Dispatcher.BeginInvoke(new Action(Close));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to stop the screenshot maker before closing the Yuanyuanshen window");
            _captureStoppedForClose = false;
            _stoppingCaptureForClose = false;
            _isClosed = false;
            _statusTimer.Start();
            await ThemedMessageBox.ErrorAsync($"Failed to stop screenshotter: {ex.Message}");
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _isClosed = true;
        _statusTimer.Tick -= OnStatusTimerTick;
        Bridge?.Dispose();
        _controller?.Close();
        _controller = null;
    }
}
