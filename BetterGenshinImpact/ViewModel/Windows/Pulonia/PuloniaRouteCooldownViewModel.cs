using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Script.Repositories;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.Windows.Pulonia;

/// <summary>
/// Independent form draft for route CD: first choose between "automatic recognition/no checking/custom cycle", and then select the specific cycle when customizing;
/// Only after confirmation is the entire configuration object applied to the task. The leaf node also displays the CD status of the account selected by the plan and can clear the record.
/// </summary>
public partial class PuloniaRouteCooldownViewModel : ObservableObject
{
    /// <summary> “Automatic recognition” option key. </summary>
    private const string AutoChoice = "auto";

    /// <summary> "Don't check" option key. </summary>
    private const string DisabledChoice = "disabled";

    /// <summary> “Customize cycle” option key. </summary>
    private const string CustomChoice = "custom";

    /// <summary> Used to identify the original file location of the material. </summary>
    private string? _path;

    /// <summary>Original warehouse resource identity to avoid losing material names in cache directories. </summary>
    private ScriptResourceReference? _resource;

    /// <summary>Is there an identifiable route location; the draft in the setup plan does not. </summary>
    private bool _hasResource;

    /// <summary>The operation of clearing the route CD record of this node, returning the status text after clearing and whether there are still records; it is empty when there is no record or it is not a leaf. </summary>
    private Func<Task<(string Status, bool HasRecord)>>? _clearRecord;

    /// <summary>Three choices and Chinese name. </summary>
    public IReadOnlyDictionary<string, string> Choices { get; } = new Dictionary<string, string>
    {
        [AutoChoice] = "Automatic identification by material (recommended)", [DisabledChoice] = "Don't check CD", [CustomChoice] = "Custom cycle"
    };

    /// <summary> Customize the specific mode and Chinese name of the cycle. </summary>
    public IReadOnlyDictionary<PuloniaRouteRefreshMode, string> CustomModes { get; } =
        new Dictionary<PuloniaRouteRefreshMode, string>
        {
            [PuloniaRouteRefreshMode.Rolling] = "every N hours after success",
            [PuloniaRouteRefreshMode.Daily] = "Reset at fixed time every day",
            [PuloniaRouteRefreshMode.Weekly] = "Reset at fixed time every week",
            [PuloniaRouteRefreshMode.CalendarDays] = "00:00 on the Nth day after the success date (midnight estimate)",
            [PuloniaRouteRefreshMode.Once] = "Execute only once"
        };

    /// <summary>Server reset hour option. </summary>
    public IReadOnlyList<int> ResetHours { get; } = Enumerable.Range(0, 24).ToArray();

    /// <summary>Day of the week option, Monday is 1, Sunday is 7. </summary>
    public IReadOnlyDictionary<int, string> Weekdays { get; } = new Dictionary<int, string>
        { [1] = "Monday", [2] = "Tuesday", [3] = "Wednesday", [4] = "Thursday", [5] = "Friday", [6] = "Saturday", [7] = "Sunday" };

    /// <summary>Current selection: automatic recognition, no check or custom cycle. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Mode), nameof(ShowCustom), nameof(ShowHours), nameof(ShowDays), nameof(ShowResetHour),
        nameof(ShowWeekday), nameof(Preview))]
    private string _choice = AutoChoice;

    /// <summary> Customize the specific mode of the cycle. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Mode), nameof(ShowHours), nameof(ShowDays), nameof(ShowResetHour), nameof(ShowWeekday),
        nameof(Preview))]
    private PuloniaRouteRefreshMode _customMode = PuloniaRouteRefreshMode.Rolling;

    /// <summary>Relative duration of draft, in hours. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Preview))]
    private string _hours = "24";

    /// <summary>Midnight date interval draft. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Preview))]
    private string _days = "1";

    /// <summary>Server reset hour draft. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Preview))]
    private int _resetHour = PuloniaServerTime.DayResetHour;

    /// <summary>Reset weekly draft. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Preview))]
    private int _resetWeekday = 1;

    /// <summary>The inheritance or override source of the entire configuration object. </summary>
    [ObservableProperty]
    private string _configurationSource = "Capability default value";

    /// <summary>The CD status of this route under the selected account of the plan; only provided by leaf nodes. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    private string? _statusText;

    /// <summary>Identification distribution of grouped subordinate routes, or description of directory references. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDistribution))]
    private string? _distributionText;

    /// <summary>Tips when the same file is used with different rules in other plans. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasConflict))]
    private string? _conflictText;

    /// <summary>The mode in which parameters are actually written. </summary>
    public PuloniaRouteRefreshMode Mode => Choice switch
    {
        AutoChoice => PuloniaRouteRefreshMode.Auto,
        DisabledChoice => PuloniaRouteRefreshMode.Disabled,
        _ => CustomMode
    };

    /// <summary>Whether to display custom cycle selection. </summary>
    public bool ShowCustom => Choice == CustomChoice;

    /// <summary> Whether to display relative hour input. </summary>
    public bool ShowHours => Mode == PuloniaRouteRefreshMode.Rolling;

    /// <summary>Whether to display date interval input. </summary>
    public bool ShowDays => Mode == PuloniaRouteRefreshMode.CalendarDays;

    /// <summary> Whether to display the server reset hour. </summary>
    public bool ShowResetHour => Mode is PuloniaRouteRefreshMode.Daily or PuloniaRouteRefreshMode.Weekly;

    /// <summary> Whether to display the weekly reset day. </summary>
    public bool ShowWeekday => Mode == PuloniaRouteRefreshMode.Weekly;

    /// <summary>Whether to display the account status. </summary>
    public bool HasStatus => !string.IsNullOrEmpty(StatusText);

    /// <summary>Whether to display the recognition distribution. </summary>
    public bool HasDistribution => !string.IsNullOrEmpty(DistributionText);

    /// <summary> Whether to display rule conflict prompts. </summary>
    public bool HasConflict => !string.IsNullOrEmpty(ConflictText);

    /// <summary>Whether it is possible to clear the success record of this node. </summary>
    public bool CanClearRecord => _clearRecord is not null;

    /// <summary>Identifies results and valid rules; invalid input shows the reason in the preview. </summary>
    public string Preview
    {
        get
        {
            try
            {
                var policy = PuloniaRouteCooldown.Resolve(_path, _resource,
                    new JObject { [PuloniaRouteCooldown.ParameterName] = BuildValue() });
                var recognition = !_hasResource
                    ? "Identification: The setting plan does not correspond to specific routes. After being linked to the node, it is identified according to the directory of each route."
                    : policy.MaterialName is { } material
                        ? $"Identification: Directory '{material}'"
                        : "Recognition: There are no known materials or category directories in the path. Automatic identification will not be skipped after success. You can select 'Custom Cycle'";
                return $"{recognition}\n Rule: {policy.Description}\n Basis: {PuloniaRouteCooldown.CompletionBasis}";
            }
            catch (Exception ex) when (ex is FormatException or ArgumentException or OverflowException or PuloniaTaskValidationException)
            { return "Invalid configuration:" + ex.Message; }
        }
    }

    /// <summary>Loads an independent configuration draft and does not hold the variable parameter object of the task. </summary>
    public void Load(JToken? value, string source = "Capability default value")
    {
        var settings = value as JObject ?? PuloniaRouteCooldown.CreateDefaults();
        PuloniaRouteCooldown.TryParseMode(settings.Value<string>("mode"), out var mode);
        Choice = mode switch
        {
            PuloniaRouteRefreshMode.Auto => AutoChoice,
            PuloniaRouteRefreshMode.Disabled => DisabledChoice,
            _ => CustomChoice
        };
        if (Choice == CustomChoice) CustomMode = mode;
        Hours = (settings.Value<double?>("hours") ?? 24).ToString("g", CultureInfo.InvariantCulture);
        Days = (settings.Value<int?>("days") ?? 1).ToString(CultureInfo.InvariantCulture);
        ResetHour = settings.Value<int?>("reset_hour") ?? PuloniaServerTime.DayResetHour;
        ResetWeekday = settings.Value<int?>("reset_weekday") ?? 1;
        ConfigurationSource = source;
        OnPropertyChanged(nameof(Preview));
    }

    /// <summary>Updated material identification locations, catalog previews use virtual file names, do not read or create disk files. </summary>
    public void SetResource(string? path, ScriptResourceReference? resource, bool isDirectory = false)
    {
        _path = isDirectory && path is not null ? System.IO.Path.Combine(path, "__preview__.json") : path;
        _resource = isDirectory && resource is not null ? resource.WithPath(resource.RelativePath + "/__preview__.json") : resource;
        _hasResource = path is not null || resource is not null;
        OnPropertyChanged(nameof(Preview));
    }

    /// <summary>Set the account status and clear operation; the clear operation returns the status text after clearing and whether there are still records (there are still records when the user cancels confirmation). </summary>
    internal void SetStatus(string? text, Func<Task<(string Status, bool HasRecord)>>? clearRecord)
    {
        StatusText = text;
        _clearRecord = clearRecord;
        OnPropertyChanged(nameof(CanClearRecord));
        ClearRecordCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Set the identification distribution or directory description of the group. </summary>
    internal void SetDistribution(string? text) => DistributionText = text;

    /// <summary>Set prompts for inconsistent rules across plans. </summary>
    internal void SetConflict(string? text) => ConflictText = text;

    /// <summary>Clear the completion record of this node under the selected account, so that the route can be executed as usual next time; confirm the completion of the operation provided by the caller. </summary>
    [RelayCommand(CanExecute = nameof(CanClearRecord))]
    private async Task ClearRecordAsync()
    {
        if (_clearRecord is not { } clear) return;
        var (status, hasRecord) = await clear();
        StatusText = status;
        // After clearing, the form opened this time will no longer provide clearing; when canceling confirmation, there are still records and can be cleared again.
        if (!hasRecord)
        {
            _clearRecord = null;
            OnPropertyChanged(nameof(CanClearRecord));
            ClearRecordCommand.NotifyCanExecuteChanged();
        }
    }

    /// <summary>Only output the fields used by the current mode, and the configuration object as a whole participates in parameter coverage. </summary>
    public JObject BuildValue()
    {
        var value = new JObject { ["mode"] = PuloniaRouteCooldown.FormatMode(Mode) };
        if (ShowHours)
        {
            if (!double.TryParse(Hours, NumberStyles.Float, CultureInfo.InvariantCulture, out var hours))
                throw new FormatException("Relative CD hours must be numeric.");
            value["hours"] = hours;
        }
        if (ShowDays)
        {
            if (!int.TryParse(Days, NumberStyles.Integer, CultureInfo.InvariantCulture, out var days))
                throw new FormatException("The date interval must be a positive integer number of days.");
            value["days"] = days;
        }
        if (ShowResetHour) value["reset_hour"] = ResetHour;
        if (ShowWeekday) value["reset_weekday"] = ResetWeekday;
        PuloniaRouteCooldown.ValidateSettings(value, "Route CD");
        return value;
    }
}
