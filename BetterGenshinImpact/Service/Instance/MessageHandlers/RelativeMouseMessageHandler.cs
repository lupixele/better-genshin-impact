using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using BetterGenshinImpact.Core.Monitor;
using BetterGenshinImpact.Core.Simulator;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Service.ChildSession;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vanara.PInvoke;

namespace BetterGenshinImpact.Service.Instance.MessageHandlers;

/// <summary>
/// Handles desktop clone-relative mouse messages and manages Raw Input, mouse hiding, and region restrictions in the main session.
/// Message confirmation status is placed in the same class as local capture, ensuring that it will only be enabled after the ChildSession confirms that the move is successful.
/// <see cref="LocalCursorCapture"/>。
/// </summary>
internal sealed class RelativeMouseMessageHandler
{
    private static readonly TimeSpan RelativeMouseFlushInterval = TimeSpan.FromMilliseconds(10);
    private static readonly TimeSpan RelativeMouseStateInterval = TimeSpan.FromMilliseconds(5);
    private const int AltPressedState = 1;

    private readonly InstanceContext _context;
    private readonly IServiceProvider _serviceProvider;
    private readonly RawInputMonitor _rawInputMonitor;
    private readonly LocalCursorCapture _localCursorCapture;
    private readonly Func<InstanceConnection, bool> _isParentConnection;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<int, InstanceConnection> _targets = new();
    private readonly object _subscriptionLock = new();
    private readonly object _accumulatorLock = new();

    private IDisposable? _rawMouseInputSubscription;
    private DispatcherTimer? _stateTimer;
    private long _accumulatedX;
    private long _accumulatedY;
    private long _accumulationStartedAt;
    private DateTime _lastTimestamp;
    private int _pressedAltMask;
    private int _handlingConfirmed;
    private int _captureEnabled;
    private int _forwardingEnabled;
    private int _gameMouseModeEnabled;

    internal RelativeMouseMessageHandler(
        InstanceContext context,
        IServiceProvider serviceProvider,
        RawInputMonitor rawInputMonitor,
        Func<InstanceConnection, bool> isParentConnection,
        ILogger logger)
    {
        _context = context;
        _serviceProvider = serviceProvider;
        _rawInputMonitor = rawInputMonitor;
        _isParentConnection = isParentConnection;
        _logger = logger;
        _localCursorCapture = new LocalCursorCapture(logger);
    }

    /// <summary>
    /// The ChildSession is only acknowledged as being handled when Genshin Impact is in the foreground and the entire batch of SendInputs succeeds.
    /// The return value will be written back to Primary by the connection layer as a necessary condition for hiding and restricting the local mouse.
    /// </summary>
    internal bool HandleBatch(
        InstanceConnection connection,
        ulong firstSequence,
        IReadOnlyList<RelativeMouseSample> samples)
    {
        _logger.LogTrace(
            "Received relative mouse batch: serial number {FirstSequence}, sample number {SampleCount}",
            firstSequence,
            samples.Count);
        if (_context.InstanceType != BetterGiInstanceType.ChildSession
            || !_isParentConnection(connection)
            || !IsGameOperable())
        {
            return false;
        }

        try
        {
            foreach (var sample in samples)
            {
                Simulation.SendInput.Mouse.MoveMouseBy(sample.DeltaX, sample.DeltaY);
            }
            return true;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(
                exception,
                "Failed to send pipeline relative mouse movement to frontend Genshin Impact: Serial number {FirstSequence}",
                firstSequence);
            return false;
        }
    }

    /// <summary>
    /// Primary receives the processing result of ChildSession. Invalid connections and successful responses during Alt presses are ignored.
    /// </summary>
    internal void HandleResult(
        InstanceConnection connection,
        RelativeMouseResult result)
    {
        if (_context.InstanceType != BetterGiInstanceType.Primary
            || connection.RemoteEndpoint is not
            {
                InstanceType: BetterGiInstanceType.ChildSession
            } endpoint
            || !_targets.TryGetValue(endpoint.WindowsSessionId, out var target)
            || !ReferenceEquals(target, connection))
        {
            return;
        }

        var handled = result.Handled && Volatile.Read(ref _pressedAltMask) == 0;
        _logger.LogTrace(
            "Received relative mouse processing result: last serial number {LastSequence}, processed {Handled}",
            result.LastSequence,
            handled);
        SetHandlingConfirmed(handled);
    }

    /// <summary>
    /// Register the ChildSession that needs to receive relative mouse data, and start local Raw Input listening.
    /// At this time, the mouse will not be hidden immediately, and a successful processing receipt must be received first.
    /// </summary>
    internal InstanceIpcEnvelope HandleSubscribe(
        InstanceConnection connection,
        InstanceIpcEnvelope request)
    {
        if (_context.InstanceType != BetterGiInstanceType.Primary)
        {
            throw new InvalidOperationException("Only the Primary instance can forward desktop clone relative mouse data.");
        }

        var endpoint = connection.RemoteEndpoint
                         ?? throw new InvalidOperationException("The relative mouse subscriber has not been registered as a child instance.");
        if (endpoint.InstanceType != BetterGiInstanceType.ChildSession)
        {
            throw new InvalidOperationException("Only ChildSession child instances can subscribe to relative mouse data.");
        }

        _targets[endpoint.WindowsSessionId] = connection;
        if (IsGameMouseModeEnabled)
        {
            StartForwarding();
        }
        return InstanceIpcEnvelope.Response(
            request,
            new RelativeMouseState { IsSubscribed = true });
    }

    internal InstanceIpcEnvelope HandleUnsubscribe(
        InstanceConnection connection,
        InstanceIpcEnvelope request)
    {
        if (connection.RemoteEndpoint is { } endpoint)
        {
            RemoveTarget(endpoint.WindowsSessionId);
        }
        return InstanceIpcEnvelope.Response(
            request,
            new RelativeMouseState { IsSubscribed = false });
    }

    /// <summary>
    /// Removes targets when a child instance logs off or is disconnected; restores local mouse state after the last target is removed.
    /// </summary>
    internal void RemoveTarget(int windowsSessionId)
    {
        _targets.TryRemove(windowsSessionId, out _);
        StopIfUnused();
    }

    internal bool IsGameMouseModeEnabled =>
        Volatile.Read(ref _gameMouseModeEnabled) != 0;

    /// <summary>
    /// Switch desktop clone mouse mode. Normal mouse mode retains child instance subscriptions but stops collection and pipeline forwarding.
    /// </summary>
    internal void SetGameMouseModeEnabled(bool enabled)
    {
        if (_context.InstanceType != BetterGiInstanceType.Primary)
        {
            throw new InvalidOperationException("Only the Primary instance can switch the desktop clone mouse mode.");
        }

        var newState = enabled ? 1 : 0;
        if (Interlocked.Exchange(ref _gameMouseModeEnabled, newState) == newState)
        {
            return;
        }

        if (enabled)
        {
            if (!_targets.IsEmpty)
            {
                StartForwarding();
            }
            return;
        }

        Stop();
    }

    /// <summary>
    /// Stop the entire relative mouse pipeline. Can be called from a non-UI thread, actual cleanup is switched to the UI thread.
    /// </summary>
    internal void Stop()
    {
        Interlocked.Exchange(ref _forwardingEnabled, 0);
        Interlocked.Exchange(ref _handlingConfirmed, 0);
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            StopRawInputCapture();
            _localCursorCapture.Release();
            ClearAccumulator();
            return;
        }

        void CleanupOnUiThread()
        {
            _stateTimer?.Stop();
            StopRawInputCapture();
            _localCursorCapture.Release();
            ClearAccumulator();
        }

        if (dispatcher.CheckAccess())
        {
            CleanupOnUiThread();
        }
        else
        {
            _ = dispatcher.BeginInvoke(
                DispatcherPriority.Send,
                new Action(CleanupOnUiThread));
        }
    }

    private void StartForwarding()
    {
        if (!IsGameMouseModeEnabled)
        {
            return;
        }

        Interlocked.Exchange(ref _forwardingEnabled, 1);
        Interlocked.Exchange(ref _handlingConfirmed, 0);
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            return;
        }

        _ = dispatcher.BeginInvoke(new Action(() =>
        {
            if (!IsGameMouseModeEnabled
                || Volatile.Read(ref _forwardingEnabled) == 0
                || _targets.IsEmpty)
            {
                return;
            }

            if (_stateTimer is null)
            {
                _stateTimer = new DispatcherTimer(
                    DispatcherPriority.Input,
                    dispatcher)
                {
                    Interval = RelativeMouseStateInterval
                };
                _stateTimer.Tick += OnStateTimerTick;
            }

            _stateTimer.Start();
            RefreshCaptureState();
        }));
    }

    private void StopIfUnused()
    {
        if (!_targets.IsEmpty)
        {
            return;
        }
        Stop();
    }

    private void SetHandlingConfirmed(bool handled)
    {
        var state = handled ? 1 : 0;
        if (Interlocked.Exchange(ref _handlingConfirmed, state) == state)
        {
            return;
        }

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is not null)
        {
            _ = dispatcher.BeginInvoke(
                DispatcherPriority.Send,
                new Action(RefreshCaptureState));
        }
    }

    private void StopRawInputCapture()
    {
        Interlocked.Exchange(ref _captureEnabled, 0);
        lock (_subscriptionLock)
        {
            _rawMouseInputSubscription?.Dispose();
            _rawMouseInputSubscription = null;
        }

        Interlocked.Exchange(ref _pressedAltMask, 0);
        Interlocked.Exchange(ref _handlingConfirmed, 0);
    }

    private void OnRelativeMouseMoved(object? sender, RelativeMouseMoveEventArgs eventArgs)
    {
        if (Volatile.Read(ref _captureEnabled) == 0)
        {
            return;
        }

        RelativeMouseSample? sampleToSend = null;
        lock (_accumulatorLock)
        {
            var now = Stopwatch.GetTimestamp();
            if (HasDirectionReversed(
                    _accumulatedX,
                    _accumulatedY,
                    eventArgs.DeltaX,
                    eventArgs.DeltaY))
            {
                sampleToSend = TakeAccumulatedSample();
            }

            if (_accumulationStartedAt == 0)
            {
                _accumulationStartedAt = now;
            }

            _accumulatedX += eventArgs.DeltaX;
            _accumulatedY += eventArgs.DeltaY;
            _lastTimestamp = eventArgs.Timestamp;

            if (sampleToSend is null
                && Stopwatch.GetElapsedTime(
                    _accumulationStartedAt,
                    now) >= RelativeMouseFlushInterval)
            {
                sampleToSend = TakeAccumulatedSample();
            }
        }

        if (sampleToSend is not null)
        {
            QueueSample(sampleToSend.Value);
        }
    }

    private void OnStateTimerTick(object? sender, EventArgs eventArgs)
    {
        RefreshCaptureState();
    }

    /// <summary>
    /// Update capture status based on RDP focus, Alt status, and ChildSession receipts.
    /// Raw Input can be started first to send the first sample, but Hide and ClipCursor must wait for a success receipt.
    /// </summary>
    private void RefreshCaptureState()
    {
        if (!IsGameMouseModeEnabled
            || Volatile.Read(ref _forwardingEnabled) == 0
            || _targets.IsEmpty)
        {
            _stateTimer?.Stop();
            StopRawInputCapture();
            _localCursorCapture.Release();
            ClearAccumulator();
            return;
        }

        var altPressed = IsAltPressed();
        var previousAltState = Interlocked.Exchange(
            ref _pressedAltMask,
            altPressed ? AltPressedState : 0);
        if (altPressed && previousAltState == 0)
        {
            Interlocked.Exchange(ref _handlingConfirmed, 0);
        }

        var childSessionService = _serviceProvider.GetService<ChildSessionService>();
        if (childSessionService?.TryGetRelativeMouseCaptureBounds(out var captureBounds) != true)
        {
            Interlocked.Exchange(ref _captureEnabled, 0);
            Interlocked.Exchange(ref _handlingConfirmed, 0);
            _localCursorCapture.Release();
            ClearAccumulator();
            return;
        }

        if (Volatile.Read(ref _pressedAltMask) != 0)
        {
            Interlocked.Exchange(ref _captureEnabled, 0);
            Interlocked.Exchange(ref _handlingConfirmed, 0);
            ClearAccumulator();
            try
            {
                _localCursorCapture.ReleaseTemporarily();
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "Failed to lift local mouse restrictions while holding down Alt");
            }
            return;
        }

        // Subscriptions remain alive throughout the forwarding lifetime. Focus or Alt state only pauses event processing,
        // Avoid short-term focus judgment jitter by repeatedly destroying and rebuilding the Raw Input message thread.
        try
        {
            lock (_subscriptionLock)
            {
                _rawMouseInputSubscription ??= _rawInputMonitor.Subscribe(OnRelativeMouseMoved);
            }
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Failed to start desktop clone Raw Input relative mouse capture");
            Interlocked.Exchange(ref _captureEnabled, 0);
            Interlocked.Exchange(ref _handlingConfirmed, 0);
            StopRawInputCapture();
            _localCursorCapture.Release();
            ClearAccumulator();
            return;
        }

        Interlocked.Exchange(ref _captureEnabled, 1);
        if (Volatile.Read(ref _handlingConfirmed) != 0)
        {
            try
            {
                _localCursorCapture.Capture(captureBounds);
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "Failed to hide and restrict desktop clone local mouse");
                _localCursorCapture.Release();
            }
        }
        else
        {
            _localCursorCapture.Release();
        }

        RelativeMouseSample? sampleToSend = null;
        lock (_accumulatorLock)
        {
            if (_accumulationStartedAt != 0
                && Stopwatch.GetElapsedTime(
                    _accumulationStartedAt,
                    Stopwatch.GetTimestamp()) >= RelativeMouseFlushInterval)
            {
                sampleToSend = TakeAccumulatedSample();
            }
        }

        if (sampleToSend is not null)
        {
            SendSampleIfFocused(sampleToSend.Value);
        }
    }

    private void QueueSample(RelativeMouseSample sample)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            return;
        }

        _ = dispatcher.BeginInvoke(
            DispatcherPriority.Input,
            new Action(() => SendSampleIfFocused(sample)));
    }

    private void SendSampleIfFocused(RelativeMouseSample sample)
    {
        if (!IsGameMouseModeEnabled
            || Volatile.Read(ref _forwardingEnabled) == 0
            || _targets.IsEmpty
            || Volatile.Read(ref _pressedAltMask) != 0
            || Volatile.Read(ref _captureEnabled) == 0)
        {
            return;
        }

        var eventArgs = new RelativeMouseMoveEventArgs(
            sample.DeltaX,
            sample.DeltaY,
            sample.Timestamp);
        foreach (var connection in _targets.Values)
        {
            connection.EnqueueRelativeMouse(eventArgs);
        }
    }

    private static bool IsAltPressed()
    {
        // Poll the asynchronous key state to avoid overwriting the input target of RDP ActiveX after registering the process-level keyboard Raw Input.
        return IsKeyPressed(User32.VK.VK_LMENU)
               || IsKeyPressed(User32.VK.VK_RMENU);
    }

    private static bool IsKeyPressed(User32.VK key)
    {
        return (User32.GetAsyncKeyState((int)key) & 0x8000) != 0;
    }

    /// <summary>
    /// Whether the game can now receive input: judge by the running environment when there is a running environment, judge by the process name of the foreground window when the screenshot is not started.
    /// Same as ChildSessionService, GameRuntimeService is fetched from the container on demand and does not form dependencies during construction.
    /// </summary>
    private bool IsGameOperable()
    {
        var runtime = _serviceProvider.GetService<GameRuntimeService>()?.Current;
        return runtime?.IsOperable() ?? SystemControl.IsGameForeground(null);
    }

    private RelativeMouseSample? TakeAccumulatedSample()
    {
        if (_accumulatedX == 0 && _accumulatedY == 0)
        {
            ResetAccumulator();
            return null;
        }

        var sample = new RelativeMouseSample(
            ClampToInt32(_accumulatedX),
            ClampToInt32(_accumulatedY),
            _lastTimestamp);
        ResetAccumulator();
        return sample;
    }

    private void ClearAccumulator()
    {
        lock (_accumulatorLock)
        {
            ResetAccumulator();
        }
    }

    private void ResetAccumulator()
    {
        _accumulatedX = 0;
        _accumulatedY = 0;
        _accumulationStartedAt = 0;
        _lastTimestamp = default;
    }

    private static bool HasDirectionReversed(
        long accumulatedX,
        long accumulatedY,
        int deltaX,
        int deltaY)
    {
        if ((accumulatedX == 0 && accumulatedY == 0)
            || (deltaX == 0 && deltaY == 0))
        {
            return false;
        }

        return (double)accumulatedX * deltaX
               + (double)accumulatedY * deltaY < 0;
    }

    private static int ClampToInt32(long value)
    {
        return (int)Math.Clamp(value, int.MinValue, int.MaxValue);
    }
}
