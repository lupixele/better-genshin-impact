using System;

namespace BetterGenshinImpact.Core.Input;

/// <summary>
/// A set of input and output that can be switched as a whole: Win32 (SendInput + PostMessage), WebSdk, Gamepad
/// </summary>
public interface IInputBackend : IDisposable
{
    InputBackendKind Kind { get; }

    /// <summary>
    /// Front desk channel
    /// </summary>
    IInputChannel Foreground { get; }

    /// <summary>
    /// Backstage channel. WebSdk / Gamepad has no distinction between front and backend, and is the same instance as <see cref="Foreground"/>
    /// </summary>
    IInputChannel Background { get; }

    /// <summary>
    /// Releases pressed keys in all channels
    /// </summary>
    void ReleaseAll();
}
