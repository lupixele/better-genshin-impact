using System;

namespace BetterGenshinImpact.Core.Input.Backends.Win32;

/// <summary>
/// Windows keyboard and mouse backend: SendInput in the foreground, PostMessage in the background. Both channels are always available at the same time
/// </summary>
public sealed class Win32InputBackend : IInputBackend
{
    /// <param name="hWnd">Game window handle. When it is IntPtr.Zero, all operations on the background channel warn</param>
    public Win32InputBackend(IntPtr hWnd)
    {
        Foreground = new SendInputChannel();
        Background = new PostMessageChannel(hWnd);
    }

    public InputBackendKind Kind => InputBackendKind.Win32;

    public IInputChannel Foreground { get; }

    public IInputChannel Background { get; }

    public void ReleaseAll()
    {
        Background.ReleaseAll();
        Foreground.ReleaseAll();
    }

    public void Dispose()
    {
    }
}
