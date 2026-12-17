using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Mask;
using BetterGenshinImpact.GameTask.Model;
using Fischless.GameCapture;
using System;
using System.Threading;

namespace BetterGenshinImpact.GameTask.Runtime;

/// <summary>
/// Game running environment: a product of one-time binding, created by <see cref="IGameRuntimeProvider"/> and ended by <see cref="GameRuntimeService"/>.
/// The difference between the two environments is in the implementation of Provider and <see cref="IGameWindow"/>, only combination is done here;
/// Operations bound to it (screenshot, wait, click by 1080P coordinates) see GameRuntimeExtensions
/// </summary>
public sealed class GameRuntime(
    GameRuntimeKind kind,
    IGameWindow window,
    IGameCapture capture,
    IInputBackend input,
    ISystemInfo systemInfo,
    IMaskWindowDrawingBoard maskWindowDrawingBoard,
    IMaskWindowMapState maskWindowMapState) : IDisposable
{
    /// <summary>
    /// Cancel when unbundling begins. Not released: The holder will still read <see cref="Stopping"/> after Dispose;
    /// This CTS does not use a timer and will not be released or leaked.
    /// </summary>
    private readonly CancellationTokenSource _stopping = new();

    /// <summary>
    /// Type of operating environment
    /// </summary>
    public GameRuntimeKind Kind { get; } = kind;

    /// <summary>
    /// The top-level window where the game screen is located
    /// </summary>
    public IGameWindow Window { get; } = window ?? throw new ArgumentNullException(nameof(window));

    /// <summary>
    /// Screenshotter that has been started
    /// </summary>
    public IGameCapture Capture { get; } = capture ?? throw new ArgumentNullException(nameof(capture));

    /// <summary>
    /// It is handed over to InputHub.Attach when binding, and then InputHub is responsible for releasing it.
    /// </summary>
    public IInputBackend Input { get; } = input ?? throw new ArgumentNullException(nameof(input));

    /// <summary>
    /// The current frame area and its resolution derived data, constructed by the Provider before starting the screenshotter.
    /// CaptureAreaRect is synchronized by the scheduler when the window is moved or scaled; DpiScale remains a snapshot when bound
    /// </summary>
    public ISystemInfo SystemInfo { get; } = systemInfo ?? throw new ArgumentNullException(nameof(systemInfo));

    /// <summary>
    /// The drawing is overlaid on the screen of this running environment, and the coordinates are the captured pixels.
    /// Borrowing process-level DI singleton, it does not belong to the running environment: Dispose does not release; the content is cleared by GameRuntimeService when unbinding
    /// </summary>
    public IMaskWindowDrawingBoard MaskWindowDrawingBoard { get; } =
        maskWindowDrawingBoard ?? throw new ArgumentNullException(nameof(maskWindowDrawingBoard));

    /// <summary>
    /// The map point status of this running environment (whether it is on the big map, viewport).
    /// Same as <see cref="MaskWindowDrawingBoard"/>: Borrow the process-level DI singleton, Dispose does not release it; it is reset by GameRuntimeService when unbinding
    /// </summary>
    public IMaskWindowMapState MaskWindowMapState { get; } =
        maskWindowMapState ?? throw new ArgumentNullException(nameof(maskWindowMapState));

    /// <summary>
    /// Cancel when this operating environment starts to unbind. The runtime object determines "my running environment has ended" based on this, and there is no need to query which one is currently bound.
    /// </summary>
    public CancellationToken Stopping => _stopping.Token;

    /// <summary>
    /// Has this operating environment started to unbind?
    /// </summary>
    public bool IsStopping => _stopping.IsCancellationRequested;

    /// <summary>
    /// Called by GameRuntimeService in the first step of unbinding, it can be called repeatedly.
    /// Registered callbacks are executed synchronously on the calling thread (UI thread), and the registrant can only perform light operations.
    /// </summary>
    internal void SignalStopping()
    {
        if (!_stopping.IsCancellationRequested)
        {
            _stopping.Cancel();
        }
    }

    /// <summary>
    /// Release the screenshotter and window listener. Does not close the game and does not release <see cref="Input"/>, <see cref="MaskWindowDrawingBoard"/>, <see cref="MaskWindowMapState"/>
    /// </summary>
    public void Dispose()
    {
        SignalStopping();
        Capture.Dispose();
        Window.Dispose();
    }
}
