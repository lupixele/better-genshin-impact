using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.KeyMacro;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Model;
using BetterGenshinImpact.Service.Instance;
using BetterGenshinImpact.Service.Interface;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Vanara.PInvoke;

namespace BetterGenshinImpact.Service.KeyMacro;

/// <summary>
/// Hotkey host for key macros: Register hotkeys according to the macro directory and master switch, hold the Runner of each macro, and provide running status and registration errors to the interface.
/// Hotkey registration and deregistration are performed on the UI thread
/// </summary>
public sealed class KeyMacroHotkeyHost : IHostedService
{
    /// <summary>
    /// Rebuild registered anti-shake time after setting change
    /// </summary>
    private static readonly TimeSpan RefreshDelay = TimeSpan.FromMilliseconds(200);

    private readonly KeyMacroStore _store;

    /// <summary>
    /// Configuration root: read the main switch and application shortcut key configuration
    /// </summary>
    private readonly AllConfig _config;

    /// <summary>
    /// Running environment service, reading the current window when judging the game foreground
    /// </summary>
    private readonly GameRuntimeService _runtimeService;

    /// <summary>
    /// Stop signal: "Stop current script/independent task" hotkey, stop screenshotter, stop all key macros when the program exits
    /// </summary>
    private readonly TaskStopService _taskStopService;

    private readonly ILogger<KeyMacroHotkeyHost> _logger;

    /// <summary>
    /// The UI thread to which it belongs
    /// </summary>
    private readonly Dispatcher? _dispatcher = Application.Current?.Dispatcher;

    /// <summary>
    /// Guard <see cref="_entries"/>: The stop signal may come from other threads
    /// </summary>
    private readonly object _entriesLock = new();

    /// <summary>
    /// Registration status of each macro
    /// </summary>
    private readonly Dictionary<KeyMacroDefinition, Entry> _entries = [];

    /// <summary>
    /// Rebuild registered anti-shake timers
    /// </summary>
    private DispatcherTimer? _refreshTimer;

    /// <summary>
    /// Registered handle for the stop signal
    /// </summary>
    private IDisposable? _stopRegistration;

    /// <summary>
    /// Has it been initialized?
    /// </summary>
    private bool _initialized;

    /// <summary>
    /// Whether the interface has started to close and no hotkeys will be registered thereafter.
    /// </summary>
    private bool _shutdown;

    /// <summary>
    /// Registration status or running status changes, triggered on the UI thread
    /// </summary>
    public event EventHandler? StatusChanged;

    /// <summary>
    /// Whether the current instance responds to shortcut keys. Cloud Yuanshen web version instances do not register any hotkeys, and the rules are the same as application hotkeys.
    /// </summary>
    public bool IsHotkeyAvailable { get; } = !InstanceBootstrap.Current.Context.IsWebView;

    /// <summary>
    /// Create a hotkey host
    /// </summary>
    public KeyMacroHotkeyHost(KeyMacroStore store, IConfigService configService, GameRuntimeService runtimeService,
        TaskStopService taskStopService, ILogger<KeyMacroHotkeyHost> logger)
    {
        _store = store;
        _config = configService.Get();
        _runtimeService = runtimeService;
        _taskStopService = taskStopService;
        _logger = logger;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _dispatcher?.InvokeAsync(Initialize);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken)
    {
        StopAll("Program exits");
        return Task.CompletedTask;
    }

    /// <summary>
    /// Is the macro running?
    /// </summary>
    public bool IsRunning(KeyMacroDefinition definition)
    {
        lock (_entriesLock)
        {
            return _entries.TryGetValue(definition, out var entry) && entry.Runner?.IsRunning == true;
        }
    }

    /// <summary>
    /// Whether the macro shortcut key has been registered
    /// </summary>
    public bool IsRegistered(KeyMacroDefinition definition)
    {
        lock (_entriesLock)
        {
            return _entries.TryGetValue(definition, out var entry) && entry.Model != null;
        }
    }

    /// <summary>
    /// Reason for macro shortcut key registration failure, returns null if there is no error
    /// </summary>
    public string? GetError(KeyMacroDefinition definition)
    {
        lock (_entriesLock)
        {
            return _entries.TryGetValue(definition, out var entry) ? entry.Error : null;
        }
    }

    /// <summary>
    /// Stops all running key macros and can be called from any thread
    /// </summary>
    /// <param name="reason">Stop reason, write log </param>
    public void StopAll(string reason)
    {
        List<KeyMacroRunner> runners;
        lock (_entriesLock)
        {
            runners = _entries.Values.Select(e => e.Runner).OfType<KeyMacroRunner>().ToList();
        }

        foreach (var runner in runners)
        {
            runner.Stop(reason);
        }
    }

    /// <summary>
    /// Load macro catalogs, subscribe to changes, and register hotkeys on the UI thread
    /// </summary>
    private void Initialize()
    {
        if (_initialized || _dispatcher == null || _dispatcher.HasShutdownStarted)
        {
            return;
        }

        _initialized = true;
        _store.EnsureLoaded();
        _store.Macros.CollectionChanged += OnMacrosChanged;
        foreach (var definition in _store.Macros)
        {
            definition.PropertyChanged += OnDefinitionPropertyChanged;
        }

        _config.KeyMacroConfig.PropertyChanged += OnConfigPropertyChanged;
        _stopRegistration = _taskStopService.Register(reason => StopAll(reason switch
        {
            TaskStopReason.RuntimeStopped => "Screenshotter stops",
            TaskStopReason.ApplicationShutdown => "Program exits",
            _ => "Stop task"
        }));
        _dispatcher.ShutdownStarted += OnShutdownStarted;
        _refreshTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = RefreshDelay };
        _refreshTimer.Tick += (_, _) =>
        {
            _refreshTimer.Stop();
            Refresh();
        };
        Refresh();
    }

    /// <summary>
    /// Synchronize registration according to current settings: remove deleted macros and re-register macros with changed signatures
    /// </summary>
    private void Refresh()
    {
        if (_shutdown)
        {
            return;
        }

        var definitions = _store.Macros.ToList();
        lock (_entriesLock)
        {
            foreach (var stale in _entries.Keys.Except(definitions).ToList())
            {
                _entries[stale].Dispose("Macro deleted");
                _entries.Remove(stale);
            }

            foreach (var definition in definitions)
            {
                var signature = GetSignature(definition);
                if (_entries.TryGetValue(definition, out var existing))
                {
                    if (existing.Signature == signature)
                    {
                        continue;
                    }

                    existing.Dispose("Settings changed");
                }

                _entries[definition] = CreateEntry(definition, signature);
            }
        }

        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// A signature composed of settings that affect registrations, leaving existing registrations and running macros unchanged while the signature is unchanged
    /// </summary>
    private string GetSignature(KeyMacroDefinition definition)
    {
        return string.Join("|", _config.KeyMacroConfig.Enabled, definition.Name, definition.Enabled, definition.Hotkey,
            definition.EffectiveHotkeyType, definition.TriggerMode);
    }

    /// <summary>
    /// Create a Runner for a macro and register hotkeys. When conditions are not met, only the reason is recorded
    /// </summary>
    private Entry CreateEntry(KeyMacroDefinition definition, string signature)
    {
        var entry = new Entry(signature);
        if (!_config.KeyMacroConfig.Enabled || !definition.Enabled || string.IsNullOrEmpty(definition.Hotkey))
        {
            return entry;
        }

        if (!IsHotkeyAvailable)
        {
            entry.Error = "Yuanshen web version instance does not respond to shortcut keys";
            return entry;
        }

        HotKey hotKey;
        try
        {
            hotKey = HotKey.FromString(definition.Hotkey);
        }
        catch (ArgumentException)
        {
            entry.Error = "Invalid shortcut key format";
            return entry;
        }

        if (hotKey.IsEmpty)
        {
            return entry;
        }

        var type = definition.EffectiveHotkeyType;
        if (type == HotKeyTypeEnum.KeyboardMonitor && hotKey.Modifiers != ModifierKeys.None)
        {
            entry.Error = "Keyboard and mouse monitoring does not support key combinations";
            return entry;
        }

        if (type == HotKeyTypeEnum.GlobalRegister && hotKey.MouseButton != MouseButton.Left)
        {
            entry.Error = "Global hotkeys do not support side mouse buttons";
            return entry;
        }

        if (HotKeySettingModel.ConflictsWithHotKeyConfig(hotKey, type, _config.HotKeyConfig))
        {
            entry.Error = "It conflicts with the existing shortcut keys of the software. Please check the shortcut keys page.";
            return entry;
        }

        var runner = new KeyMacroRunner(definition, hotKey, IsGameForeground, GetGameArea);
        var configName = "KeyMacro/" + definition.Name;
        var model = type == HotKeyTypeEnum.GlobalRegister
            ? new HotKeySettingModel(definition.Name, configName, hotKey.ToString(), type.ToString(), (_, _) => runner.OnPressed())
            {
                SuppressRepeat = true
            }
            : new HotKeySettingModel(definition.Name, configName, hotKey.ToString(), type.ToString(), null,
                definition.TriggerMode == KeyMacroTriggerMode.Hold)
            {
                OnKeyDownAction = (_, _) => runner.OnKeyDown(),
                OnKeyUpAction = (_, _) => runner.OnKeyUp()
            };
        model.RegisterHotKey();
        if (model.HotKey.IsEmpty)
        {
            entry.Error = model.RegistrationError ?? "Shortcut key registration failed";
            model.UnRegisterHotKey();
            _logger.LogWarning("Shortcut key for key macro '{Name}' {Hotkey} Registration failed: {Error}", definition.Name, definition.Hotkey, entry.Error);
            return entry;
        }

        runner.RunningChanged += OnRunnerRunningChanged;
        entry.Model = model;
        entry.Runner = runner;
        return entry;
    }

    /// <summary>
    /// Whether the game is in the foreground: if there is a running environment, look at its window; if not, judge by the name of the foreground process
    /// </summary>
    private bool IsGameForeground()
    {
        return SystemControl.IsGameForeground(_runtimeService.Current?.Window);
    }

    /// <summary>
    /// The area of ​​the game screen on the screen for absolute coordinate command conversion: use its screenshot area when there is a running environment (same as GameRegion1080PPosMove);
    /// When the screenshot is not started, the game screen area of ​​the foreground window is used. Before executing each command, it is confirmed that the foreground window is the game.
    /// </summary>
    private RECT? GetGameArea()
    {
        if (_runtimeService.Current is { } runtime)
        {
            return runtime.SystemInfo.CaptureAreaRect;
        }

        var handle = SystemControl.GetForegroundWindowHandle();
        return handle == 0 ? null : SystemControl.GetCaptureRect(handle);
    }

    /// <summary>
    /// Planning a post-shake reconstruction
    /// </summary>
    private void ScheduleRefresh()
    {
        if (_refreshTimer == null || _shutdown)
        {
            return;
        }

        _refreshTimer.Stop();
        _refreshTimer.Start();
    }

    /// <summary>
    /// Macro list changes: subscribe to newly added macros and unsubscribe to removed macros
    /// </summary>
    private void OnMacrosChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (var removed in e.OldItems?.OfType<KeyMacroDefinition>() ?? [])
        {
            removed.PropertyChanged -= OnDefinitionPropertyChanged;
        }

        foreach (var added in e.NewItems?.OfType<KeyMacroDefinition>() ?? [])
        {
            added.PropertyChanged -= OnDefinitionPropertyChanged;
            added.PropertyChanged += OnDefinitionPropertyChanged;
        }

        ScheduleRefresh();
    }

    /// <summary>
    /// Macro settings change. Script changes do not require re-registration, the Runner reads the latest script at each start
    /// </summary>
    private void OnDefinitionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(KeyMacroDefinition.Script))
        {
            ScheduleRefresh();
        }
    }

    /// <summary>
    /// master switch change
    /// </summary>
    private void OnConfigPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(KeyMacroConfig.Enabled))
        {
            ScheduleRefresh();
        }
    }

    /// <summary>
    /// Runner's running status changes, switch to UI thread notification interface
    /// </summary>
    private void OnRunnerRunningChanged(object? sender, EventArgs e)
    {
        _dispatcher?.BeginInvoke(() => StatusChanged?.Invoke(this, EventArgs.Empty));
    }

    /// <summary>
    /// The interface begins to close: stop all macros and log out the hotkey in the thread to which it belongs.
    /// </summary>
    private void OnShutdownStarted(object? sender, EventArgs e)
    {
        _shutdown = true;
        _refreshTimer?.Stop();
        _stopRegistration?.Dispose();
        lock (_entriesLock)
        {
            foreach (var entry in _entries.Values)
            {
                entry.Dispose("Program exits");
            }

            _entries.Clear();
        }

        _store.Flush();
    }

    /// <summary>
    /// The registration status of a macro
    /// </summary>
    private sealed class Entry(string signature)
    {
        /// <summary>
        /// Set signature on creation
        /// </summary>
        public string Signature { get; } = signature;

        /// <summary>
        /// Registered hotkey, null if not registered
        /// </summary>
        public HotKeySettingModel? Model { get; set; }

        /// <summary>
        /// Runner of the macro, null if not registered
        /// </summary>
        public KeyMacroRunner? Runner { get; set; }

        /// <summary>
        /// Reason for not registering, null if there is no error
        /// </summary>
        public string? Error { get; set; }

        /// <summary>
        /// Stop running macros and log out hotkeys
        /// </summary>
        public void Dispose(string reason)
        {
            Runner?.Stop(reason);
            Model?.UnRegisterHotKey();
            Model = null;
        }
    }
}
