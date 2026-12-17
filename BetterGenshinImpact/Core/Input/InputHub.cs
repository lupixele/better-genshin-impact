using BetterGenshinImpact.Core.Input.Backends.Win32;
using System;
using System.Threading;

namespace BetterGenshinImpact.Core.Input;

/// <summary>
/// Unified entry for analog inputs.
/// The business code only takes the channel here and does not directly use the original implementations such as Simulation / PostMessageSimulator.
/// <para>
/// Channel references can only be held within a single task; objects that survive across tasks (static fields, DI singletons, Triggers, etc.) must be fetched from here every time.
/// Otherwise, the reference will expire after the backend is switched.
/// </para>
/// </summary>
public static class InputHub
{
    private static readonly object AttachLock = new();

    /// <summary>
    /// When not Attach: the Win32 backend of the window is not bound, the foreground is available, and the background warns
    /// </summary>
    private static IInputBackend _backend = new Win32InputBackend(IntPtr.Zero);

    public static IInputBackend Backend => Volatile.Read(ref _backend);

    public static IInputChannel Foreground => Backend.Foreground;

    /// <summary>
    /// Backstage channel. Same as <see cref="Foreground"/> under WebSdk / Gamepad backend
    /// </summary>
    public static IInputChannel Background => Backend.Background;

    /// <summary>
    /// Replace the current backend and release the old backend. Key release is handled explicitly by the stop process to avoid releasing global keys when binding a new backend.
    /// Only called when no tasks are running.
    /// Switching between (a,b),c,d is completed through it
    /// </summary>
    public static void Attach(IInputBackend backend)
    {
        ArgumentNullException.ThrowIfNull(backend);
        lock (AttachLock)
        {
            var old = Backend;
            if (ReferenceEquals(old, backend))
            {
                return;
            }

            Volatile.Write(ref _backend, backend);
            old.Dispose();
        }
    }

    /// <summary>
    /// Release the pressed keys in all channels of the current backend
    /// </summary>
    public static void ReleaseAll() => Backend.ReleaseAll();
}
