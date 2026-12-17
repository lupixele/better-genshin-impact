using BetterGenshinImpact.GameTask.KeyMacro.Script;
using BetterGenshinImpact.Model;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows.Input;
using Vanara.PInvoke;

namespace BetterGenshinImpact.GameTask.KeyMacro;

/// <summary>
/// A key macro's trigger state machine and execution thread. When the shortcut key settings change, they are discarded and rebuilt by the host, so the name, trigger method, and shortcut keys remain unchanged within the instance;
/// The script reads the latest content each time it starts execution
/// </summary>
internal sealed class KeyMacroRunner
{
    /// <summary>
    /// Minimum interval between rounds in loop mode to avoid scripts without waits sending input at CPU speed
    /// </summary>
    private const int MinLoopIntervalMs = 10;

    /// <summary>
    /// How long after the hold cycle starts to check the physical state of the shortcut key. The system key status may not have been updated when the keyboard hook is called back.
    /// </summary>
    private const int HoldCheckGraceMs = 150;

    /// <summary>
    /// The cache duration of the game's foreground state to avoid querying the foreground process for every command
    /// </summary>
    private const int ForegroundCacheMs = 50;

    /// <summary>
    /// Skip warnings for invalid instructions listing up to a few errors
    /// </summary>
    private const int MaxLoggedErrors = 3;

    private static readonly ILogger Logger = App.GetLogger<KeyMacroRunner>();

    /// <summary>
    /// Protect execution threads, cancellation sources, and stop reasons
    /// </summary>
    private readonly object _lock = new();

    /// <summary>
    /// Macro definition, read the latest script when starting execution
    /// </summary>
    private readonly KeyMacroDefinition _definition;

    /// <summary>
    /// Macro name (snapshot at creation time, used for log and thread names)
    /// </summary>
    private readonly string _name;

    /// <summary>
    /// Trigger mode
    /// </summary>
    private readonly KeyMacroTriggerMode _mode;

    /// <summary>
    /// Parsing options, including keys corresponding to shortcut keys
    /// </summary>
    private readonly KeyMacroParseOptions _parseOptions;

    /// <summary>
    /// Virtual keys for checking physical key state while holding down loop
    /// </summary>
    private readonly User32.VK? _holdCheckKey;

    /// <summary>
    /// Determine whether the game is in the foreground
    /// </summary>
    private readonly Func<bool> _isGameForeground;

    /// <summary>
    /// Get the area of ​​the game screen on the screen for moveto and click with coordinates to convert coordinates
    /// </summary>
    private readonly Func<RECT?> _getGameArea;

    /// <summary>
    /// The thread being executed, or null if not running
    /// </summary>
    private Thread? _thread;

    /// <summary>
    /// Cancellation source of this execution
    /// </summary>
    private CancellationTokenSource? _cts;

    /// <summary>
    /// The reason for stopping this execution will not be overwritten after the first setting.
    /// </summary>
    private string? _stopReason;

    /// <summary>
    /// Whether the shortcut key is pressed (keyboard and mouse monitoring type), used to filter repeated KeyDown when long-pressed
    /// </summary>
    private volatile bool _keyHeld;

    /// <summary>
    /// Last parsed script text
    /// </summary>
    private string? _cachedScript;

    /// <summary>
    /// The result of the last analysis
    /// </summary>
    private KeyMacroDocument _cachedDocument = KeyMacroDocument.Empty;

    /// <summary>
    /// Operation status changes. Triggered on the execution thread or hotkey thread, the subscriber is responsible for switching threads
    /// </summary>
    public event EventHandler? RunningChanged;

    /// <summary>
    /// Is it being executed?
    /// </summary>
    public bool IsRunning
    {
        get
        {
            lock (_lock)
            {
                return _thread != null;
            }
        }
    }

    /// <summary>
    /// Create Runner
    /// </summary>
    /// <param name="definition">Macro definition</param>
    /// <param name="hotKey">Registered shortcut keys</param>
    /// <param name="isGameForeground">Determine whether the game is in the foreground</param>
    /// <param name="getGameArea">Get the area of ​​the game screen on the screen. If it cannot be obtained, return null</param>
    public KeyMacroRunner(KeyMacroDefinition definition, HotKey hotKey, Func<bool> isGameForeground, Func<RECT?> getGameArea)
    {
        _definition = definition;
        _name = definition.Name;
        _mode = definition.TriggerMode;
        _isGameForeground = isGameForeground;
        _getGameArea = getGameArea;
        _parseOptions = CreateParseOptions(_mode, hotKey);
        _holdCheckKey = _parseOptions.HotkeyKey ?? _parseOptions.HotkeyButton switch
        {
            KeyMacroMouseButton.X1 => User32.VK.VK_XBUTTON1,
            KeyMacroMouseButton.X2 => User32.VK.VK_XBUTTON2,
            _ => null
        };
    }

    /// <summary>
    /// Generate parsing options by shortcut key: Single-key shortcut keys cannot appear in scripts.
    /// Key combinations (only global hotkeys are available) will not be triggered by pressing the primary key alone, and this check will not be performed.
    /// </summary>
    public static KeyMacroParseOptions CreateParseOptions(KeyMacroTriggerMode mode, HotKey hotKey)
    {
        if (hotKey.MouseButton is MouseButton.XButton1 or MouseButton.XButton2)
        {
            return new KeyMacroParseOptions(mode, null,
                hotKey.MouseButton == MouseButton.XButton1 ? KeyMacroMouseButton.X1 : KeyMacroMouseButton.X2);
        }

        if (hotKey.Key == Key.None || hotKey.Modifiers != ModifierKeys.None)
        {
            return new KeyMacroParseOptions(mode);
        }

        return new KeyMacroParseOptions(mode, (User32.VK)KeyInterop.VirtualKeyFromKey(hotKey.Key));
    }

    /// <summary>
    /// Keyboard and mouse monitoring: shortcut key presses
    /// </summary>
    public void OnKeyDown()
    {
        if (_keyHeld)
        {
            // Keyboard hook triggers KeyDown repeatedly when long pressed
            return;
        }

        _keyHeld = true;
        OnTrigger();
    }

    /// <summary>
    /// Keyboard and mouse monitoring: shortcut keys are released. Press and hold to terminate the cycle immediately
    /// </summary>
    public void OnKeyUp()
    {
        _keyHeld = false;
        if (_mode == KeyMacroTriggerMode.Hold)
        {
            Stop("Release the shortcut key");
        }
    }

    /// <summary>
    /// Global hotkey: shortcut key pressed (global hotkey does not receive release event)
    /// </summary>
    public void OnPressed()
    {
        OnTrigger();
    }

    /// <summary>
    /// Request to stop. The wait ends immediately and the thread of execution then releases the pressed key
    /// </summary>
    /// <param name="reason">Stop reason, write log </param>
    public void Stop(string reason)
    {
        lock (_lock)
        {
            RequestStop(reason);
        }
    }

    /// <summary>
    /// Shortcut key trigger: start execution when not running; stop when the switching loop is triggered again during running
    /// </summary>
    private void OnTrigger()
    {
        lock (_lock)
        {
            if (_thread != null)
            {
                if (_mode == KeyMacroTriggerMode.Toggle)
                {
                    RequestStop("Press the shortcut key again");
                }

                // Ignore pressing again during a single execution; pressing and holding will not trigger again during the cycle.
                return;
            }

            if (!_isGameForeground())
            {
                return;
            }

            var document = GetDocument(_definition.Script);
            if (document.HasError)
            {
                var errors = document.Diagnostics.Where(d => d.IsError).Take(MaxLoggedErrors).Select(d => d.DisplayText);
                Logger.LogWarning("Key macro '{Name}' has {Count} errors, and the corresponding command has been skipped: {Errors}", _name, document.ErrorCount,
                    string.Join("；", errors));
            }

            if (document.Commands.Count == 0)
            {
                Logger.LogWarning("Key macro '{Name}' has no executable command", _name);
                return;
            }

            _cts = new CancellationTokenSource();
            _stopReason = null;
            var commands = document.Commands;
            var token = _cts.Token;
            _thread = new Thread(() => Run(commands, token))
            {
                IsBackground = true,
                Priority = ThreadPriority.AboveNormal,
                Name = $"KeyMacro-{_name}"
            };
            _thread.Start();
        }

        RunningChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Request stop while lock is held
    /// </summary>
    private void RequestStop(string reason)
    {
        if (_cts == null || _cts.IsCancellationRequested)
        {
            return;
        }

        _stopReason ??= reason;
        _cts.Cancel();
    }

    /// <summary>
    /// Record the reason for stopping (only record the first time)
    /// </summary>
    private void SetStopReason(string reason)
    {
        lock (_lock)
        {
            _stopReason ??= reason;
        }
    }

    /// <summary>
    /// Cache parsing results by script text
    /// </summary>
    private KeyMacroDocument GetDocument(string script)
    {
        if (!ReferenceEquals(script, _cachedScript) && script != _cachedScript)
        {
            _cachedDocument = KeyMacroParser.Parse(script, _parseOptions);
            _cachedScript = script;
        }

        return _cachedDocument;
    }

    /// <summary>
    /// Execution thread: execute it once or in a loop according to the trigger method, and release the pressed key at the end
    /// </summary>
    private void Run(IReadOnlyList<KeyMacroStep> commands, CancellationToken ct)
    {
        var executor = new KeyMacroExecutor(_getGameArea);
        var startTimestamp = Stopwatch.GetTimestamp();
        var foregroundChecked = false;
        var lastForegroundCheck = 0L;
        var lastForeground = true;
        Logger.LogInformation("Key macro '{Name}' starts execution", _name);

        // Stop conditions: Cancel, the game is not in the foreground, the shortcut key has been released while holding down the loop
        bool ShouldContinue()
        {
            if (ct.IsCancellationRequested)
            {
                return false;
            }

            var now = Stopwatch.GetTimestamp();
            if (!foregroundChecked || Stopwatch.GetElapsedTime(lastForegroundCheck, now).TotalMilliseconds >= ForegroundCacheMs)
            {
                lastForeground = _isGameForeground();
                lastForegroundCheck = now;
                foregroundChecked = true;
            }

            if (!lastForeground)
            {
                SetStopReason("The game is not in the foreground");
                return false;
            }

            if (_mode != KeyMacroTriggerMode.Hold)
            {
                return true;
            }

            if (!_keyHeld)
            {
                SetStopReason("Release the shortcut key");
                return false;
            }

            // Tip: KeyUp will not be delivered when the chat box is protected or when the game is cut out. You can directly check the physical status of the shortcut keys.
            if (_holdCheckKey is { } vk
                && Stopwatch.GetElapsedTime(startTimestamp, now).TotalMilliseconds >= HoldCheckGraceMs
                && (User32.GetAsyncKeyState((int)vk) & 0x8000) == 0)
            {
                _keyHeld = false;
                SetStopReason("Release the shortcut key");
                return false;
            }

            return true;
        }

        try
        {
            var running = true;
            while (running)
            {
                var roundStart = Stopwatch.GetTimestamp();
                foreach (var command in commands)
                {
                    if (!ShouldContinue() || !executor.Execute(command, ct, ShouldContinue))
                    {
                        running = false;
                        break;
                    }
                }

                if (!running || _mode == KeyMacroTriggerMode.Once)
                {
                    break;
                }

                var elapsed = (int)Stopwatch.GetElapsedTime(roundStart).TotalMilliseconds;
                if (elapsed < MinLoopIntervalMs && !PreciseDelay.Wait(MinLoopIntervalMs - elapsed, ct, ShouldContinue))
                {
                    break;
                }

                running = ShouldContinue();
            }
        }
        catch (Exception e)
        {
            SetStopReason("Execution error");
            Logger.LogError(e, "Key macro '{Name}' execution error: {Message}", _name, e.Message);
        }
        finally
        {
            executor.ReleaseAll(e => Logger.LogDebug(e, "Key macro '{Name}' failed to release the key", _name));
            PreciseDelay.ReleaseThreadTimer();

            string reason;
            lock (_lock)
            {
                reason = _stopReason ?? "Execution completed";
                _thread = null;
                _cts?.Dispose();
                _cts = null;
            }

            Logger.LogInformation("Key macro '{Name}' stops: {Reason}", _name, reason);
            RunningChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
