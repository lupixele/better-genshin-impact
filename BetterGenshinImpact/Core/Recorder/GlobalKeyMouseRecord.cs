using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Monitor;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Model;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.View.Windows;
using Gma.System.MouseKeyHook;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows.Forms;
using Wpf.Ui.Violeta.Controls;

namespace BetterGenshinImpact.Core.Recorder;

public class GlobalKeyMouseRecord : Singleton<GlobalKeyMouseRecord>
{
    /// <summary>
    /// Configure root. Singletons without a creator can pass parameters and temporarily read the configuration root (see section 5 of task-context-removal.md)
    /// </summary>
    private static AllConfig Config => ConfigService.Config!;

    private readonly ILogger<GlobalKeyMouseRecord> _logger = App.GetLogger<GlobalKeyMouseRecord>();

    private KeyMouseRecorder? _recorder;

    /// <summary>
    /// The running environment passed in at the beginning of this recording; screenshots during the recording (main interface judgment, perspective recording) use it, and it is null when not recorded.
    /// </summary>
    private volatile GameRuntime? _runtime;

    private readonly Dictionary<Keys, bool> _keyDownState = [];

    private IDisposable? _relativeMouseSubscription;

    private readonly System.Timers.Timer _timer = new();

    private bool _isInMainUi = false; // Is it in the main interface?

    public KeyMouseRecorderStatus Status { get; set; } = KeyMouseRecorderStatus.Stop;

    public GlobalKeyMouseRecord()
    {
        _timer.Elapsed += Tick;
        _timer.Interval = 50; // ms
    }

    /// <summary>
    /// Start keyboard and mouse recording. Whether the screenshotter has been started is checked by the caller (getting the runtime means it has been bound)
    /// </summary>
    /// <param name="runtime">The running environment used for recording, it is used during recording </param>
    /// <param name="inputType">Capture method relative to mouse movement</param>
    /// <returns>Whether recording was started successfully</returns>
    public async Task<bool> StartRecord(GameRuntime runtime,
        RelativeMouseInputType inputType = RelativeMouseInputType.DirectInput)
    {
        if (Status != KeyMouseRecorderStatus.Stop)
        {
            Toast.Warning("Already recording, please do not start the recording function again.");
            return false;
        }

        Status = KeyMouseRecorderStatus.Start;
        var taskTriggerStopped = false;
        try
        {
            runtime.Window.Activate();

            _logger.LogInformation("Recording: {Text}", "Real-time task is paused");
            _logger.LogInformation("Note: When recording, when switching between the main interface (the mouse is always in the center of the interface) and other interfaces (the mouse can move freely, such as maps, etc.), please take your hands off the mouse and wait for the recording mode to switch logs");

            for (var i = 3; i >= 1; i--)
            {
                _logger.LogInformation("Recording will start in {Sec} seconds...", i);
                await Task.Delay(1000);
            }

            TaskTriggerDispatcher.Instance().StopTimer();
            taskTriggerStopped = true;

            // The recorder and main interface judgment are both bound to the running environment when recording is started.
            _runtime = runtime;
            _recorder = new KeyMouseRecorder(runtime, Config);
            var monitorFactory = App.GetService<IRelativeMouseInputMonitorFactory>()
                                 ?? throw new InvalidOperationException("Relative mouse capture factory not registered");
            _relativeMouseSubscription = monitorFactory
                .Get(inputType)
                .Subscribe(RelativeMouseMoved);

            _timer.Start();
            Status = KeyMouseRecorderStatus.Recording;

            _logger.LogInformation("Recording: started, relative mouse capture mode: {InputType}", inputType);
            return true;
        }
        catch (Exception ex)
        {
            _timer.Stop();
            try
            {
                _relativeMouseSubscription?.Dispose();
            }
            catch (Exception disposeException)
            {
                _logger.LogWarning(disposeException, "Cleaning up relative mouse capture subscription failed");
            }
            _relativeMouseSubscription = null;
            _recorder = null;
            _runtime = null;

            if (taskTriggerStopped)
            {
                TaskTriggerDispatcher.Instance().StartTimer();
            }

            Status = KeyMouseRecorderStatus.Stop;
            _logger.LogError(ex, "Failed to start keyboard and mouse recording, relative mouse capture mode: {InputType}", inputType);
            await ThemedMessageBox.ErrorAsync(
                $"Failed to start keyboard and mouse recording: {ex.Message}",
                "Keyboard and mouse recording failed to start");
            return false;
        }
    }

    public string StopRecord()
    {
        if (Status != KeyMouseRecorderStatus.Recording)
        {
            throw new InvalidOperationException("Not recording and cannot be stopped");
        }

        _timer.Stop();

        var recorder = _recorder;
        _recorder = null;
        _runtime = null;
        var relativeMouseSubscription = _relativeMouseSubscription;
        _relativeMouseSubscription = null;

        try
        {
            relativeMouseSubscription?.Dispose();
            return recorder?.ToJsonMacro() ?? string.Empty;
        }
        finally
        {
            _logger.LogInformation("Recording: {Text}", "End recording");
            TaskTriggerDispatcher.Instance().StartTimer();
            Status = KeyMouseRecorderStatus.Stop;
        }
    }

    public void Tick(object? sender, EventArgs e)
    {
        // Only take screenshots to determine the main interface during recording and when the running environment at the beginning of recording is still valid.
        if (_runtime is not { IsStopping: false } runtime)
        {
            return;
        }

        var ra = runtime.CaptureToRectArea();
        var iconRa = ra.Find(ElementRecognition.Get("FriendChat", ra));
        var exist = iconRa.IsExist();
        if (exist != _isInMainUi)
        {
            _logger.LogInformation("Recording: {Text}", exist ? "Enter the main interface and capture the relative movement of the mouse" : "Leave the main interface and capture the absolute movement of the mouse");
        }
        _isInMainUi = exist;
        iconRa.Dispose();
        ra.Dispose();
    }

    public void GlobalHookKeyDown(KeyEventArgs e, DateTime time)
    {
        // Exclude hotkeys
        if (e.KeyCode.ToString() == Config.HotKeyConfig.KeyMouseMacroRecordHotkey)
        {
            return;
        }

        if (_keyDownState.TryGetValue(e.KeyCode, out var v))
        {
            if (v)
            {
                return; // The pressed state will no longer be recorded
            }
            else
            {
                _keyDownState[e.KeyCode] = true;
            }
        }
        else
        {
            _keyDownState.Add(e.KeyCode, true);
        }
        // Debug.WriteLine($"KeyDown: {e.KeyCode}");
        _recorder?.KeyDown(e, time);
    }

    public void GlobalHookKeyUp(KeyEventArgs e, DateTime time)
    {
        if (e.KeyCode.ToString() == Config.HotKeyConfig.Test1Hotkey)
        {
            return;
        }

        if (_keyDownState.TryGetValue(e.KeyCode, out bool state) && state)
        {
            // Debug.WriteLine($"KeyUp: {e.KeyCode}");
            _keyDownState[e.KeyCode] = false;
            _recorder?.KeyUp(e, time);
        }
    }

    public void GlobalHookMouseDown(MouseEventExtArgs e, DateTime time)
    {
        // Debug.WriteLine($"MouseDown: {e.Button}");
        _recorder?.MouseDown(e, time);
    }

    public void GlobalHookMouseUp(MouseEventExtArgs e, DateTime time)
    {
        // Debug.WriteLine($"MouseUp: {e.Button}");
        _recorder?.MouseUp(e, time);
    }

    public void GlobalHookMouseMoveTo(MouseEventExtArgs e, DateTime time)
    {
        if (_isInMainUi)
        {
            return;
        }
        // Debug.WriteLine($"MouseMove: {e.X}, {e.Y}");
        _recorder?.MouseMoveTo(e, time);
    }
    
    public void GlobalHookMouseWheel(MouseEventExtArgs e, DateTime time)
    {
        // Debug.WriteLine($"MouseWheel: {e.Delta}");
        _recorder?.MouseWheel(e, time);
    }

    private void RelativeMouseMoved(object? sender, RelativeMouseMoveEventArgs e)
    {
        if (e is { DeltaX: 0, DeltaY: 0 } || !_isInMainUi)
        {
            return;
        }
        // Debug.WriteLine($"MouseMoveBy: {e.DeltaX}, {e.DeltaY}");
        _recorder?.MouseMoveBy(e);
    }
}

public enum KeyMouseRecorderStatus
{
    Start,
    Recording,
    Stop
}
