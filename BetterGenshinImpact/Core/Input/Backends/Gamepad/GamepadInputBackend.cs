using Vanara.PInvoke;

namespace BetterGenshinImpact.Core.Input.Backends.Gamepad;

/// <summary>
/// Handle backend (reserved, not implemented). The front and backends return to the same channel, and all operations are ignored after warning.
/// </summary>
public sealed class GamepadInputBackend : IInputBackend
{
    private readonly GamepadChannel _channel = new();

    public InputBackendKind Kind => InputBackendKind.Gamepad;

    public IInputChannel Foreground => _channel;

    public IInputChannel Background => _channel;

    public void ReleaseAll() => _channel.ReleaseAll();

    public void Dispose()
    {
    }
}

/// <summary>
/// Handle channel (reserved, not implemented).
/// <para>Convention when implementing: </para>
/// <list type="bullet">
/// <item>Override SimulateAction and map GIActions directly to handle input; </item>
/// <item>The key position configuration of the keyboard keys is checked into GIActions and then mapped; </item>
/// <item>MoveMouseBy is mapped to the right joystick and is a blocking call; </item>
/// <item>The original mouse button and MoveMouseTo are both warned and ignored. Coordinate click consists of two steps: "move + left click". If you only ignore movement, the left click will be mapped to a basic attack. </item>
/// </list>
/// </summary>
internal sealed class GamepadChannel : InputChannelBase
{
    private const string NotImplemented = "The handle backend is not implemented";

    protected override void OnKeyDown(User32.VK key) => WarnUnsupported(NotImplemented);

    protected override void OnKeyUp(User32.VK key) => WarnUnsupported(NotImplemented);

    protected override void OnMouseButton(InputMouseButton button, bool down) => WarnUnsupported(NotImplemented);

    protected override void OnMoveBy(int dx, int dy) => WarnUnsupported(NotImplemented);

    protected override void OnMoveTo(double absX, double absY) => WarnUnsupported(NotImplemented);

    protected override void OnScroll(int clicks) => WarnUnsupported(NotImplemented);

    /// <summary>
    /// When not implemented there is no actual pressed key
    /// </summary>
    public override bool IsKeyDown(User32.VK key) => false;

    public override void ReleaseAll() => TakePressedKeys();
}
