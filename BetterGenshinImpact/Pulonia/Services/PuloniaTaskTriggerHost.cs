using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Model;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Service.Instance;
using BetterGenshinImpact.Service.Interface;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// The Pulonia trigger entry that each instance runs: the command line <c>--pulonia-run</c> (including the parameters forwarded from the secondary startup) is submitted to the queue of this instance;
/// Each instance check execution instance contains the scheduled trigger of this instance (the cursor is stored in the state.json of this instance). The two plan hotkeys are only registered in the main instance.
/// </summary>
public sealed class PuloniaTaskTriggerHost(PuloniaTaskStore store, IPuloniaTaskService tasks,
    InstanceService instances,
    ILogger<PuloniaTaskTriggerHost> logger, TimeProvider clock, IConfigService? configService = null) : BackgroundService
{
    /// <summary>Check the plan file modification mark and retry the cycle of failed hotkey registration. </summary>
    private static readonly TimeSpan PlanPollInterval = TimeSpan.FromSeconds(30);
    /// <summary>The unified hotkey model owned by the UI thread reuses the application's global registration, keyboard and mouse monitoring, and chat blocking. </summary>
    private readonly List<HotKeySettingModel> _hotkeys = [];
    /// <summary>Configuration version of the registered hotkey. </summary>
    private string _hotkeyRevision = "";
    /// <summary>Hotkey conflict or registration error. </summary>
    private string _hotkeyError = "";
    /// <summary>
    /// Scheduling life cycle: Cancel when the host stops or the interface starts to close. This is the only shutdown guard that does not dispatch, register hotkeys, or submit hotkey requests when canceled.
    /// Not released: The interface closing callback may be released later than the host and still needs to be safely canceled.
    /// </summary>
    private readonly CancellationTokenSource _lifetime = new();
    /// <summary>The owning UI Dispatcher captured on startup; the shutdown callback can no longer access Application.Current which may have become null. </summary>
    private readonly Dispatcher? _dispatcher = Application.Current?.Dispatcher;
    /// <summary>The last trigger feedback that can be read by the interface, without exposing the service internal cursor. </summary>
    public IReadOnlyList<PuloniaTaskTriggerStatus> Statuses { get; private set; } = [];
    /// <summary>Scheduling and platform portal visibility status. </summary>
    public string Status { get; private set; } = "The scheduler has not been started yet.";
    /// <summary>Notification of platform status or cursor changes; subscribers are responsible for switching UI threads. </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Each instance is scheduled: check that the execution instance contains the timing trigger of this instance (if the execution instance is empty, it will only be processed by the main instance), and the cursor exists in the state.json of this instance;
    /// Schedule hotkeys are only registered on the master instance (Design Master 6.4.3). When the read fails, stop this automatic action instead of continuing to use the expired configuration.
    /// </summary>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Sub-instances do not register scheduled hot keys: the same key combination can only be globally registered by one process, and keyboard and mouse monitoring will also respond repeatedly in each process.
        var registersHotkeys = instances.Context.IsRoot;
        var dispatcher = _dispatcher;
        if (dispatcher is null)
        {
            Status = "The interface is closing and automatic triggering is not started.";
            return;
        }
        // The shutdown guard is only hooked here: when the interface starts to close, ShutdownStarted releases the hotkey in the corresponding thread and cancels the life cycle.
        // Mount first and then check to avoid missing callbacks due to shutdown started before mounting.
        dispatcher.ShutdownStarted += OnDispatcherShutdown;
        if (dispatcher.HasShutdownStarted)
        {
            _lifetime.Cancel();
            Status = "The interface is closing and automatic triggering is not started.";
            return;
        }
        using var stopping = stoppingToken.Register(_lifetime.Cancel);
        var token = _lifetime.Token;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), clock);
        IReadOnlyList<PuloniaTaskPlan> plans = [];
        // Plans that are damaged or skipped in this file read: Scheduling checks retain their cursors, and the status bar prompts the user to repair them.
        IReadOnlyList<string> unreadablePlanIds = [];
        var planLoadError = "";
        var version = -1L;
        var planStamp = "";
        var lastPoll = DateTimeOffset.MinValue;
        try
        {
            do
            {
                try
                {
                    var now = clock.GetUtcNow();
                    var reload = version != store.PlanChangeVersion;
                    if (!reload && now - lastPoll >= PlanPollInterval)
                    {
                        // The plan saved by the sub-instance does not change the version number of the process: the plan file modification marks are compared regularly, and changes are only re-read.
                        lastPoll = now;
                        // The last time a planned file failed to be read (it may have been temporarily monopolized by another program), retry according to this cycle without waiting for the file to be modified again.
                        reload = store.GetPlanFilesStamp() != planStamp || planLoadError.Length > 0;
                        // The registration conflict may have been resolved by the user on the shortcut key page. If the hotkey registration fails, try again with this cycle.
                        if (!reload && _hotkeyError.Length > 0 && registersHotkeys)
                            await RefreshHotkeysAsync(dispatcher, plans, token).ConfigureAwait(false);
                    }
                    if (reload)
                    {
                        // The version and modification marks are captured first. New saves during file reading are loaded again in the next round and cannot be mistakenly marked as read.
                        version = store.PlanChangeVersion;
                        planStamp = store.GetPlanFilesStamp();
                        // A bad plan only skips itself, and the rest of the plan is scheduled as usual; after repair, it will be read again in the next check cycle at the latest.
                        var listed = await store.ListPlansWithFailuresAsync(token).ConfigureAwait(false);
                        plans = listed.Items;
                        unreadablePlanIds = listed.Failures.Select(item => item.Id).OfType<string>().ToArray();
                        var loadError = listed.Failures.Count == 0
                            ? ""
                            : $"{listed.Failures.Count} schedule files could not be read and their triggers were skipped:" + string.Join("；", listed.Failures);
                        // During periodic retries, logs will only be recorded after the failed content changes to avoid repeatedly refreshing the screen with the same bad file.
                        if (loadError != planLoadError)
                            foreach (var failure in listed.Failures)
                                logger.LogWarning("Pulonia scheduling skips unreadable plan file {Path}: {Message}", failure.Path, failure.Message);
                        planLoadError = loadError;
                        lastPoll = now;
                        if (registersHotkeys)
                            await RefreshHotkeysAsync(dispatcher, plans, token).ConfigureAwait(false);
                    }
                    // The task service only processes the scheduled triggers that this instance is responsible for.
                    await tasks.CheckTriggersAsync(plans, unreadablePlanIds, token).ConfigureAwait(false);
                    Statuses = tasks.GetTriggerStatuses();
                    Status = (registersHotkeys
                                 ? "This instance is scheduled to run: Check the timing that this instance is responsible for, and register the scheduled hotkey (only effective when the program is running)."
                                 : "This instance is scheduled to run: Check that the execution instance contains the timing of this instance; the scheduled hotkey only takes effect in the main instance.")
                             + planLoadError + _hotkeyError;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Status = "Scheduling check failed and automatic triggering did not continue:" + ex.Message;
                    logger.LogError(ex, "Pulonia scheduling check failed");
                    // Re-reading files in the next round cannot be triggered by the cache before the file reading failed.
                    version = -1;
                }
                Changed?.Invoke(this, EventArgs.Empty);
            } while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // The host stops or the interface is closed; the hotkey is released by ShutdownStarted in the owning thread and is not queued to the Dispatcher that may have exited.
        }
    }

    /// <summary>Release NativeWindow before the message thread stops to prevent the host from closing the STA waiting for exit. </summary>
    private void OnDispatcherShutdown(object? sender, EventArgs e) => ReleaseHotkeys();

    /// <summary>
    /// Stop scheduling in the corresponding UI thread and release the global hotkey and shared keyboard and mouse listening registration; it can be called repeatedly.
    /// The hotkey registration callback is in the UI thread, and the registration will not be re-registered after cancellation.
    /// </summary>
    private void ReleaseHotkeys()
    {
        try { _lifetime.Cancel(); }
        finally
        {
            if (_dispatcher is { } dispatcher)
                dispatcher.ShutdownStarted -= OnDispatcherShutdown;
            foreach (var hook in _hotkeys)
            {
                try { hook.UnRegisterHotKey(); }
                catch (Exception ex) { logger.LogError(ex, "Failed to release hotkey when Pulonia is closed"); }
            }
            _hotkeys.Clear();
        }
    }

    /// <summary>Re-register only when the configuration version changes; conflicts are visible and existing shortcut keys of the application are not secretly replaced. </summary>
    private async Task RefreshHotkeysAsync(Dispatcher dispatcher, IReadOnlyList<PuloniaTaskPlan> plans, CancellationToken ct)
    {
        var bindings = plans.SelectMany(plan => plan.Triggers.Where(item => item.Enabled
            && item.Kind == PuloniaTaskTriggerKind.Hotkey).Select(trigger => (plan, trigger))).ToArray();
        var revision = string.Join("|", bindings.Select(item
            => item.plan.Id + "/" + item.trigger.Id + "/" + item.trigger.ActivatedAtUtc.UtcTicks));
        // Registration conflicts may have been resolved by the user on the Shortcuts page, and failed configurations are allowed to be retried during periodic checks.
        if (revision == _hotkeyRevision && _hotkeyError.Length == 0) return;
        await dispatcher.InvokeAsync(() =>
        {
            // On UI thread with ShutdownStarted callback: no longer rebuilds registration when shutdown has started.
            if (_lifetime.IsCancellationRequested)
                return;
            foreach (var hook in _hotkeys) hook.UnRegisterHotKey();
            _hotkeys.Clear();
            _hotkeyError = "";
            foreach (var (plan, trigger) in bindings)
            {
                HotKeySettingModel? hotkeyModel = null;
                try
                {
                    // Plan verification does not check key combinations, and the hotkey portal itself confirms that the key combinations are available before registration.
                    PuloniaTaskHotkeyValidator.Validate(trigger);
                    if (HasApplicationHotkeyConflict(trigger))
                        throw new InvalidOperationException("It conflicts with the existing shortcut keys of the software. Please choose another key.");
                    // No new hooks are installed by yourself; the listening mode takes effect with the start and stop of the existing MouseKeyMonitor and the game foreground rules.
                    hotkeyModel = new HotKeySettingModel(trigger.DisplayText, "Pulonia/" + plan.Id + "/" + trigger.Id,
                        trigger.Hotkey, trigger.HotkeyType.ToString(), (_, _) =>
                        {
                            if (!_lifetime.IsCancellationRequested)
                                _ = FireHotkeySafelyAsync(plan.Id, trigger.Id);
                        }) { SuppressRepeat = true };
                    hotkeyModel.RegisterHotKey();
                    if (hotkeyModel.HotKey.IsEmpty)
                        throw new InvalidOperationException(hotkeyModel.RegistrationError ?? "Shortcut key registration failed.");
                    _hotkeys.Add(hotkeyModel);
                }
                catch (Exception ex)
                {
                    hotkeyModel?.UnRegisterHotKey();
                    _hotkeyError += $"Hotkey '{trigger.DisplayText}' registration failed (possible conflict): {ex.Message}";
                }
            }
            _hotkeyRevision = revision;
        }, DispatcherPriority.Normal, ct);
    }

    /// <summary>
    /// Existing software configurations take priority; even if the shortcut key page has not been initialized, plans cannot be allowed to preemptively occupy functions such as the stop key.
    /// Application hotkeys are registered when constructed by HotKeyPageViewModel, which only occurs when the home page or shortcut key page is created; command line PuloniaRun startup only opens the history page.
    /// At this time, the scheduled hotkeys will be registered first. The first-come-first-served basis for the shared registry will cause subsequent application hotkey registrations to fail, so here is a pre-check according to the configuration.
    /// </summary>
    private bool HasApplicationHotkeyConflict(PuloniaTaskTrigger trigger)
    {
        var config = configService?.Get().HotKeyConfig;
        if (config is null) return false;
        // Precheck rules are shared with key macros, see HotKeySettingModel.ConflictsWithHotKeyConfig.
        return HotKeySettingModel.ConflictsWithHotKeyConfig(HotKey.FromString(trigger.Hotkey), trigger.HotkeyType, config);
    }

    /// <summary>Observe hotkey asynchronous exceptions to avoid async void exceptions passing through the system message loop. </summary>
    private async Task FireHotkeySafelyAsync(string planId, string triggerId)
    {
        try { await tasks.FireHotkeyAsync(planId, triggerId, _lifetime.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception ex) { logger.LogError(ex, "Pulonia hotkey trigger failed"); Status = "Hotkey triggering failed:" + ex.Message; }
    }

    /// <summary>
    /// The command line and single-instance IPC share the same entrance, without going through the old task page or automatically starting the game screenshot.
    /// All instances process: <c>--pulonia-run</c> is submitted to the queue of this instance and executed in this instance without going through IPC.
    /// </summary>
    public async Task HandleActivationAsync(CommandLineOptions options)
    {
        try
        {
            if (options.Action == CommandLineAction.PuloniaRun && options.PuloniaPlanId is { } planId)
                await tasks.EnqueueAsync(new PuloniaTaskRequest { PlanId = planId, Source = "cli" }, _lifetime.Token).ConfigureAwait(false);
        }
        catch (Exception ex) { logger.LogError(ex, "Pulonia startup portal failed"); Status = "Start request failed:" + ex.Message; Changed?.Invoke(this, EventArgs.Empty); }
    }
}
