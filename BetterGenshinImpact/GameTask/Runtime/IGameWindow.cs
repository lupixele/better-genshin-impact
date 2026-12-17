using System;

namespace BetterGenshinImpact.GameTask.Runtime;

/// <summary>
/// The top-level window where the game screen is located, and the web version is the host window.
/// <para>
/// Members are all real-time queries and will be called on the thread pool thread of the screenshot schedule. The implementation cannot access WPF objects.
/// </para>
/// </summary>
public interface IGameWindow : IDisposable
{
    /// <summary>
    /// Top-level window handle. Used for screenshots, mask positioning and focus recovery
    /// </summary>
    nint Handle { get; }

    /// <summary>
    /// The process to which the window belongs. The web version is the current BetterGI process
    /// </summary>
    int ProcessId { get; }

    GameViewport Viewport { get; }

    /// <summary>
    /// Whether the game is still running. Win32: The game process does not exit; Web version: The host window is not closed and the RTC channel is open
    /// </summary>
    bool IsAlive { get; }

    /// <summary>
    /// The front window is <see cref="Handle"/>
    /// </summary>
    bool IsForeground { get; }

    bool IsMinimized { get; }

    /// <summary>
    /// Whether to operate the game depends on the front desk.
    /// Win32 is true (SendInput is only sent to the front window); web version is false (input is sent to the cloud via RTC), and the task continues to run after defocusing.
    /// </summary>
    bool RequiresForeground { get; }

    /// <summary>
    /// Make the window operational. Win32: Restore before juxtaposition; Web version: Only restore from minimized, do not grab the front desk
    /// </summary>
    void Activate();

    /// <summary>
    /// Window moves or scales. For notification only, the latest value is subject to <see cref="Viewport"/>
    /// </summary>
    event EventHandler? ViewportChanged;
}
