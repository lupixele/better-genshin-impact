using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using BetterGenshinImpact.Model;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.View.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>
/// A planned schedule and shortcut trigger configuration: list, independent draft, enable switch and run feedback.
/// The "Trigger Mode" tab of the task schedule page shares this view model with the one-stop trigger setting window, and the edited session is saved and written to the same document.
/// </summary>
public partial class PuloniaPlanTriggersViewModel : ObservableObject, IDisposable
{
    /// <summary>Responsible for saving the editing session of the planning document. </summary>
    private readonly PuloniaPlanEditingSession _session;
    /// <summary> Provides the only scheduling host for runtime status; can be empty in tests. </summary>
    private readonly PuloniaTaskTriggerHost? _triggerHost;
    /// <summary> can be selected as the instance of the execution instance, online judgment and trigger cursor of other instances (Overall Design 9.5). </summary>
    private readonly PuloniaTriggerInstanceCatalog _instances;
    /// <summary>Refresh interval of other instance status: Online judgment requires opening the online mark file briefly and not reading it with the scheduling notification every second. </summary>
    private static readonly TimeSpan OtherInstancesRefreshInterval = TimeSpan.FromSeconds(10);
    /// <summary>Other instance status last read: instance key → whether online and cursor. </summary>
    private IReadOnlyDictionary<string, (bool Online, IReadOnlyList<PuloniaTaskTriggerState> Cursors)> _otherInstances =
        new Dictionary<string, (bool, IReadOnlyList<PuloniaTaskTriggerState>)>();
    /// <summary>The last time the status of other instances was read; empty means it has not been read yet. </summary>
    private DateTimeOffset? _otherInstancesReadAt;
    /// <summary>Whether other instance status is being read. </summary>
    private bool _isReadingOtherInstances;
    /// <summary>The last configuration version shown in the list, tree editing does not overwrite unsaved trigger drafts. </summary>
    private string _triggerListRevision = "";
    /// <summary>Only the list is refreshed during card switch saving, and other unsaved fields in the editor are retained. </summary>
    private bool _preserveTriggerDraft;
    /// <summary>The currently edited plan; rebuilds the list after switching and discards the draft of the old plan. </summary>
    [ObservableProperty] private PuloniaTaskPlanDocumentViewModel? _document;
    /// <summary>List of currently scheduled triggers. </summary>
    public ObservableCollection<PuloniaTaskTriggerItemViewModel> Triggers { get; } = [];
    /// <summary>The selected saved trigger does not have a corresponding list item in the new draft. </summary>
    [ObservableProperty] private PuloniaTaskTriggerItemViewModel? _selectedTrigger;
    /// <summary>Currently editable independent draft. </summary>
    [ObservableProperty] private PuloniaTaskTriggerEditorViewModel? _triggerEditor;
    /// <summary>In-program scheduling, hotkey registration and error feedback. </summary>
    [ObservableProperty] private string _triggerStatus = "Timing and shortcut keys only take effect when BGI is running.";
    /// <summary>Last saved, enabled or deleted result. </summary>
    [ObservableProperty] private string _message = "";
    /// <summary>The trigger configuration is being saved, and the trigger interface is disabled during the process. </summary>
    [ObservableProperty] private bool _isBusy;

    /// <summary>Establish a trigger configuration view model, subscribe to document changes and schedule host feedback. </summary>
    /// <param name="session">Edit session. </param>
    /// <param name="triggerHost">Scheduling host; when empty, only the configuration will be displayed. </param>
    /// <param name="instances">Instance directory; when empty, only the instances in the main instance, desktop clone, and Pulonia instance directory are listed, and the cursors of other instances are not displayed. </param>
    public PuloniaPlanTriggersViewModel(PuloniaPlanEditingSession session, PuloniaTaskTriggerHost? triggerHost,
        PuloniaTriggerInstanceCatalog? instances = null)
    {
        _session = session;
        _triggerHost = triggerHost;
        _instances = instances ?? new PuloniaTriggerInstanceCatalog(session.Store, session.AccountService);
        _session.DocumentChanged += OnDocumentContentOrStateChanged;
        if (_triggerHost is not null) _triggerHost.Changed += OnTriggerHostChanged;
    }

    /// <summary>Rebuild the list after switching plans. </summary>
    partial void OnDocumentChanged(PuloniaTaskPlanDocumentViewModel? value)
    {
        Message = "";
        Refresh(force: true);
    }

    /// <summary>Refresh the list after the current plan is edited, canceled or saved; only rebuild when a configuration change is triggered. </summary>
    private void OnDocumentContentOrStateChanged(object? sender, EventArgs e)
    {
        if (ReferenceEquals(sender, Document))
            Refresh();
    }

    /// <summary>Refresh the list after switching plans or canceling trigger configuration, retaining the still existing selections. </summary>
    /// When <param name="force"> is true, unconditionally rebuild and abandon the draft. </param>
    private void Refresh(bool force = false)
    {
        var document = Document;
        var revision = document is null ? "" : document.Id + "/"
            + string.Join("|", document.Plan.Triggers.Select(trigger
                => trigger.Id + ":" + trigger.ActivatedAtUtc.UtcTicks));
        if (!force && revision == _triggerListRevision)
        {
            UpdateTriggerStatus();
            return;
        }
        _triggerListRevision = revision;
        var id = force ? null : SelectedTrigger?.Trigger.Id;
        var draft = !force && _preserveTriggerDraft ? TriggerEditor : null;
        SelectedTrigger = null;
        TriggerEditor = null;
        Triggers.Clear();
        if (document is not null)
            foreach (var trigger in document.Plan.Triggers) Triggers.Add(new PuloniaTaskTriggerItemViewModel(trigger));
        SelectedTrigger = Triggers.FirstOrDefault(item => item.Trigger.Id == id)
            ?? (draft is not null ? null : Triggers.FirstOrDefault());
        if (draft is not null)
        {
            if (SelectedTrigger is not null) draft.SynchronizeEnabled(SelectedTrigger.Trigger);
            TriggerEditor = draft;
        }
        UpdateTriggerStatus();
    }

    /// <summary>Select from the list to create a draft, and automatically save the document without directly writing back. </summary>
    partial void OnSelectedTriggerChanged(PuloniaTaskTriggerItemViewModel? value)
        => TriggerEditor = value is not null && Document is not null ? CreateEditor(value.Trigger, Document.Plan) : null;

    /// <summary>Create a trigger draft, and the execution instance option lists all known instances (including saved execution instances). </summary>
    /// <param name="trigger">Trigger to edit</param>
    /// <param name="plan">The trigger belongs to the plan</param>
    private PuloniaTaskTriggerEditorViewModel CreateEditor(PuloniaTaskTrigger trigger, PuloniaTaskPlan plan)
        => new(trigger, plan, _instances.ListInstances(trigger.Instances));

    /// <summary>Incorporate the latest platform status and currently scheduled trigger feedback in the UI thread. </summary>
    private void UpdateTriggerStatus()
    {
        TriggerStatus = _triggerHost?.Status ?? "The scheduling service is unavailable, and timing and shortcut keys will not be executed for the time being.";
        var local = _instances.CurrentInstanceKey;
        foreach (var item in Triggers)
        {
            var trigger = item.Trigger;
            // The part that this instance is responsible for: the timing that this instance is responsible for, or the hotkeys on the main instance
            var handledHere = trigger.IsScheduledOn(local)
                              || trigger.Kind == PuloniaTaskTriggerKind.Hotkey && local == PuloniaInstanceKey.Primary;
            item.Update(_triggerHost?.Statuses.FirstOrDefault(status => status.PlanId == Document?.Id && status.TriggerId == trigger.Id),
                handledHere, DescribeOtherInstances(trigger, local));
            if (Document?.LastSaveError is { } error)
                item.RuntimeText = "The configuration has not been saved and will still be executed according to the last saved settings:" + error;
        }
        // The online status and cursor of other instances are read at longer intervals.
        if (_otherInstancesReadAt is not { } readAt || DateTimeOffset.UtcNow - readAt >= OtherInstancesRefreshInterval)
            _ = RefreshOtherInstancesAsync();
    }

    /// <summary>
    /// Status lines of other execution instances (Overall Design 9.5): For example, "Yun Yuanshen · Trumpet a: online, processed until 04:30" "Yun Yuanshen · Trumpet b: not running";
    /// The cursor will move forward during submission, merge and omission. Whether the operation is actually submitted depends on the execution record.
    /// </summary>
    /// <param name="trigger">Timed trigger</param>
    /// <param name="local">The instance key of this instance</param>
    private IReadOnlyList<string> DescribeOtherInstances(PuloniaTaskTrigger trigger, string local)
    {
        if (trigger.Kind != PuloniaTaskTriggerKind.Schedule || Document is not { } document)
            return [];
        var keys = trigger.Instances.Count == 0 ? [PuloniaInstanceKey.Primary] : trigger.Instances;
        var lines = new List<string>();
        foreach (var key in keys.Where(key => key != local))
        {
            var name = PuloniaInstanceKey.Describe(key);
            if (!_instances.Exists(key))
            {
                lines.Add(name + ": The execution instance does not exist, and no instance will check this timing.");
                continue;
            }
            if (!_otherInstances.TryGetValue(key, out var info))
            {
                lines.Add(name + ": Reading status...");
                continue;
            }
            var cursor = info.Cursors.FirstOrDefault(item => item.PlanId == document.Id && item.TriggerId == trigger.Id
                                                             && item.TriggerActivatedAtUtc == trigger.ActivatedAtUtc);
            var processed = cursor?.LastOccurrenceUtc is { } last
                ? "Processed" + last.ToOffset(PuloniaTaskSchedule.GetUtcOffset(trigger.ServerTimeZone)).ToString("MM-dd HH:mm")
                : "not processed yet";
            lines.Add(info.Online ? $"{name}: Online, {processed}" : $"{name}: Not running ({processed}, processed according to supplementary triggering rules after startup)");
        }
        return lines;
    }

    /// <summary>Read the online status and trigger cursor of other instances, and refresh the list on the UI thread after completion; no repeated initiations are made during reading. </summary>
    private async Task RefreshOtherInstancesAsync()
    {
        if (_isReadingOtherInstances)
            return;
        _isReadingOtherInstances = true;
        _otherInstancesReadAt = DateTimeOffset.UtcNow;
        try
        {
            var keys = Triggers.SelectMany(item => item.Trigger.Instances.Count == 0
                    ? [PuloniaInstanceKey.Primary]
                    : item.Trigger.Instances)
                .Where(key => key != _instances.CurrentInstanceKey).Distinct(StringComparer.Ordinal).ToArray();
            if (keys.Length == 0)
                return;
            var cursors = await _instances.ListOtherCursorsAsync();
            var infos = await Task.Run(() => keys.ToDictionary(key => key,
                key => (_instances.IsOnline(key), cursors.GetValueOrDefault(key) ?? []), StringComparer.Ordinal));
            _otherInstances = infos;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            System.Diagnostics.Debug.WriteLine(ex);
        }
        finally
        {
            _isReadingOtherInstances = false;
        }
        UpdateTriggerStatus();
    }

    /// <summary>Background notifications only schedule UI work and do not modify observable collections from the timer thread. </summary>
    private void OnTriggerHostChanged(object? sender, EventArgs e)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.HasShutdownStarted)
            dispatcher.BeginInvoke(new Action(UpdateTriggerStatus));
    }

    /// <summary>
    /// Added a daily 4 o'clock scheduled draft that is turned off by default; when the plan specifies an account, Cron's server time zone defaults to the account's server (Coordinated Design 6.4.2), otherwise it is UTC+8.
    /// </summary>
    [RelayCommand]
    private async Task AddScheduleTriggerAsync()
    {
        if (Document is not { } document) return;
        var trigger = new PuloniaTaskTrigger();
        if (document.Plan.AccountId is { } accountId)
        {
            try
            {
                if ((await _instances.Accounts.LoadAccountsAsync()).Accounts.FirstOrDefault(account => account.Id == accountId) is { } account)
                    trigger.ServerTimeZone = account.ServerTimeZone;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // When the account directory cannot be read, the default time zone will be used, and the user can modify it in the editing area.
                System.Diagnostics.Debug.WriteLine(ex);
            }
        }
        if (!ReferenceEquals(Document, document)) return;
        SelectedTrigger = null;
        TriggerEditor = CreateEditor(trigger, document.Plan);
    }

    /// <summary>Added a new shortcut key draft that is turned off by default, using the keyboard and mouse listening mode and F8 recommended by the software by default; it can be switched to a global hotkey in the editing area. </summary>
    [RelayCommand]
    private void AddHotkeyTrigger()
    {
        if (Document is null) return;
        SelectedTrigger = null;
        TriggerEditor = CreateEditor(new PuloniaTaskTrigger
        { Kind = PuloniaTaskTriggerKind.Hotkey, HotkeyType = HotKeyTypeEnum.KeyboardMonitor, Hotkey = "F8" }, Document.Plan);
    }

    /// <summary>The card switch can independently modify the enabled status and save it immediately, without submitting the unsaved configuration fields on the right. </summary>
    /// <param name="item">Toggled trigger card. </param>
    [RelayCommand]
    private async Task ToggleTriggerEnabledAsync(PuloniaTaskTriggerItemViewModel? item)
    {
        var document = Document;
        if (document is null || item is null || IsBusy || _session.IsBusy || !Triggers.Contains(item))
        {
            item?.RefreshEnabledBinding();
            return;
        }
        IsBusy = true;
        try
        {
            var saved = document.Plan.Triggers.FirstOrDefault(trigger => trigger.Id == item.Trigger.Id);
            if (saved is null) return;
            var trigger = saved.Clone();
            trigger.Enabled = !saved.Enabled;
            trigger.ActivatedAtUtc = DateTimeOffset.UtcNow;
            if (trigger.Enabled && trigger.BusyPolicy == PuloniaTaskBusyPolicy.StopCurrent)
            {
                var answer = await ThemedMessageBox.ShowAsync("This trigger stops the current task and executes a new request after cleanup is complete. Confirm to enable?",
                    "Stop current task strategy", MessageBoxButton.YesNo, ThemedMessageBox.MessageBoxIcon.Warning, MessageBoxResult.No);
                if (answer != MessageBoxResult.Yes) return;
            }
            // Candidates are built using saved fields; even if the current edit draft is invalid, it will not be brought into the plan by the switch operation.
            var candidate = PuloniaTaskJson.ClonePlan(document.Plan);
            candidate.Triggers[candidate.Triggers.FindIndex(value => value.Id == trigger.Id)] = trigger;
            PuloniaTaskValidator.ValidatePlan(candidate);
            _preserveTriggerDraft = true;
            document.ApplyMutation(() =>
                document.Plan.Triggers[document.Plan.Triggers.FindIndex(value => value.Id == trigger.Id)] = trigger,
                document.SelectedNode);
            if (await _session.SaveDocumentAsync(document))
                Message = $"Trigger '{trigger.DisplayText}' is now {(trigger.Enabled ? "enabled" : "disabled")}. Unsaved changes on the right are kept.";
            Refresh();
        }
        catch (Exception ex) { await ThemedMessageBox.ErrorAsync(ex.Message, "Unable to toggle trigger state"); }
        finally
        {
            _preserveTriggerDraft = false;
            item.RefreshEnabledBinding();
            IsBusy = false;
        }
    }

    /// <summary>Verify the draft, include the undo and save it immediately; only after the save is successful, the scheduling host will read the new configuration. </summary>
    [RelayCommand]
    private async Task SaveTriggerAsync()
    {
        var document = Document;
        var editor = TriggerEditor;
        if (document is null || editor is null || IsBusy || _session.IsBusy || !editor.IsValid) return;
        try
        {
            var trigger = editor.CreateTrigger();
            if (trigger.BusyPolicy == PuloniaTaskBusyPolicy.StopCurrent && trigger.Enabled)
            {
                var answer = await ThemedMessageBox.ShowAsync("When this trigger is reached, the current task will be stopped and a new request will be executed after cleanup is completed. Are you sure you want to enable this policy?",
                    "Stop current task strategy", MessageBoxButton.YesNo, ThemedMessageBox.MessageBoxIcon.Warning, MessageBoxResult.No);
                if (answer != MessageBoxResult.Yes) return;
            }
            // Execute account check of the instance (Coordinated Design 4.5, 9.5): If there is a problem, explain it and the user can insist on saving.
            if (await FindInstanceAccountProblemsAsync(document.Plan, trigger) is { Count: > 0 } problems)
            {
                var answer = await ThemedMessageBox.ShowAsync("The following situations are found before saving, and the relevant operations may be pending: \n\n"
                        + string.Join("\n", problems.Select(problem => "• " + problem))
                        + "\n\n Still saved? You can first modify the current accounts of these instances in the title bar or account page.",
                    "Check execution instance", MessageBoxButton.YesNo, ThemedMessageBox.MessageBoxIcon.Warning, MessageBoxResult.No);
                if (answer != MessageBoxResult.Yes) return;
            }
            IsBusy = true;
            // Verify the entire candidate plan first to avoid loading invalid drafts into the document after the target is deleted by the tree editor.
            var candidate = PuloniaTaskJson.ClonePlan(document.Plan);
            candidate.Triggers.RemoveAll(item => item.Id == trigger.Id);
            candidate.Triggers.Add(trigger);
            PuloniaTaskValidator.ValidatePlan(candidate);
            document.ApplyMutation(() =>
            {
                document.Plan.Triggers.RemoveAll(item => item.Id == trigger.Id);
                document.Plan.Triggers.Add(trigger);
            }, document.SelectedNode);
            if (await _session.SaveDocumentAsync(document))
            {
                Refresh();
                SelectedTrigger = Triggers.FirstOrDefault(item => item.Trigger.Id == trigger.Id);
                Message = trigger.Enabled ? "The trigger is saved and will take effect later." : "The trigger is saved; enable it using the switch on the list card.";
            }
        }
        catch (Exception ex) { await ThemedMessageBox.ErrorAsync(ex.Message, "Invalid trigger configuration"); }
        finally { IsBusy = false; }
    }

    /// <summary>
    /// Check the current account of the execution instance before saving the timed trigger: multiple execution instances are selected and their current accounts are the same; the plan specifies the account and the execution instance is Yuanyuanshen,
    /// The current account of the instance is not this account (Yun Yuanshen instances cannot switch accounts). Do not prevent saving when it cannot be read.
    /// </summary>
    /// <param name="plan">The trigger belongs to the plan</param>
    /// <param name="trigger">Trigger to save</param>
    /// <returns>Problem description; empty if not available</returns>
    private async Task<IReadOnlyList<string>> FindInstanceAccountProblemsAsync(PuloniaTaskPlan plan, PuloniaTaskTrigger trigger)
    {
        if (trigger.Kind != PuloniaTaskTriggerKind.Schedule)
            return [];
        var keys = trigger.Instances.Count == 0 ? [PuloniaInstanceKey.Primary] : trigger.Instances;
        try
        {
            var accounts = (await _instances.Accounts.LoadAccountsAsync()).Accounts;
            string Name(string? id) => accounts.FirstOrDefault(account => account.Id == id)?.Name ?? "Undetermined";
            var currents = new List<(string Key, string? AccountId)>();
            foreach (var key in keys)
                currents.Add((key, await _instances.Accounts.GetCurrentAccountIdAsync(key)));
            var problems = new List<string>();
            // 1. Follow the current account and select multiple execution instances: instances with the same current account cannot run at the same time.
            if (plan.AccountId is null)
            {
                foreach (var group in currents.Where(item => item.AccountId is not null)
                             .GroupBy(item => item.AccountId!, StringComparer.Ordinal).Where(group => group.Count() > 1))
                    problems.Add($"The current accounts of {string.Join('、', group.Select(item => PuloniaInstanceKey.Describe(item.Key)))} are all “{Name(group.Key)}”,"
                                 + "The same account cannot run on two instances at the same time, and the one started later will be pending. Please set a different current account for each instance.");
                foreach (var item in currents.Where(item => item.AccountId is null))
                    problems.Add($"The current account of {PuloniaInstanceKey.Describe(item.Key)} has not been determined and will be pending when the time comes.");
            }
            // 2. Specify the account and execution instance as Yuanyuanshen: Yuanyuanshen instance cannot switch accounts, and the instance needs to be logged in with this account when the point is reached.
            else
            {
                foreach (var item in currents.Where(item => item.Key.StartsWith(PuloniaInstanceKey.WebViewPrefix, StringComparison.Ordinal)
                                                            && item.AccountId != plan.AccountId))
                    problems.Add($"Yuanyuanshen instances cannot switch accounts. When reaching the point, {PuloniaInstanceKey.Describe(item.Key)} is required to log in with '{Name(plan.AccountId)}'"
                                 + $"(Its current account is now '{Name(item.AccountId)}').");
            }
            return problems;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            return [];
        }
    }

    /// <summary>Deletion requires explicit confirmation; the right-click menu imports the clicked item, and the bottom button uses the currently selected trigger by default. </summary>
    /// <param name="item">The trigger card to be deleted; when empty, the currently selected item is used. </param>
    [RelayCommand]
    private async Task DeleteTriggerAsync(PuloniaTaskTriggerItemViewModel? item = null)
    {
        var document = Document;
        // The incoming item must still be in the current list to avoid accidentally deleting other triggers due to expired references after the list is refreshed.
        var target = item is null ? SelectedTrigger : Triggers.Contains(item) ? item : null;
        var trigger = target?.Trigger;
        if (document is null || trigger is null || IsBusy || _session.IsBusy) return;
        var answer = await ThemedMessageBox.ShowAsync($"Delete trigger '{trigger.DisplayText}'? Saved execution records will not be deleted.",
            "delete trigger", MessageBoxButton.YesNo, ThemedMessageBox.MessageBoxIcon.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;
        document.ApplyMutation(() => document.Plan.Triggers.RemoveAll(saved => saved.Id == trigger.Id), document.SelectedNode);
        if (await _session.SaveDocumentAsync(document))
            Message = $"Trigger '{trigger.DisplayText}' has been deleted.";
        Refresh();
    }

    /// <summary>Discard the current trigger draft, restore the saved configuration or close the new form. </summary>
    [RelayCommand]
    private void CancelTriggerEdit()
        => TriggerEditor = SelectedTrigger is not null && Document is not null
            ? CreateEditor(SelectedTrigger.Trigger, Document.Plan) : null;

    /// <summary>Unlock the event subscription of the session and scheduling host when the window is closed or the page is released. </summary>
    public void Dispose()
    {
        _session.DocumentChanged -= OnDocumentContentOrStateChanged;
        if (_triggerHost is not null) _triggerHost.Changed -= OnTriggerHostChanged;
    }
}
