using System;

namespace BetterGenshinImpact.Core.Monitor;

public enum RelativeMouseInputType
{
    DirectInput,
    RawInput
}

public sealed class RelativeMouseMoveEventArgs(int deltaX, int deltaY, DateTime timestamp) : EventArgs
{
    public int DeltaX { get; } = deltaX;

    public int DeltaY { get; } = deltaY;

    public DateTime Timestamp { get; } = timestamp;
}

public interface IRelativeMouseInputMonitor
{
    /// <summary>
    /// Subscribe to relative mouse movement events. The first subscription will start collection, and the collection will stop after the last subscription is released.
    /// The callback is executed in the collection thread, and the subscriber switches to the UI thread when the UI needs to be operated.
    /// </summary>
    IDisposable Subscribe(EventHandler<RelativeMouseMoveEventArgs> handler);
}

public interface IRelativeMouseInputMonitorFactory
{
    IRelativeMouseInputMonitor Get(RelativeMouseInputType type);
}

public sealed class RawKeyboardInputEventArgs(
    ushort virtualKey,
    ushort scanCode,
    ushort flags,
    bool isKeyDown,
    DateTime timestamp) : EventArgs
{
    public ushort VirtualKey { get; } = virtualKey;

    public ushort ScanCode { get; } = scanCode;

    public ushort Flags { get; } = flags;

    public bool IsKeyDown { get; } = isKeyDown;

    public DateTime Timestamp { get; } = timestamp;
}

public interface IRawKeyboardInputMonitor
{
    /// <summary>
    /// Subscribe to Raw Input keyboard events. The first mouse or keyboard subscription starts collection.
    /// Stop collecting after the last subscription is released. The callback is executed on the collection thread.
    /// Processes containing RDP ActiveX should not implement this interface directly, otherwise it will override RDP's keyboard Raw Input registration.
    /// </summary>
    IDisposable SubscribeKeyboard(EventHandler<RawKeyboardInputEventArgs> handler);
}
