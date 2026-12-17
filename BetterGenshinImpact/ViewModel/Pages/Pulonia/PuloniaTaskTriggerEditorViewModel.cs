using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using BetterGenshinImpact.Model;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>Trigger draft editor; both simple settings and Cron mode generate the same Cron, and do not modify the plan when the input is not verified. </summary>
public partial class PuloniaTaskTriggerEditorViewModel : ObservableObject
{
    /// <summary>Separate copy before saving, retaining stable identity. </summary>
    private readonly PuloniaTaskTrigger _original;
    /// <summary>Avoid repeated calculation of previews during batch initialization. </summary>
    private bool _initializing = true;
    /// <summary>Enable the switch, which will only affect scheduling after saving. </summary>
    [ObservableProperty] private bool _enabled;
    /// <summary>Genshin Impact server time zone. </summary>
    [ObservableProperty] private PuloniaTaskServerTimeZone _serverTimeZone = PuloniaTaskServerTimeZone.UtcPlus8;
    /// <summary>Captures the typed hotkey used by the control. </summary>
    [ObservableProperty] private HotKey _hotkey;
    /// <summary>Reuse the two existing hotkey modes of the software. </summary>
    [ObservableProperty] private HotKeyTypeEnum _hotkeyType;
    /// <summary>Running range, empty string represents the entire plan. </summary>
    [ObservableProperty] private string _targetTaskId = "";
    // The original "Account parameter information" drop-down box has been deleted: the running account is determined by the planned running account settings and the current account of the instance, and cannot be overridden by triggers.
    /// <summary>The number of minutes allowed to delay startup after triggering. </summary>
    [ObservableProperty] private string _windowMinutes = "360";
    /// <summary>Whether to supplement the trigger. </summary>
    [ObservableProperty] private bool _catchUp = true;
    /// <summary>Busy strategy. </summary>
    [ObservableProperty] private PuloniaTaskBusyPolicy _busyPolicy;
    /// <summary>Evaluation result or error, do not submit illegal expression to storage. </summary>
    [ObservableProperty] private string _previewText = "";
    /// <summary>Whether the current draft passes all verifications. </summary>
    [ObservableProperty] private bool _isValid;

    /// <summary>Execution time editor (Simple Settings/Cron) used for scheduled triggering, whose expression is the only schedule data source. </summary>
    public PuloniaScheduleEditorViewModel ScheduleEditor { get; }

    /// <summary>Whether to edit hotkey configuration. </summary>
    public bool IsHotkey => _original.Kind == PuloniaTaskTriggerKind.Hotkey;
    /// <summary>Whether to edit schedule configuration. </summary>
    public bool IsSchedule => !IsHotkey;
    /// <summary>The type name recognized by the capture control is consistent with the shortcut key setting page. </summary>
    public string HotkeyTypeName => HotkeyType.ToChineseName();
    /// <summary>The localization type name displayed on the interface. </summary>
    public string LocalizedHotkeyTypeName => HotkeyType.ToLocalizedName();
    /// <summary>The input and effective conditions supported by the current hotkey type. </summary>
    public string HotkeyHelp => HotkeyType == HotKeyTypeEnum.GlobalRegister
        ? "全局热键：支持组合键或功能键，BGI 运行时生效。普通键请搭配 Ctrl / Alt / Win；F12 为系统保留。"
        : "Keyboard and mouse monitoring: supports keyboard single keys or mouse side keys, but does not support key combinations. Consistent with existing shortcut keys, it takes effect when launching functions, turning on keyboard and mouse monitoring, and the game is in the foreground.";
    /// <summary>Fixed time zone option used by Genshin Impact servers. </summary>
    public IReadOnlyDictionary<PuloniaTaskServerTimeZone, string> ServerTimeZones { get; }
        = new Dictionary<PuloniaTaskServerTimeZone, string>
        {
            [PuloniaTaskServerTimeZone.UtcPlus8] = "UTC+8｜天空岛/世界树",
            [PuloniaTaskServerTimeZone.Europe] = "UTC+1｜European server",
            [PuloniaTaskServerTimeZone.America] = "UTC-5｜US server"
        };
    /// <summary>User text for busy policy. </summary>
    public IReadOnlyDictionary<PuloniaTaskBusyPolicy, string> BusyPolicies { get; } = new Dictionary<PuloniaTaskBusyPolicy, string>
    {
        [PuloniaTaskBusyPolicy.Skip] = "同计划已忙碌：跳过 / 合并（推荐）",
        [PuloniaTaskBusyPolicy.QueueOnce] = "After running the same plan: schedule again",
        [PuloniaTaskBusyPolicy.StopCurrent] = "Stop the current task and execute it first after cleaning"
    };
    /// <summary>Full plan or selectable subtree within edit tree. </summary>
    public IReadOnlyDictionary<string, string> Targets { get; }

    /// <summary>Planned running account settings; when specifying an account, only one execution instance can be selected (the same account cannot run at the same time). </summary>
    private readonly string? _planAccountId;

    /// <summary>The selection of execution instances is being set in batches by the editor, and the option callback is not processed repeatedly. </summary>
    private bool _applyingInstanceSelection;

    /// <summary>
    /// Execution instance options for scheduled triggers (Overall Design 9.5): The main instance, desktop clone, and established Yuanyuanshin instance are not required to be online; hotkey triggers are not used.
    /// </summary>
    public ObservableCollection<PuloniaTriggerInstanceOptionViewModel> InstanceOptions { get; } = [];

    /// <summary>Whether multiple execution instances can be selected: Multiple selections can be made when planning to follow the current account, and only one can be selected when specifying an account. </summary>
    public bool IsInstanceMultiSelect => _planAccountId is null;

    /// <summary>The description text of the execution instance. </summary>
    public string InstanceHint => IsHotkey
        ? "Schedule hotkeys only take effect on the master instance."
        : (IsInstanceMultiSelect ? "" : "The plan specifies a running account. The same account cannot run on multiple instances at the same time. Only one execution instance can be selected.")
          + "When the point is reached, the execution instance will check and run it by itself. The instance needs to be open; if it is not open, it will be processed according to the supplementary triggering rules after startup.";

    /// <summary>Build independent drafts from plans and triggers. </summary>
    /// <param name="trigger">Trigger to edit</param>
    /// <param name="plan">The trigger belongs to the plan</param>
    /// <param name="instances"> can be selected as the instance of the execution instance; when empty, only the main instance </param>
    public PuloniaTaskTriggerEditorViewModel(PuloniaTaskTrigger trigger, PuloniaTaskPlan plan,
        IReadOnlyList<(string Key, string Name)>? instances = null)
    {
        _original = trigger.Clone();
        _planAccountId = plan.AccountId;
        BuildInstanceOptions(instances ?? [(PuloniaInstanceKey.Primary, PuloniaInstanceKey.Describe(PuloniaInstanceKey.Primary))]);
        ScheduleEditor = new PuloniaScheduleEditorViewModel(trigger.Cron);
        ScheduleEditor.PropertyChanged += OnScheduleEditorPropertyChanged;
        Enabled = trigger.Enabled; ServerTimeZone = trigger.ServerTimeZone;
        HotkeyType = trigger.HotkeyType; Hotkey = HotKey.FromString(trigger.Hotkey);
        TargetTaskId = trigger.TargetTaskId ?? "";
        WindowMinutes = trigger.WindowMinutes.ToString(CultureInfo.InvariantCulture);
        CatchUp = trigger.CatchUp; BusyPolicy = trigger.BusyPolicy;
        var targets = new Dictionary<string, string> { [""] = "the whole plan" };
        AddTargets(plan.RootTask, targets, 0);
        Targets = targets;
        _initializing = false;
        RefreshPreview();
    }

    /// <summary>
    /// Create an execution instance option and select it according to the saved configuration: an empty execution instance means it will only be executed on the main instance; only the first plan of the specified account will be retained.
    /// Instances that have been saved but are not in the list are also added for easy viewing and cancellation.
    /// </summary>
    /// <param name="instances">Optional instance</param>
    private void BuildInstanceOptions(IReadOnlyList<(string Key, string Name)> instances)
    {
        var saved = _original.Instances.Count == 0 ? [PuloniaInstanceKey.Primary] : _original.Instances.ToList();
        if (!IsInstanceMultiSelect && saved.Count > 1)
            saved = [saved[0]];
        var rows = instances.ToList();
        foreach (var key in saved.Where(key => rows.All(row => row.Key != key)))
            rows.Add((key, PuloniaInstanceKey.Describe(key)));
        _applyingInstanceSelection = true;
        try
        {
            foreach (var (key, name) in rows)
                InstanceOptions.Add(new PuloniaTriggerInstanceOptionViewModel(key, name, OnInstanceSelectionChanged)
                {
                    IsMultiSelect = IsInstanceMultiSelect, IsSelected = saved.Contains(key)
                });
        }
        finally
        {
            _applyingInstanceSelection = false;
        }
    }

    /// <summary>The user selects or cancels the execution instance: when only single selection is available, select one and cancel the others; then re-verify. </summary>
    /// <param name="option">Changing options</param>
    private void OnInstanceSelectionChanged(PuloniaTriggerInstanceOptionViewModel option)
    {
        if (_applyingInstanceSelection)
            return;
        if (!IsInstanceMultiSelect && option.IsSelected)
        {
            _applyingInstanceSelection = true;
            try
            {
                foreach (var other in InstanceOptions.Where(other => !ReferenceEquals(other, option)))
                    other.IsSelected = false;
            }
            finally
            {
                _applyingInstanceSelection = false;
            }
        }
        if (!_initializing) RefreshPreview();
    }

    /// <summary>Create scope options with stable node IDs and do not write the running address or external reference expanded node back to the plan. </summary>
    private static void AddTargets(PuloniaTask task, Dictionary<string, string> targets, int depth)
    {
        if (depth > 0) targets[task.Id] = new string('　', depth - 1) + task.Name;
        foreach (var child in task.Children) AddTargets(child, targets, depth + 1);
    }

    /// <summary>Update preview after field changes. </summary>
    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_initializing || e.PropertyName is nameof(PreviewText) or nameof(IsValid)) return;
        RefreshPreview();
    }

    /// <summary>Refresh the verification and execution preview of the parent editor after the verification result of the expression or simple setting changes. </summary>
    private void OnScheduleEditorPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_initializing && e.PropertyName is nameof(PuloniaScheduleEditorViewModel.Expression)
                or nameof(PuloniaScheduleEditorViewModel.ValidationError))
            RefreshPreview();
    }

    /// <summary>Follow the type switching interaction of the shortcut key page, clear the incompatible old key values, and wait for the user to recapture. </summary>
    [RelayCommand]
    private void SwitchHotkeyType()
        => HotkeyType = HotkeyType == HotKeyTypeEnum.GlobalRegister ? HotKeyTypeEnum.KeyboardMonitor : HotKeyTypeEnum.GlobalRegister;

    /// <summary>Synchronize input rules, help and preview when switching types, and do not secretly convert key combinations into monitoring single keys. </summary>
    partial void OnHotkeyTypeChanged(HotKeyTypeEnum value)
    {
        if (!_initializing) Hotkey = HotKey.None;
        OnPropertyChanged(nameof(HotkeyTypeName));
        OnPropertyChanged(nameof(LocalizedHotkeyTypeName));
        OnPropertyChanged(nameof(HotkeyHelp));
    }

    /// <summary>The card switch only synchronizes the saved activation status and effective point, and other unsaved fields continue to remain as drafts. </summary>
    public void SynchronizeEnabled(PuloniaTaskTrigger saved)
    {
        _original.Enabled = saved.Enabled;
        _original.ActivatedAtUtc = saved.ActivatedAtUtc;
        Enabled = saved.Enabled;
    }

    /// <summary> Parses integer input, does not allow floating point truncation or silent correction. </summary>
    private static int Number(string value, string label, int min, int max)
    {
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var result) || result < min || result > max)
            throw new FormatException($"{label} must be an integer in the range {min}—{max}.");
        return result;
    }

    /// <summary>Create a verified copy of the submission and mark this configuration version with the current time. </summary>
    public PuloniaTaskTrigger CreateTrigger()
    {
        var result = BuildTrigger();
        result.ActivatedAtUtc = DateTimeOffset.UtcNow;
        return result;
    }

    /// <summary>Construct a draft for checksum preview without changing the configuration version. </summary>
    private PuloniaTaskTrigger BuildTrigger()
    {
        var result = _original.Clone();
        result.Enabled = Enabled; result.ServerTimeZone = ServerTimeZone;
        result.Hotkey = Hotkey.ToString(); result.HotkeyType = HotkeyType;
        result.TargetTaskId = string.IsNullOrEmpty(TargetTaskId) ? null : TargetTaskId;
        result.WindowMinutes = Number(WindowMinutes, "Allow delayed start (minutes)", 1, 10080);
        result.CatchUp = CatchUp; result.BusyPolicy = BusyPolicy;
        if (IsSchedule)
        {
            // Prevent saving when simple settings are wrong (such as not selecting any day of the week), the prompt is more intuitive than Cron parsing error
            if (ScheduleEditor.ValidationError is { } scheduleError)
                throw new FormatException(scheduleError);
            result.Cron = ScheduleEditor.Expression.Trim();
            // Execution instance: Save it as empty when only the main instance is selected (only executed on the main instance), otherwise the selected instance keys are saved in list order.
            var selected = InstanceOptions.Where(option => option.IsSelected).Select(option => option.InstanceKey).ToList();
            if (selected.Count == 0)
                throw new FormatException("Please select at least one execution instance.");
            result.Instances = selected is [PuloniaInstanceKey.Primary] ? [] : selected;
        }
        else
            // The scheduled hotkey only takes effect on the main instance, and the hotkey trigger does not execute the instance.
            result.Instances = [];
        PuloniaTaskSchedule.Validate(result);
        // Plan verification does not check key combinations, and hotkey rules intercept keys that are not supported by the current mode before saving.
        if (IsHotkey)
            PuloniaTaskHotkeyValidator.Validate(result);
        return result;
    }

    /// <summary>Preview the meaning of the schedule and the next five executions (server time, when different from the local time, the local time is appended), illegal configuration directly displays errors and prevents saving. </summary>
    private void RefreshPreview()
    {
        try
        {
            var trigger = BuildTrigger();
            if (IsHotkey)
            {
                PreviewText = "After saving, activate it on the left card." + HotkeyHelp + "Shortcut conflicts are shown below.";
                IsValid = true;
                return;
            }
            var utcOffset = PuloniaTaskSchedule.GetUtcOffset(trigger.ServerTimeZone);
            var cron = new PuloniaCronExpression(trigger.Cron);
            var culture = CultureInfo.GetCultureInfo("zh-CN");
            var lines = new List<string>();
            var after = DateTimeOffset.UtcNow;
            for (var index = 0; index < 5; index++)
            {
                var next = cron.Next(after, utcOffset);
                if (next is null) break;
                var line = next.Value.ToOffset(utcOffset).ToString("MM-dd ddd HH:mm", culture);
                // When the local time zone is different from the server time zone, the local time is appended to avoid misjudgment by the user based on the local clock.
                var localOffset = TimeZoneInfo.Local.GetUtcOffset(next.Value);
                if (localOffset != utcOffset)
                    line += "(This machine" + next.Value.ToOffset(localOffset).ToString("MM-dd HH:mm", culture) + "）";
                lines.Add(line);
                after = next.Value;
            }
            var instances = string.Join("、", InstanceOptions.Where(option => option.IsSelected).Select(option => option.InstanceName));
            PreviewText = PuloniaCronDescriber.Describe(trigger.Cron)
                          + "(Server time UTC" + ((int)trigger.ServerTimeZone).ToString("+0;-0", CultureInfo.InvariantCulture) + "）\n"
                          + (lines.Count > 0 ? "Next execute: \n" + string.Join("\n", lines) : "There is no execution time in the next eight years.")
                          + "\nExecution example:" + instances;
            IsValid = true;
        }
        catch (Exception ex) { PreviewText = "Invalid configuration:" + ex.Message; IsValid = false; }
    }
}
