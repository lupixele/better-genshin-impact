using BetterGenshinImpact.Helpers;
using Microsoft.Extensions.Logging;
using System;
using Vanara.PInvoke;

namespace BetterGenshinImpact.Core.Input.Backends.WebSdk;

/// <summary>
/// Yuanyuanshen web version backend: translates channel operations into function calls of the page SDK (ys-input-inject.js).
/// The web version has no distinction between front and backend. The backend itself is the only channel, and both <see cref="Foreground"/> and <see cref="Background"/> return themselves.
/// <para>
/// The pointer position is saved by the SDK (setAbsPosition), and keystrokes and relative movements use it by default; press and hold duration uses the SDK's default value
/// (keyHoldMs 60 ms, clickHoldMs 35 ms), when adjustment is needed, pass <c>Sdk.Invoke("setDefaults", …)</c>.
/// </para>
/// Created by WebPageRuntimeProvider, GameRuntimeService is responsible for InputHub.Attach.
/// </summary>
public sealed class WebSdkInputBackend : InputChannelBase, IInputBackend
{
    // TODO (Yun Yuanshen web version): The deviation value of the relative movement of the mouse has not been measured yet, and it is temporarily based on 1:1 transparent transmission.
    // dx/dy is sent as the rel parameter of ClientCore.mouseMove. Whether the relative displacement is equivalent to SendInput on the desktop has not yet been verified.
    // The caller usually multiplies SystemInfo.DpiScale of the running environment before passing it in, which needs to be taken into consideration when calibrating.
    // After actual measurement, only adjust these two coefficients, do not compensate in the business code.
    private const double RelativeMoveScaleX = 1.0;
    private const double RelativeMoveScaleY = 1.0;

    // TODO (Yun Yuanshen web version): The direction and step length of the scroll wheel have not been measured yet. For now, use Windows’ 120/frame transparent transmission.
    private const int WheelDeltaPerClick = 120;

    private readonly Func<RECT> _canvasRect;

    /// <param name="sdk">SDK call bridge, held and released by the host </param>
    /// <param name="canvasRect">The physical pixel rectangle of the game screen on the screen should be consistent with the screenshot area</param>
    public WebSdkInputBackend(IWebInputBridge sdk, Func<RECT> canvasRect)
    {
        Sdk = sdk ?? throw new ArgumentNullException(nameof(sdk));
        _canvasRect = canvasRect ?? throw new ArgumentNullException(nameof(canvasRect));
    }

    /// <summary>
    /// Extension port: Directly call other functions of the SDK for needs that cannot be expressed by the keyboard and mouse interface, such as sendIme, sendClipboard, setDefaults, look
    /// </summary>
    public IWebInputBridge Sdk { get; }

    public InputBackendKind Kind => InputBackendKind.WebSdk;

    public IInputChannel Foreground => this;

    public IInputChannel Background => this;

    #region 原子操作

    protected override void OnKeyDown(User32.VK key) => InvokeKey("keyDown", key);

    protected override void OnKeyUp(User32.VK key) => InvokeKey("keyUp", key);

    protected override void OnKeyPress(User32.VK key) => InvokeKey("tapKey", key);

    protected override void OnMouseButton(InputMouseButton button, bool down)
    {
        if (TryGetButtonName(button, out var name))
        {
            Sdk.Invoke(down ? "mouseDown" : "mouseUp", name);
        }
    }

    protected override void OnMouseClick(InputMouseButton button)
    {
        if (TryGetButtonName(button, out var name))
        {
            Sdk.Invoke("click", name);
        }
    }

    protected override void OnMoveBy(int dx, int dy) =>
        Sdk.Invoke("mouseMove", dx * RelativeMoveScaleX, dy * RelativeMoveScaleY);

    /// <summary>
    /// Desktop 0~65535 coordinates -> screen physical pixels -> normalized to 0~1 relative to the game screen
    /// </summary>
    protected override void OnMoveTo(double absX, double absY)
    {
        var rect = _canvasRect();
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            WarnUnsupported("Mouse positioning when the game screen area is empty");
            return;
        }

        var screen = PrimaryScreen.WorkingArea;
        var x = Math.Clamp((absX * screen.Width / 65535d - rect.Left) / rect.Width, 0d, 1d);
        var y = Math.Clamp((absY * screen.Height / 65535d - rect.Top) / rect.Height, 0d, 1d);

        // The position is saved by the SDK and is used by subsequent keystrokes and relative movements
        Sdk.Invoke("setAbsPosition", x, y);
        Sdk.Invoke("mouseMove", 0, 0);
    }

    protected override void OnScroll(int clicks) => Sdk.Invoke("scroll", clicks * WheelDeltaPerClick);

    #endregion

    /// <summary>
    /// The releaseAll of the SDK will release all the keys recorded on the page side, and the local records will be cleared simultaneously.
    /// Satisfy <see cref="IInputChannel.ReleaseAll"/> and <see cref="IInputBackend.ReleaseAll"/> at the same time
    /// </summary>
    public override void ReleaseAll()
    {
        TakePressedKeys();
        try
        {
            Sdk.Invoke("releaseAll");
        }
        catch (InvalidOperationException e)
        {
            // Release commands can no longer be sent when the page or bridge is closed. ReleaseAll is often called in finally and cannot be allowed to throw and cover up the original exception.
            Logger.LogDebug(e, "Yun Yuanshen page has been closed, skip the release button");
        }
    }

    /// <summary>
    /// The bridge is held and released by the host and is not released here.
    /// </summary>
    public void Dispose()
    {
    }

    private void InvokeKey(string method, User32.VK key)
    {
        if (WebKeyCodes.TryGetCode(key, out var code))
        {
            Sdk.Invoke(method, code);
        }
        else
        {
            WarnUnsupported($"Button {key}");
        }
    }

    private bool TryGetButtonName(InputMouseButton button, out string name)
    {
        name = button switch
        {
            InputMouseButton.Left => "left",
            InputMouseButton.Right => "right",
            InputMouseButton.Middle => "middle",
            _ => string.Empty,
        };
        if (name.Length > 0)
        {
            return true;
        }

        WarnUnsupported($"Mouse key {button}");
        return false;
    }
}
