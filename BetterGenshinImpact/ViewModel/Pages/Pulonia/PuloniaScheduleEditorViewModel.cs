using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using BetterGenshinImpact.Pulonia.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>
/// Timing-triggered execution time editor: The simple setting of "repeat mode + time" is used by default, and can be switched to a Cron expression.
/// Both modes only output the Cron of <see cref="Expression"/>, and the scheduler is not aware of the editing mode.
/// </summary>
public partial class PuloniaScheduleEditorViewModel : ObservableObject
{
    /// <summary>Pause automatic expression generation when backfilling simple settings from Cron. </summary>
    private bool _loading;

    /// <summary>The five Cron expressions finally submitted to the scheduler. </summary>
    [ObservableProperty] private string _expression;

    /// <summary>Whether to use cron expression editing (advanced mode). </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSimple))]
    private bool _isAdvanced;

    /// <summary>Easy to set up a repeatable method. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWeekly), nameof(IsMonthly), nameof(IsEveryHours))]
    private PuloniaSimpleRepeat _repeat;

    /// <summary>Hour of execution; "every few hours" is the starting hour. </summary>
    [ObservableProperty] private int _hour = 4;

    /// <summary>The minute of execution. </summary>
    [ObservableProperty] private int _minute;

    /// <summary>The execution date of each month. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLateMonthDay))]
    private int _monthDay = 1;

    /// <summary> "Every few hours" interval. </summary>
    [ObservableProperty] private int _intervalHours = 6;

    /// <summary>Simple setting of your own errors (for example, no day of the week is selected); empty means it can be saved. </summary>
    [ObservableProperty] private string? _validationError;

    /// <summary>The meaning or error description below the input box in Cron mode. </summary>
    [ObservableProperty] private string _cronMeaning = "";

    /// <summary>Whether the current input is invalid in Cron mode. </summary>
    [ObservableProperty] private bool _isCronInvalid;

    /// <summary>The prompt when switching back to simple settings from Cron, which cannot be represented by simple settings, indicates that the original expression will be replaced. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReplaceNotice))]
    private string _replaceNotice = "";

    /// <summary> Whether to use simple settings. </summary>
    public bool IsSimple => !IsAdvanced;

    /// <summary>Whether it is necessary to select the day of the week. </summary>
    public bool IsWeekly => Repeat == PuloniaSimpleRepeat.Weekly;

    /// <summary>Whether it is necessary to select the monthly date. </summary>
    public bool IsMonthly => Repeat == PuloniaSimpleRepeat.Monthly;

    /// <summary>Whether it is "every few hours", the time meaning changes to the starting time. </summary>
    public bool IsEveryHours => Repeat == PuloniaSimpleRepeat.EveryHours;

    /// <summary>The 29th-31st of each month does not exist in some months, and will be skipped if prompted. </summary>
    public bool IsLateMonthDay => MonthDay > 28;

    /// <summary>Whether to display the replacement prompt. </summary>
    public bool HasReplaceNotice => ReplaceNotice.Length > 0;

    /// <summary>Repeat mode option. </summary>
    public IReadOnlyDictionary<PuloniaSimpleRepeat, string> Repeats { get; } = new Dictionary<PuloniaSimpleRepeat, string>
    {
        [PuloniaSimpleRepeat.Daily] = "every day",
        [PuloniaSimpleRepeat.Weekly] = "weekly",
        [PuloniaSimpleRepeat.Monthly] = "per month",
        [PuloniaSimpleRepeat.EveryHours] = "every few hours"
    };

    /// <summary>Hour option, two digit display. </summary>
    public IReadOnlyDictionary<int, string> Hours { get; } = Enumerable.Range(0, 24).ToDictionary(value => value, value => value.ToString("D2"));

    /// <summary> Minute option, two digit display. </summary>
    public IReadOnlyDictionary<int, string> Minutes { get; } = Enumerable.Range(0, 60).ToDictionary(value => value, value => value.ToString("D2"));

    /// <summary>Monthly date options. </summary>
    public IReadOnlyDictionary<int, string> MonthDays { get; } = Enumerable.Range(1, 31).ToDictionary(value => value, value => $"{value} day");

    /// <summary>Interval hour option, only provides values ​​divisible by 24. </summary>
    public IReadOnlyDictionary<int, string> IntervalHourOptions { get; }
        = PuloniaSimpleSchedule.IntervalHourOptions.ToDictionary(value => value, value => value == 1 ? "every 1 hour" : $"every {value} hours");

    /// <summary>Multiple options for weeks, Monday first. </summary>
    public ObservableCollection<PuloniaWeekdayOptionViewModel> WeekdayOptions { get; }

    /// <summary>Common writing methods that can be filled in with one click in Cron mode, and also serve as examples. </summary>
    public IReadOnlyDictionary<string, string> CronExamples { get; } = new Dictionary<string, string>
    {
        ["Every day 04:00"] = "0 4 * * *",
        ["Every day 04:00 and 16:00"] = "0 4,16 * * *",
        ["Weekdays 09:00"] = "0 9 * * 1-5",
        ["Every Monday 04:00"] = "0 4 * * 1",
        ["every 6 hours"] = "0 */6 * * *",
        ["every 30 minutes"] = "*/30 * * * *"
    };

    /// <summary> Use existing expressions to create an editor: open simple settings when it can be recognized as a simple schedule, otherwise open Cron mode. </summary>
    /// <param name="expression">Saved cron expression. </param>
    public PuloniaScheduleEditorViewModel(string expression)
    {
        _expression = expression;
        WeekdayOptions = new ObservableCollection<PuloniaWeekdayOptionViewModel>(PuloniaSimpleSchedule.WeekdayDisplayOrder
            .Select(value => new PuloniaWeekdayOptionViewModel(value, PuloniaSimpleSchedule.WeekdayName(value)[1..], ApplySimple)));
        if (PuloniaSimpleSchedule.TryParse(expression, out var simple))
            LoadSimple(simple);
        else
        {
            // The default week is Monday (Genshin Impact weekly refresh day), which makes it easier to switch to "weekly" later.
            LoadSimple(new PuloniaSimpleSchedule());
            IsAdvanced = true;
        }
        RefreshCronMeaning();
    }

    /// <summary>Switch to Cron mode: the input box directly brings out the expression corresponding to the current setting. </summary>
    [RelayCommand]
    private void UseAdvanced()
    {
        // When a simple setting is incorrect, the expression will still retain the last valid value. After entering Cron mode, Cron verification will take over.
        ValidationError = null;
        ReplaceNotice = "";
        IsAdvanced = true;
        RefreshCronMeaning();
    }

    /// <summary>Switch to simple settings: Cron that can be recognized will be backfilled as it is; if it is not recognized, it will prompt that the original expression will be replaced. </summary>
    [RelayCommand]
    private void UseSimple()
    {
        var current = Expression.Trim();
        if (PuloniaSimpleSchedule.TryParse(current, out var simple))
        {
            LoadSimple(simple);
            ReplaceNotice = "";
        }
        else
            ReplaceNotice = string.IsNullOrEmpty(current)
                ? ""
                : $"The original Cron '{current}' cannot be represented by simple settings and has been changed to the following settings. Click 'Cancel' to abandon changes.";
        IsAdvanced = false;
        ApplySimple();
    }

    /// <summary>Fill in a common Cron writing method. </summary>
    /// <param name="expression">Example expression. </param>
    [RelayCommand]
    private void ApplyCronExample(string expression) => Expression = expression;

    /// <summary>Refresh the meaning description after the expression changes. </summary>
    partial void OnExpressionChanged(string value) => RefreshCronMeaning();

    /// <summary>Regenerate the expression after changing the repetition method. </summary>
    partial void OnRepeatChanged(PuloniaSimpleRepeat value) => ApplySimple();

    /// Regenerate expression after <summary> hour change. </summary>
    partial void OnHourChanged(int value) => ApplySimple();

    /// Regenerate expression after <summary> minute change. </summary>
    partial void OnMinuteChanged(int value) => ApplySimple();

    /// <summary>Regenerate expression after monthly date change. </summary>
    partial void OnMonthDayChanged(int value) => ApplySimple();

    /// <summary>Regenerate the expression after the interval changes. </summary>
    partial void OnIntervalHoursChanged(int value) => ApplySimple();

    /// <summary>Backfill the simple schedule into each selection box without triggering regeneration. </summary>
    /// Simple schedule identified by <param name="schedule">. </param>
    private void LoadSimple(PuloniaSimpleSchedule schedule)
    {
        _loading = true;
        try
        {
            Repeat = schedule.Repeat;
            Hour = schedule.Hour;
            Minute = schedule.Minute;
            MonthDay = schedule.MonthDay;
            IntervalHours = schedule.IntervalHours;
            // Keep the default Monday when it is not "Weekly" to avoid selecting nothing after switching to "Weekly"
            var weekdays = schedule.Repeat == PuloniaSimpleRepeat.Weekly ? schedule.Weekdays : [1];
            foreach (var option in WeekdayOptions)
                option.IsSelected = weekdays.Contains(option.Value);
        }
        finally
        {
            _loading = false;
        }
    }

    /// <summary> Simply set any option to generate an expression after changing it; if the settings are incorrect, the old expression will be retained and an error will be given. </summary>
    private void ApplySimple()
    {
        if (_loading || IsAdvanced)
            return;
        var schedule = new PuloniaSimpleSchedule
        {
            Repeat = Repeat,
            Hour = Hour,
            Minute = Minute,
            MonthDay = MonthDay,
            IntervalHours = IntervalHours,
            Weekdays = WeekdayOptions.Where(option => option.IsSelected).Select(option => option.Value).ToHashSet()
        };
        try
        {
            Expression = schedule.ToCron();
            ValidationError = null;
        }
        catch (FormatException ex)
        {
            ValidationError = ex.Message;
        }
    }

    /// <summary>Verify Cron and give the meaning in Mandarin. If there is an error, the reason will be displayed. </summary>
    private void RefreshCronMeaning()
    {
        try
        {
            _ = new PuloniaCronExpression(Expression.Trim());
            CronMeaning = "meaning:" + PuloniaCronDescriber.Describe(Expression);
            IsCronInvalid = false;
        }
        catch (FormatException ex)
        {
            CronMeaning = ex.Message;
            IsCronInvalid = true;
        }
    }
}

/// <summary>One of the multiple selections for the week. </summary>
public partial class PuloniaWeekdayOptionViewModel : ObservableObject
{
    /// <summary>Select the callback after the status change, and the editor will regenerate the expression. </summary>
    private readonly Action _changed;

    /// <summary>Cron Day of the week value, 0 is Sunday. </summary>
    public int Value { get; }

    /// <summary>The short name displayed on the button, such as "one". </summary>
    public string Name { get; }

    /// Is <summary> selected? </summary>
    [ObservableProperty] private bool _isSelected;

    /// <summary>Create day of the week options. </summary>
    /// <param name="value">Cron Day of the week value. </param>
    /// <param name="name">Short name. </param>
    /// <param name="changed">Select the status change callback. </param>
    public PuloniaWeekdayOptionViewModel(int value, string name, Action changed)
    {
        Value = value;
        Name = name;
        _changed = changed;
    }

    /// <summary>Notifies the editor to regenerate the expression. </summary>
    partial void OnIsSelectedChanged(bool value) => _changed();
}
