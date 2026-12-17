using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.GameTask.Runtime.Win32;
using BetterGenshinImpact.View.Windows;
using System.ComponentModel;
using Vanara.PInvoke;

namespace BetterGenshinImpact.GameTask.Runtime.WebPage;

/// <summary>
/// The game window of the Yuanyuanshen web version is the host window.
/// <para>
/// The host is a real top-level Win32 window, and WebView covers the client area, so geometry, front desk, minimization and window movement monitoring all directly reuse Win32 implementation.
/// Override survival judgment, input coordinate scaling, whether to rely on the foreground and activation method. Must be created and released on the UI thread.
/// </para>
/// </summary>
public sealed class WebPageGameWindow : Win32GameWindow
{
    private readonly CloudWebHostWindow _host;

    public WebPageGameWindow(CloudWebHostWindow host) : base(host.Handle)
    {
        _host = host;
        _host.Closing += OnHostClosing;
    }

    /// <summary>
    /// The host window is not closed, the RTC channel is open, and the game has been entered.
    /// Note: The screenshot maker will stop after disconnecting, but it will not automatically refresh the page or rebind. The web version instance still does not respond to hotkeys.
    /// Users can restart the screenshot maker on the main interface; if the page itself cannot be restored, close the Yuanyuanshen window and restart from the main instance.
    /// </summary>
    public override bool IsAlive => _host.IsGameReady;

    /// <summary>
    /// WebView2 pages are fixed to render at 100%, and cloud input coordinates do not scale with the DPI of the host monitor.
    /// </summary>
    public override GameViewport Viewport => new(SystemControl.GetCaptureRect(Handle), 1f);

    /// <summary>
    /// Input is sent to the cloud via RTC, no front desk is required: the task continues to run after defocusing
    /// </summary>
    public override bool RequiresForeground => false;

    /// <summary>
    /// Only restore from minimized, do not grab the front desk. Snatcher cannot get new frames after minimizing
    /// </summary>
    public override void Activate()
    {
        if (IsMinimized)
        {
            User32.ShowWindow(Handle, ShowWindowCommand.SW_RESTORE);
        }
    }

    /// <summary>
    /// Release all pressed keys before the page is destroyed (directly delivered to the page on the UI thread)
    /// </summary>
    private void OnHostClosing(object? sender, CancelEventArgs e) => InputHub.ReleaseAll();

    protected override void Dispose(bool disposing)
    {
        _host.Closing -= OnHostClosing;
        base.Dispose(disposing);
    }
}
