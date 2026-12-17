using BetterGenshinImpact.Core.Input.Backends.WebSdk;
using BetterGenshinImpact.Core.Mask;
using BetterGenshinImpact.GameTask.Model;
using BetterGenshinImpact.Service.Interface;
using BetterGenshinImpact.View.Windows;
using Fischless.GameCapture;
using Fischless.GameCapture.Graphics;
using Microsoft.Extensions.Logging;
using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace BetterGenshinImpact.GameTask.Runtime.WebPage;

/// <summary>
/// The running environment of the Yuanyuanshen web version: open (or reuse) the host window, wait for the game to be entered, assemble the window, WGC screenshots and WebSdk input.
/// <para>
/// The host window is held by this class, and <see cref="GameRuntime.Dispose"/> will not close it (consistent with "stopping the screenshotter without closing the local game").
/// </para>
/// <para>
/// The web version instance displays the BetterGI main interface; the fixed 1080P host window is rendered in the background.
/// Closing the host window will still exit the current web version instance.
/// </para>
/// </summary>
public sealed class WebPageRuntimeProvider(
    Func<CloudWebHostWindow> hostFactory,
    IConfigService configService,
    IMaskWindowDrawingBoard maskWindowDrawingBoard,
    IMaskWindowMapState maskWindowMapState,
    ILogger<WebPageRuntimeProvider> logger) : IGameRuntimeProvider
{
    private CloudWebHostWindow? _host;

    public GameRuntimeKind Kind => GameRuntimeKind.WebPage;

    /// <summary>
    /// Stop the running environment before closing the host window, set by GameRuntimeService.
    /// </summary>
    public Func<Task>? StopCaptureBeforeCloseAsync { private get; set; }

    public async Task<GameRuntime?> AcquireAsync(CancellationToken ct)
    {
        var host = EnsureHost();
        if (!host.IsGameReady)
        {
            logger.LogInformation("Waiting for Yunyuanshen to be ready: Please complete the login, queue and enter the game in the Yunyuanshen window");
        }

        if (!await host.WaitGameReadyAsync(ct))
        {
            logger.LogInformation("The Yun Yuanshen window has been closed, cancel the startup of the screenshot");
            return null;
        }

        var window = new WebPageGameWindow(host);
        IGameCapture? capture = null;
        try
        {
            // When minimized, WGC cannot get the frame and the screen size is not compliant.
            window.Activate();

            // Build SystemInfo by screen area first: Fails before starting screenshotter when resolution is not compliant
            var systemInfo = new SystemInfo(window.Viewport, maskWindowDrawingBoard);

            // WGC (GraphicsCapture) is fixedly used and the screenshot mode configuration is not read: config.json is shared by all instances. Changes to the web version will affect the Primary.
            // Created on the UI thread like Win32 paths (frame pool uses Direct3D11CaptureFramePool.Create)
            capture = new GraphicsCapture();
            capture.Start(host.Handle, GameCaptureSettings.From(configService.Get()));

            // Entering coordinates and taking screenshots use the same screen area
            var input = new WebSdkInputBackend(host.Bridge!, () => window.Viewport.ScreenRect);
            return new GameRuntime(Kind, window, capture, input, systemInfo, maskWindowDrawingBoard, maskWindowMapState);
        }
        catch
        {
            capture?.Dispose();
            window.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Close the host window, that is, exit the web version instance (see <see cref="OnHostClosed"/>)
    /// </summary>
    public void CloseGame(GameRuntime? current)
    {
        var dispatcher = Application.Current.Dispatcher;
        if (dispatcher.CheckAccess())
        {
            _host?.Close();
        }
        else
        {
            dispatcher.Invoke(() => _host?.Close());
        }
    }

    /// <summary>
    /// Move the background 1080P web page host to the screen where the current main window is located and activate it for users to complete login or directly operate the page.
    /// </summary>
    public void ShowHostForInteraction()
    {
        var dispatcher = Application.Current.Dispatcher;
        if (dispatcher.CheckAccess())
        {
            EnsureHost().ShowForInteraction();
        }
        else
        {
            dispatcher.Invoke(() => EnsureHost().ShowForInteraction());
        }
    }

    /// <summary>
    /// The opened host is directly reused (restored when minimized), otherwise a new one is created. Called on the UI thread
    /// </summary>
    private CloudWebHostWindow EnsureHost()
    {
        if (_host is { IsClosed: false } existing)
        {
            if (existing.WindowState == WindowState.Minimized)
            {
                existing.WindowState = WindowState.Normal;
            }

            return existing;
        }

        var host = hostFactory();
        host.StopCaptureBeforeCloseAsync = StopCaptureBeforeCloseAsync;
        host.Closed += OnHostClosed;
        _host = host;

        // The host retains the full 1920x1080 client area and renders it off the virtual screen; the homepage only shows a thumbnail preview of it.
        host.ShowAsBackgroundHost();
        return host;
    }

    /// <summary>
    /// The host hosts the actual game page, and exits the web version instance after closing (CloseGame will also go here).
    /// </summary>
    private void OnHostClosed(object? sender, EventArgs e)
    {
        if (_host is { } host && ReferenceEquals(host, sender))
        {
            _host = null;
        }

        var app = Application.Current;
        if (app != null && !app.Dispatcher.HasShutdownStarted)
        {
            logger.LogInformation("The Yunyuanshen window has been closed, exit the web version instance");
            app.Dispatcher.BeginInvoke(new Action(app.Shutdown));
        }
    }
}
