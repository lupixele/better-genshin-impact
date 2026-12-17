using BetterGenshinImpact.GameTask.AutoFight.Strategy;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BetterGenshinImpact.GameTask.AutoDomain;
using BetterGenshinImpact.GameTask.AutoDomain.TrainingGuide;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.ViewModel.Windows.Pulonia;
using BetterGenshinImpact.ViewModel.Resin;
using CommunityToolkit.Mvvm.ComponentModel;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Wpf.Ui.Violeta.Controls;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>Independent editing fields for one-stop card settings; retain the type and original value, and do not write to the global configuration. </summary>
public partial class PuloniaOneDragonParameterFieldViewModel : ObservableObject
{
    /// <summary>Persistent parameter key. </summary>
    public string Name { get; }
    /// <summary>Card title. </summary>
    public string DisplayName { get; }
    /// <summary>Card Description. </summary>
    public string Description { get; }
    /// <summary>Original valid value; only the fields actually changed by the user are saved. </summary>
    private readonly JToken? _original;
    /// <summary>The underlying scalar editor, responsible for preserving enumeration and numeric types. </summary>
    private readonly PuloniaTaskParameterFieldViewModel _scalar;
    /// <summary>Number input initial value to avoid opening the interface and converting null to 0. </summary>
    private readonly double _initialNumber;
    /// <summary>Initial text, used to distinguish unedited null values ​​from explicit null text. </summary>
    private readonly string _initialText;
    /// <summary>Initial switch value, unedited nullable boolean remains null. </summary>
    private readonly bool _initialBoolean;
    /// <summary>Initial options, unknown or empty options will not be overwritten just by opening the settings. </summary>
    private readonly string? _initialChoice;
    /// <summary>The array is displayed in ordered subfields, and the array type is restored when saving. </summary>
    private readonly bool _isArray;
    /// <summary>Object's child settings. </summary>
    public IReadOnlyList<PuloniaOneDragonParameterFieldViewModel> Children { get; }
    /// <summary>Drop-down box options. </summary>
    public IReadOnlyList<string> Choices => _scalar.Choices;
    /// <summary>Resin uses the overall editing mode and does not recursively expand the original nested fields. </summary>
    public bool IsResinUsage => _scalar.IsResinUsageEditor;
    /// <summary>Public resin entrance, other forms are null. </summary>
    public ResinUsageEntryViewModel? Resin => _scalar.Resin;
    /// <summary>Whether it is an object card. </summary>
    public bool IsObject => Children.Count > 0;
    /// <summary> Whether it is advanced JSON settings. </summary>
    public bool IsAdvancedJson => !IsObject && _scalar.IsJsonEditor;
    /// <summary> Whether it is a switch. </summary>
    public bool IsBoolean => _scalar.IsBooleanEditor;
    /// <summary>Whether it is a drop-down box. </summary>
    public bool IsChoice => _scalar.IsChoiceEditor;
    /// <summary>Whether it is a combat strategy selector. </summary>
    public bool IsCombatStrategy => _scalar.IsCombatStrategyEditor;
    /// <summary>Whether it is a secret realm selection box. </summary>
    public bool IsDomain => _scalar.IsDomainEditor;
    /// <summary>Whether it is an ordinary secret realm selection box (alternative secret realm) without a secret realm source. </summary>
    public bool IsPlainDomain => IsDomain && !HasDomainSource;
    /// <summary>Whether it is a secret realm field with "secret realm source" (the secret realm of the migration activity of the physical strength plan): A null value means following the training plan. </summary>
    public bool IsSourcedDomain => IsDomain && HasDomainSource;
    /// <summary>Whether the secret realm selection box type has a secret realm source is determined by the selection box type of the field. </summary>
    private bool HasDomainSource { get; }
    /// <summary>The options in the secret realm selection box are filtered by field type (alternative secret realm, material migration, consecration migration); non-secret fields are empty. </summary>
    public IReadOnlyList<ICascadingItem> DomainItems { get; }
    /// <summary>
    /// The selected item in the secret realm selection box is interchangeable with <see cref="TextValue"/>; the options only include real secret realms, and the secret realm source single option is selected according to the training plan.
    /// When the selection box provides an empty option, it will not be rewritten. When cleared, the clear button of the selection box directly writes back <see cref="TextValue"/>.
    /// </summary>
    public ICascadingItem? SelectedDomainItem
    {
        get => IsDomain ? TrainingGuideDomainOptions.Find(DomainItems, TextValue) : null;
        set
        {
            if (value?.Tag is not string tag || string.IsNullOrWhiteSpace(tag)) return;
            TextValue = tag;
        }
    }
    /// <summary>
    /// Whether "Designated Secret Realm" is selected when bringing the secret realm source. The null value may be following the training plan, or it may be that the designated secret realm has just been switched and has not yet been selected.
    /// So choose to save it separately and not infer it from the text.
    /// </summary>
    private bool _isManualDomain;
    /// <summary>Switch to the secret realm designated before following the training plan, and recover when switching back to the designated secret realm. </summary>
    private string _lastManualDomainName = string.Empty;
    /// <summary>
    /// The source of the secret realm is the following training plan: saved as an empty string. Only handles selection, the false written back by the radio button when another item is selected is ignored.
    /// </summary>
    public bool IsFollowTrainingPlan
    {
        get => !_isManualDomain;
        set
        {
            if (!value || !_isManualDomain) return;
            _lastManualDomainName = TextValue;
            _isManualDomain = false;
            TextValue = string.Empty;
            NotifyDomainSourceChanged();
        }
    }
    /// <summary>The source of the secret realm is the designated secret realm: the last designated secret realm is restored; if no secret realm is selected, the confirmation prompt will prompt for selection. </summary>
    public bool IsManualDomain
    {
        get => _isManualDomain;
        set
        {
            if (!value || _isManualDomain) return;
            _isManualDomain = true;
            TextValue = _lastManualDomainName;
            NotifyDomainSourceChanged();
        }
    }
    /// <summary>Explanation of the source of the secret realm: When following, explain how the program selects the secret realm, and when specifying, explain which types of secret realms are listed in the selection box. </summary>
    public string DomainSourceDescription => (_scalar.DomainPicker, _isManualDomain) switch
    {
        (TrainingGuideDomainOptions.MaterialOverflowPicker, false) => "Follow the training plan: choose Mastery or Martial Arts Secret Realm according to the improvement guide.",
        (TrainingGuideDomainOptions.MaterialOverflowPicker, true) => "Only the Secret Realm of Mastery and the Secret Realm of Martial Arts are listed.",
        (TrainingGuideDomainOptions.BlessingOverflowPicker, false) => "Follow the training plan: brush the promotion guide to develop the character and recommend the consecrated secret realm where the holy relic is located.",
        (TrainingGuideDomainOptions.BlessingOverflowPicker, true) => "Only consecrated mysteries are listed.",
        _ => string.Empty
    };
    /// <summary>The policy type allowed by the current task. </summary>
    public CombatStrategyKind AllowedStrategyKinds => _scalar.AllowedStrategyKinds;
    /// <summary>Whether it is a numeric input box. </summary>
    public bool IsNumber { get; }
    /// <summary>Whether it is a text input box. </summary>
    public bool IsText => _scalar.IsTextEditor && !IsNumber;
    /// <summary>Number lower limit; ultimately subject to capability Schema verification. </summary>
    public double Minimum { get; }
    /// <summary>Number upper limit; ultimately subject to capability Schema verification. </summary>
    public double Maximum { get; }
    /// <summary>Numerical edit draft. </summary>
    [ObservableProperty] private double _numberValue;
    /// <summary>Text or advanced JSON draft. </summary>
    public string TextValue
    {
        get => _scalar.TextValue;
        set
        {
            _scalar.TextValue = value;
            OnPropertyChanged();
            // The selected item in the secret realm selection box is converted by text, cleared or refreshed synchronously after selection.
            if (IsDomain) OnPropertyChanged(nameof(SelectedDomainItem));
        }
    }
    /// <summary>Switch draft. </summary>
    public bool BooleanValue { get => _scalar.BooleanValue; set { _scalar.BooleanValue = value; OnPropertyChanged(); } }
    /// <summary>Draft drop-down options. </summary>
    public string? SelectedChoice { get => _scalar.SelectedChoice; set { _scalar.SelectedChoice = value; OnPropertyChanged(); } }

    /// <summary>You can determine whether the input has been entered without parsing the draft, and switching lines will not lose the draft due to invalid JSON. </summary>
    internal bool HasInputChanges => IsResinUsage ? _scalar.HasResinChanges : IsObject ? Children.Any(child => child.HasInputChanges)
        : IsNumber ? !NumberValue.Equals(_initialNumber)
        : TextValue != _initialText || BooleanValue != _initialBoolean || SelectedChoice != _initialChoice;

    /// <summary> Check whether the parameter source is still the same as when the draft was opened to avoid overwriting inherited values ​​that were modified later. </summary>
    internal bool MatchesOriginalValue(JToken? value) => JToken.DeepEquals(_original, value);

    /// <summary>Generate the fields required by the old one-stop style based on capability parameters, and display complex objects recursively. </summary>
    public PuloniaOneDragonParameterFieldViewModel(string name, JObject schema, JToken? value,
        bool required = false, IResinSettingsDialogs? dialogs = null)
    {
        Name = name;
        // Combat object and other sub-settings come from strong type configuration. The key may be named by Pascal. First convert it to snake shape and then check the shared Chinese name.
        var displayKey = System.Text.Json.JsonNamingPolicy.SnakeCaseLower.ConvertName(name);
        DisplayName = schema.Value<string>("title") ?? PuloniaTaskFieldNames.GetDisplayName(displayKey);
        _original = value?.DeepClone();
        _scalar = new(name, schema, value, value is not null, required, dialogs);
        DomainItems = IsDomain ? TrainingGuideDomainOptions.ForPicker(_scalar.DomainPicker) : [];
        // Migration activity secret realm: Null value or the "Follow" option value of the old version means following the training plan, and the rest are designated secret realms
        HasDomainSource = IsDomain && TrainingGuideDomainOptions.HasTrainingPlanSource(_scalar.DomainPicker);
        _isManualDomain = HasDomainSource && !IsFollowTrainingPlanValue(TextValue);
        if (Resin is not null)
            Resin.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Resin.Value)) OnPropertyChanged(nameof(Resin)); };
        Description = schema.Value<string>("description") ?? (required ? "Please select or fill in this setting." : "Unmodified settings continue to use the values ​​from the parameter source.");
        _isArray = schema["type"] is JArray allowedTypes
            ? allowedTypes.Values<string>().Contains("array")
            : schema.Value<string>("type") == "array";
        Children = !IsResinUsage && schema["properties"] is JObject properties
            ? properties.Properties().Select(p => new PuloniaOneDragonParameterFieldViewModel(p.Name,
                (JObject)p.Value, value is JArray array && int.TryParse(p.Name, out var index) && index < array.Count
                    ? array[index] : (value as JObject)?[p.Name] ?? p.Value["default"], dialogs: dialogs)).ToArray() : [];
        var type = schema["type"] is JArray types ? types.Values<string>().FirstOrDefault(t => t != "null") : schema.Value<string>("type");
        IsNumber = _scalar.IsTextEditor && type is "integer" or "number";
        Minimum = schema.Value<double?>("minimum") ?? -double.MaxValue;
        Maximum = schema.Value<double?>("maximum") ?? double.MaxValue;
        NumberValue = _initialNumber = value?.Type is JTokenType.Integer or JTokenType.Float ? value.Value<double>() : 0;
        _initialText = TextValue;
        _initialBoolean = BooleanValue;
        _initialChoice = SelectedChoice;
    }

    /// <summary>The two single options and descriptions are refreshed after the source of the secret realm changes. </summary>
    private void NotifyDomainSourceChanged()
    {
        OnPropertyChanged(nameof(IsFollowTrainingPlan));
        OnPropertyChanged(nameof(IsManualDomain));
        OnPropertyChanged(nameof(DomainSourceDescription));
    }

    /// <summary>
    /// Whether the saved value of the Migration Activity Secret Realm represents following the training plan: a null value, or the "Follow" option value saved in the selection box of the old version (consistent with the reading rules of the physical strength plan).
    /// </summary>
    /// <param name="value">The name of the saved secret. </param>
    /// <returns>Return true when following the training plan. </returns>
    private static bool IsFollowTrainingPlanValue(string? value)
        => string.IsNullOrWhiteSpace(value)
           || value == TrainingGuideDomainOptions.FollowTrainingPlanOption
           || value == AutoDomainTask.TrainingGuideOption;

    /// <summary>Returns the changed value; unedited fields retain their original null, missing fields, and JSON types. </summary>
    /// <exception cref="FormatException">The input is invalid. For example, "Specified Secret Realm" is selected for the Secret Realm of the Migration Event but no Secret Realm is selected. </exception>
    public JToken? BuildValue()
    {
        // When the secret realm is specified but not selected, it cannot be saved as an empty string, otherwise it will be regarded as following the training plan.
        if (IsSourcedDomain && _isManualDomain && string.IsNullOrWhiteSpace(TextValue))
            throw new FormatException($"Please select '{DisplayName}' or follow the training plan instead.");
        if (IsResinUsage) return _scalar.HasResinChanges ? _scalar.BuildValue() : _original?.DeepClone();
        if (IsObject)
        {
            if (Children.All(child => !child.HasChanges())) return _original?.DeepClone();
            if (_isArray) return new JArray(Children.Select(child => child.BuildValue() ?? JValue.CreateNull()));
            var result = _original is JObject original ? (JObject)original.DeepClone() : new JObject();
            foreach (var child in Children)
            {
                // The default value added during display is only used for input prompts and cannot be overwritten due to changes in sibling fields.
                if (!child.HasChanges()) continue;
                var value = child.BuildValue();
                if (value is not null) result[child.Name] = value;
            }
            return result;
        }
        if (IsNumber)
        {
            if (NumberValue.Equals(_initialNumber)) return _original?.DeepClone();
            if (!double.IsFinite(NumberValue)) throw new FormatException($"'{DisplayName}' must be a valid number.");
            _scalar.TextValue = NumberValue.ToString("R", CultureInfo.InvariantCulture);
        }
        else if (TextValue == _initialText && BooleanValue == _initialBoolean && SelectedChoice == _initialChoice)
            return _original?.DeepClone();
        // Optional options and numbers that are missing by default should not be overwritten simply by opening the card.
        if (_original is null && (IsChoice && SelectedChoice is null || IsText && TextValue.Length == 0)) return null;
        return _scalar.BuildValue();
    }

    /// <summary> Determine whether the field has changed, for one-time submission of changed fields. </summary>
    public bool HasChanges() => !JToken.DeepEquals(_original, BuildValue());
}
