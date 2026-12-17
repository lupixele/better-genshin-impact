using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Input.Backends.Win32;
using BetterGenshinImpact.GameTask.Runtime.WebPage;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.Service.Instance;
using BetterGenshinImpact.Service.Interface;
using BetterGenshinImpact.View.Windows;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace BetterGenshinImpact.GameTask.Runtime;

/// <summary>
/// Arrangement of game running environment: Select Provider, which is responsible for starting (binding), stopping (unbinding), and holding the current running environment.
/// <para>
/// All state changes are performed serially on the UI thread: windows and WinEventHook rely on message loops,
/// And StartAsync / StopAsync may be called from the task thread or the screenshot dispatch thread.
/// </para>
/// </summary>
public sealed class GameRuntimeService
{
    private readonly IGameRuntimeProvider _provider;
    private readonly TaskTriggerDispatcher _dispatcher;
    private readonly IConfigService _configService;
    private readonly ILogger<GameRuntimeService> _logger;
    /// <summary>
    /// Forward the running environment stop event to the current task.
    /// </summary>
    private readonly TaskStopService _taskStopService;
    private readonly SemaphoreSlim _startLock = new(1, 1);
    private Task _stopTask = Task.CompletedTask;
    private long _stopVersion;

    public GameRuntimeService(
        IEnumerable<IGameRuntimeProvider> providers,
        InstanceBootstrap bootstrap,
        TaskTriggerDispatcher dispatcher,
        IConfigService configService,
        ILogger<GameRuntimeService> logger,
        TaskStopService taskStopService)
    {
        _dispatcher = dispatcher;
        _configService = configService;
        _logger = logger;
        _taskStopService = taskStopService;

        var registered = providers.ToList();
        var expectedKind = bootstrap.Context.InstanceType == BetterGiInstanceType.WebView
            ? GameRuntimeKind.WebPage
            : GameRuntimeKind.Win32Window;
        _provider = registered.FirstOrDefault(p => p.Kind == expectedKind)
                    ?? throw new InvalidOperationException($"Not registered {expectedKind} Operating environment");
        if (_provider is WebPageRuntimeProvider webPageProvider)
        {
            webPageProvider.StopCaptureBeforeCloseAsync = StopAsync;
        }

        _dispatcher.UiTaskStopTickEvent += OnRuntimeLost;
    }

    /// <summary>
    /// Determined by the instance type, unchanged within the process
    /// </summary>
    public GameRuntimeKind Kind => _provider.Kind;

    /// <summary>
    /// The storage field of the current running environment. Both the task thread and the screenshot scheduling thread will read, and only write on the UI thread.
    /// </summary>
    private volatile GameRuntime? _current;

    /// <summary>
    /// Current operating environment. Null if the screenshotter is not started.
    /// Process-level objects are read every time they are used, do not cache them; run-time objects use the running environment obtained when constructed, do not read here
    /// </summary>
    public GameRuntime? Current
    {
        get => _current;
        private set => _current = value;
    }

    /// <summary>
    /// Whether the screenshotter has been started (the current running environment exists)
    /// </summary>
    public bool IsRunning => Current is not null;

    /// <summary>
    /// Obtaining the running environment (finding the window, starting the game, waiting for the web version to log in and queuing). Only changes on the UI thread
    /// </summary>
    public bool IsStarting { get; private set; }

    /// <summary>
    /// <see cref="IsStarting"/> Triggered on UI thread after change
    /// </summary>
    public event EventHandler? StartingChanged;

    /// <summary>
    /// Triggered on the UI thread after binding is completed
    /// </summary>
    public event EventHandler? Started;

    /// <summary>
    /// Triggered on the UI thread after unbinding is completed
    /// </summary>
    public event EventHandler? Stopped;

    /// <summary>
    /// Get the running environment and start the screenshot, and return the bound running environment; return null if it cannot be started. It has directly returned to the current running environment at runtime.
    /// The stop request will wait for this startup to be completed before unbinding. When a stop request is received during the acquisition, it will no longer be bound after the acquisition is completed (the web version can close the host window to end the wait).
    /// Exceptions thrown during the binding process (such as resolution non-compliance) will continue to be thrown upward after rollback, consistent with those before the transformation
    /// </summary>
    public Task<GameRuntime?> StartAsync(CancellationToken ct = default)
    {
        var stopVersion = Interlocked.Read(ref _stopVersion);
        var uiDispatcher = Application.Current.Dispatcher;
        return uiDispatcher.CheckAccess()
            ? StartCoreAsync(ct, stopVersion)
            : uiDispatcher.InvokeAsync(() => StartCoreAsync(ct, stopVersion)).Task.Unwrap();
    }

    /// <summary>
    /// Use the externally constructed running environment to start the screenshot maker. Currently it is only used for manual window selection. Called on the UI thread.
    /// Releases the passed running environment and returns false when it cannot be started.
    /// </summary>
    public bool Start(GameRuntime runtime)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        Application.Current.Dispatcher.VerifyAccess();

        if (IsRunning || !_stopTask.IsCompleted || _startLock.CurrentCount == 0 || !CheckTriggerInterval())
        {
            runtime.Input.Dispose();
            runtime.Dispose();
            return false;
        }

        Bind(runtime);
        return true;
    }

    /// <summary>
    /// Wait for the startup to complete and stop the screenshot maker: cancel the task, stop scheduling, and release the running environment. Don't close the game
    /// </summary>
    public Task StopAsync()
    {
        Interlocked.Increment(ref _stopVersion);
        var uiDispatcher = Application.Current.Dispatcher;
        return uiDispatcher.CheckAccess()
            ? QueueStopAsync()
            : uiDispatcher.InvokeAsync(QueueStopAsync).Task.Unwrap();
    }

    private Task QueueStopAsync()
    {
        // The same round of stops is only queued once; subsequent starts must wait until this unbinding is completed.
        if (_stopTask.IsCompleted)
        {
            _stopTask = StopCoreAsync();
        }

        return _stopTask;
    }

    private async Task StopCoreAsync()
    {
        await _startLock.WaitAsync();
        try
        {
            StopCurrent();
        }
        finally
        {
            _startLock.Release();
        }
    }

    private void StopCurrent()
    {
        var runtime = Current;
        if (runtime is null)
        {
            return;
        }

        Current = null;
        // First notify the object holding this running environment: subsequent screenshots and waiting will be processed as normal interrupts
        runtime.SignalStopping();
        _taskStopService.StopAll(TaskStopReason.RuntimeStopped); // Cancel tasks that depend on the current running environment
        _dispatcher.Stop();
        ReleaseInputBeforeDetach();
        InputHub.Attach(new Win32InputBackend(IntPtr.Zero));
        // The drawing content and map point status are based on this running environment as coordinates, and they no longer have meaning after unbinding.
        runtime.MaskWindowDrawingBoard.ClearAll();
        runtime.MaskWindowMapState.Reset();
        runtime.Dispose();
        Stopped?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Close the game. Snatcher will detect that the game has exited on the next dispatch and stop automatically
    /// </summary>
    public void CloseGame() => _provider.CloseGame(Current);

    private async Task<GameRuntime?> StartCoreAsync(CancellationToken ct, long stopVersion)
    {
        await _stopTask.WaitAsync(ct);
        await _startLock.WaitAsync(ct);
        try
        {
            // Starts that were queued before stopping the request cannot be restarted after unbinding.
            if (stopVersion != Interlocked.Read(ref _stopVersion))
            {
                return null;
            }

            if (Current is { } current)
            {
                return current;
            }

            if (!CheckTriggerInterval())
            {
                return null;
            }

            GameRuntime? runtime;
            SetStarting(true);
            try
            {
                runtime = await _provider.AcquireAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                _logger.LogInformation("Screenshotter startup canceled");
                return null;
            }
            finally
            {
                SetStarting(false);
            }

            if (runtime is null)
            {
                return null;
            }

            // A stop request was received during acquisition: no longer bound, which is equivalent to "unbind immediately after binding", but the mask will not flash and the trigger will not be loaded.
            if (stopVersion != Interlocked.Read(ref _stopVersion))
            {
                runtime.Input.Dispose();
                runtime.Dispose();
                return null;
            }

            Bind(runtime);
            return runtime;
        }
        finally
        {
            _startLock.Release();
        }
    }

    private void Bind(GameRuntime runtime)
    {
        var inputAttached = false;
        try
        {
            InputHub.Attach(runtime.Input);
            inputAttached = true;
            _dispatcher.Start(runtime, _configService.Get().TriggerInterval);
        }
        catch
        {
            _dispatcher.Stop();
            if (inputAttached)
            {
                ReleaseInputBeforeDetach();
                InputHub.Attach(new Win32InputBackend(IntPtr.Zero));
            }
            else
            {
                runtime.Input.Dispose();
            }

            runtime.Dispose();
            throw;
        }

        Current = runtime;
        _logger.LogDebug("The game running environment has been bound: {Kind}, window handle {Handle}", runtime.Kind, runtime.Window.Handle);
        Started?.Invoke(this, EventArgs.Empty);
    }

    private void SetStarting(bool value)
    {
        if (IsStarting == value)
        {
            return;
        }

        IsStarting = value;
        StartingChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ReleaseInputBeforeDetach()
    {
        try
        {
            InputHub.ReleaseAll();
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to release the key when unbinding the running environment");
        }
    }

    private bool CheckTriggerInterval()
    {
        if (_configService.Get().TriggerInterval > 0)
        {
            return true;
        }

        ThemedMessageBox.Error("The trigger firing frequency must be greater than 0");
        return false;
    }

    /// <summary>
    /// Screenshot scheduling found that the game has exited or the screenshotter has stopped
    /// </summary>
    private async void OnRuntimeLost(object? sender, EventArgs e)
    {
        try
        {
            await StopAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "The game running environment fails to stop");
        }
    }
}
