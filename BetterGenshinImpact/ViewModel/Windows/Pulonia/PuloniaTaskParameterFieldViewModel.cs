using BetterGenshinImpact.GameTask.AutoFight.Strategy;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.GameTask.Common.Resin;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.ViewModel.Resin;
using CommunityToolkit.Mvvm.ComponentModel;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.Windows.Pulonia;

/// <summary>
/// The type of editor used for the parameter field.
/// </summary>
public enum PuloniaTaskParameterEditorKind
{
    /// <summary>
    /// Single line text editor.
    /// </summary>
    Text,

    /// <summary>
    /// Boolean switch editor.
    /// </summary>
    Boolean,

    /// <summary>
    /// Fixed options editor.
    /// </summary>
    Choice,

    /// <summary>Unified combat strategy selector. </summary>
    CombatStrategy,

    /// <summary>The secret realm cascade selection box only lists the secret realms that can be manually brushed, and the value is the name of the secret realm. </summary>
    Domain,

    /// <summary>Public resin entrance card, replace the nested object as a whole after confirmation. </summary>
    ResinUsage,

    /// <summary>
    /// JSON array or object editor.
    /// </summary>
    Json
}

/// <summary>
/// Convert a property of the Pulonia parameter schema into a bindable, verifiable edit field.
/// </summary>
public partial class PuloniaTaskParameterFieldViewModel : ObservableObject
{
    /// <summary>
    /// Parameter names in Schema.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// The parameter name displayed to the user.
    /// </summary>
    public string DisplayName { get; }

    /// <summary>
    /// Parameter description displayed to users.
    /// </summary>
    public string Description { get; }

    /// <summary>
    /// The type of editor used by the current field.
    /// </summary>
    public PuloniaTaskParameterEditorKind EditorKind { get; }

    /// <summary>
    /// Fixed options list.
    /// </summary>
    public IReadOnlyList<string> Choices { get; }

    /// <summary>
    /// Whether the field is required.
    /// </summary>
    public bool IsRequired { get; }

    /// <summary>
    /// Display name and required tags.
    /// </summary>
    public string DisplayLabel => IsRequired ? DisplayName + " *" : DisplayName;

    /// <summary>
    /// Whether to show a normal text editor.
    /// </summary>
    public bool IsTextEditor => EditorKind == PuloniaTaskParameterEditorKind.Text;

    /// <summary>
    /// Whether to show the boolean switch editor.
    /// </summary>
    public bool IsBooleanEditor => EditorKind == PuloniaTaskParameterEditorKind.Boolean;

    /// <summary>Whether to display the unified combat strategy selector. </summary>
    public bool IsCombatStrategyEditor => EditorKind == PuloniaTaskParameterEditorKind.CombatStrategy;
    /// <summary>Whether to display the secret realm cascading selection box. </summary>
    public bool IsDomainEditor => EditorKind == PuloniaTaskParameterEditorKind.Domain;
    /// <summary>The option list type of the secret realm selection box (see TrainingGuideDomainOptions); non-mysterious realm fields are null. </summary>
    public string? DomainPicker { get; }
    /// <summary>Whether to use the resin inlet, other scalars and the JSON editor will not be displayed. </summary>
    public bool IsResinUsageEditor => EditorKind == PuloniaTaskParameterEditorKind.ResinUsage;
    /// <summary>Independent draft entry for resin fields, non-resin fields are null. </summary>
    public ResinUsageEntryViewModel? Resin { get; }
    /// <summary>The initial resin settings after parsing, used to keep missing, null and formatted original values ​​from overwriting. </summary>
    private readonly ResinUsage? _initialResin;
    /// <summary> Whether the resin value has undergone structural changes compared to the initial draft. </summary>
    internal bool HasResinChanges => Resin is not null && Resin.Value != _initialResin;
    /// <summary>The strategy type that can be used by the current task. </summary>
    public CombatStrategyKind AllowedStrategyKinds { get; }

    /// <summary> Whether to display the fixed options editor. </summary>
    public bool IsChoiceEditor => EditorKind == PuloniaTaskParameterEditorKind.Choice;

    /// <summary>
    /// Whether to display the multi-line JSON editor.
    /// </summary>
    public bool IsJsonEditor => EditorKind == PuloniaTaskParameterEditorKind.Json;

    /// <summary>
    /// Main JSON types allowed for fields.
    /// </summary>
    private readonly string _valueType;

    /// <summary>
    /// Whether the field allows explicit nulls.
    /// </summary>
    private readonly bool _isNullable;

    /// <summary>
    /// The capability defines whether a default value for this field is provided.
    /// </summary>
    private readonly bool _hasDefaultValue;

    /// <summary>
    /// Default value for field in capability definition to save only true coverage.
    /// </summary>
    private readonly JToken? _defaultValue;

    /// <summary>The original JSON corresponding to the enumeration display value prevents the integer enumeration from becoming a string after editing. </summary>
    private readonly IReadOnlyDictionary<string, JToken> _choiceValues;

    /// <summary>
    /// Text, numeric or JSON edit content.
    /// </summary>
    [ObservableProperty]
    private string _textValue = string.Empty;

    /// <summary>
    /// Boolean edit content.
    /// </summary>
    [ObservableProperty]
    private bool _booleanValue;

    /// <summary>
    /// Fixed option to edit content.
    /// </summary>
    [ObservableProperty]
    private string? _selectedChoice;

    /// <summary>
    /// Create edit fields based on field schema and capability defaults.
    /// </summary>
    public PuloniaTaskParameterFieldViewModel(string name, JObject schema, JToken? defaultValue,
        bool hasDefaultValue, bool isRequired, IResinSettingsDialogs? dialogs = null)
    {
        Name = name;
        DisplayName = PuloniaTaskFieldNames.GetDisplayName(name);
        Description = GetDescription(name);
        IsRequired = isRequired;
        _hasDefaultValue = hasDefaultValue;
        _defaultValue = defaultValue?.DeepClone();
        if (ResinUsageViewModelSupport.GetTask(schema.Value<string>("x-resin-usage")) is { } task)
        {
            // The fields come from the static Schema factory rather than DI; explicit services take precedence, and static containers are only tried in real applications. If they cannot be obtained, the summary can still be displayed.
            Resin = new(task.Name, task.Capability, ResinUsageViewModelSupport.Read(defaultValue, task.Capability),
                ResinUsageViewModelSupport.ResolveDialogs(dialogs));
            _initialResin = Resin.Value;
            Resin.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Resin.Value)) OnPropertyChanged(nameof(Resin)); };
        }

        var types = schema["type"] is JArray typeArray
            ? typeArray.Values<string>().Where(type => type is not null).Cast<string>().ToList()
            : [schema.Value<string>("type") ?? "string"];
        _isNullable = types.Contains("null", StringComparer.Ordinal);
        _valueType = types.FirstOrDefault(type => type != "null") ?? "string";
        _choiceValues = schema["enum"] is JArray choices
            ? choices.ToDictionary(choice => choice.Type == JTokenType.String ? choice.Value<string>()! : choice.ToString(Formatting.None), choice => choice.DeepClone(), StringComparer.Ordinal)
            : new Dictionary<string, JToken>();
        Choices = _choiceValues.Keys.ToArray();
        AllowedStrategyKinds = (CombatStrategyKind)(schema.Value<int?>("x-combat-strategy-kinds") ?? (int)CombatStrategyKind.WithoutCombo);
        var isCombatStrategy = System.Text.Json.JsonNamingPolicy.SnakeCaseLower.ConvertName(name) is "strategy_name" or "combat_strategy_path";
        // The secret selection box is enabled by the interface Schema tag, and the tag value is of option list type; the value is still stored in TextValue as an ordinary string.
        DomainPicker = schema["x-domain-picker"] is JValue { Type: JTokenType.String } picker ? picker.Value<string>() : null;
        var isDomain = DomainPicker is not null;
        EditorKind = Resin is not null ? PuloniaTaskParameterEditorKind.ResinUsage : isCombatStrategy ? PuloniaTaskParameterEditorKind.CombatStrategy
            : isDomain ? PuloniaTaskParameterEditorKind.Domain : Choices.Count > 0
            ? PuloniaTaskParameterEditorKind.Choice
            : _valueType switch
            {
                "boolean" => PuloniaTaskParameterEditorKind.Boolean,
                "array" or "object" => PuloniaTaskParameterEditorKind.Json,
                _ => PuloniaTaskParameterEditorKind.Text
            };

        if (IsResinUsageEditor) return;
        var initialValue = defaultValue ?? JValue.CreateNull();
        if (EditorKind == PuloniaTaskParameterEditorKind.Boolean)
            BooleanValue = initialValue.Value<bool?>() ?? false;
        else if (EditorKind == PuloniaTaskParameterEditorKind.Choice)
            SelectedChoice = initialValue.Type == JTokenType.String ? initialValue.Value<string>() : initialValue.ToString(Formatting.None);
        else if (EditorKind == PuloniaTaskParameterEditorKind.Json)
            TextValue = initialValue.Type == JTokenType.Null
                ? (_valueType == "array" ? "[]" : "{}")
                : initialValue.ToString(Formatting.Indented);
        else
            TextValue = FormatScalar(initialValue);
    }

    /// <summary>
    /// Convert the current edit content to a parameter value that retains JSON type.
    /// </summary>
    public JToken BuildValue()
    {
        if (Resin is not null)
            return HasResinChanges ? JObject.Parse(SoloTaskJson.Serialize(Resin.Value)) : _defaultValue?.DeepClone() ?? JValue.CreateNull();
        if (EditorKind == PuloniaTaskParameterEditorKind.Boolean)
            return new JValue(BooleanValue);
        if (EditorKind == PuloniaTaskParameterEditorKind.Choice)
        {
            if (SelectedChoice is null)
                throw new FormatException($"Please select '{DisplayName}'.");
            return _choiceValues.TryGetValue(SelectedChoice, out var choice)
                ? choice.DeepClone() : throw new FormatException($"'{DisplayName}' is not among the allowed options.");
        }
        if (EditorKind == PuloniaTaskParameterEditorKind.Json)
        {
            JToken value;
            try
            {
                value = JToken.Parse(TextValue);
            }
            catch (JsonReaderException ex)
            {
                throw new FormatException($"'{DisplayName}' is not a valid JSON: {ex.Message}", ex);
            }

            // Explicit null of a nullable collection is different from empty arrays and empty objects, retaining the JSON type entered by the user.
            if (_isNullable && value.Type == JTokenType.Null)
                return value;

            if (_valueType == "array" && value is not JArray || _valueType == "object" && value is not JObject)
                throw new FormatException($"'{DisplayName}' must be JSON {_valueType}.");
            return value;
        }

        if (_isNullable && string.IsNullOrWhiteSpace(TextValue))
            return JValue.CreateNull();
        if (_valueType == "integer")
        {
            if (!long.TryParse(TextValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var integer))
                throw new FormatException($"'{DisplayName}' must be an integer.");
            return new JValue(integer);
        }
        if (_valueType == "number")
        {
            if (!decimal.TryParse(TextValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
                throw new FormatException($"'{DisplayName}' must be a number.");
            return new JValue(number);
        }
        if (IsRequired && string.IsNullOrWhiteSpace(TextValue))
            throw new FormatException($"'{DisplayName}' cannot be empty.");
        return new JValue(TextValue);
    }

    /// <summary>
    /// Determine whether the current value needs to be explicitly overwritten and saved as a node.
    /// </summary>
    public bool ShouldPersist(JToken value)
    {
        if (IsResinUsageEditor && !HasResinChanges) return false;
        if (_hasDefaultValue)
            return !JToken.DeepEquals(_defaultValue, value);
        return IsRequired || value.Type != JTokenType.Null;
    }

    /// <summary>
    /// Format a scalar default value as text independent of the current locale.
    /// </summary>
    private static string FormatScalar(JToken value)
    {
        if (value.Type == JTokenType.Null)
            return string.Empty;
        if (value.Type is JTokenType.Integer or JTokenType.Float)
            return Convert.ToString(((JValue)value).Value, CultureInfo.InvariantCulture) ?? string.Empty;
        return value.Value<string>() ?? string.Empty;
    }

    /// <summary>
    /// Returns a brief description of the currently accessed parameters.
    /// </summary>
    private static string GetDescription(string name) => name switch
    {
        "settings" => "The settings JSON object passed to the JS project.",
        "party_name" => "Leave blank to specify no fixed team.",
        "skip_party_switch" => "When enabled, automatic team switching will not be performed.",
        "auto_pick_enabled" => "Enable automatic pickup triggers during runtime.",
        "auto_fight_enabled" => "Allows automatic combat when encountering enemies along the route.",
        "auto_skip_enabled" => "Allows automatic dialogue skipping during routing.",
        "with_delay" => "Play back according to the delay rhythm in the recorded file.",
        "file_name" => "For example, cmd.exe, powershell.exe, or an executable file path.",
        "arguments" => "填写 JSON 字符串数组，例如 [\"/d\", \"/c\", \"echo hello\"]。",
        "working_directory" => "Optional; when left blank uses the BetterGI program directory.",
        "operation" => "Must be a stable operation name explicitly registered in the current process.",
        "values" => "Fill in the JSON array of numbers.",
        "delay_milliseconds" => "Used for delayed execution; current example allows 0-600000.",
        "country" => "Select the country to which the mission will go.",
        _ => "Parameter key:" + name
    };
}
