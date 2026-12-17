using System;
using System.Collections.Generic;
using System.Linq;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.ViewModel.Pages.Pulonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.Windows.Pulonia;

/// <summary>
/// A single line in the shared settings editor: name and description, controls selected at the edit prompt, source, and revert inheritance.
/// User input is immediately given to the editor for writing; it is not written back when refreshing from the model.
/// </summary>
public partial class PuloniaSharedSettingRowViewModel : ObservableObject
{
    /// The editor to which <summary> belongs. </summary>
    private readonly PuloniaSharedSettingsEditorViewModel _owner;

    /// <summary>The display value is being refreshed from the model, and attribute changes during this period are not written back. </summary>
    private bool _isLoading;

    /// <summary>The latest value read from the model, used to avoid repeated writing and interrupting input. </summary>
    private JToken _loadedValue = JValue.CreateNull();

    /// <summary>Setting item definition. </summary>
    public PuloniaSettingDefinition Definition { get; }

    /// <summary>Set item ID. </summary>
    public string Key => Definition.Key;

    /// <summary>Name. </summary>
    public string DisplayName => Definition.DisplayName;

    /// <summary>Description. </summary>
    public string Description => Definition.Description;

    /// <summary>Is there any explanation? </summary>
    public bool HasDescription => !string.IsNullOrEmpty(Definition.Description);

    /// <summary>Numeric unit. </summary>
    public string Unit => Definition.Unit ?? string.Empty;

    /// <summary>Whether to display the unit. </summary>
    public bool HasUnit => !string.IsNullOrEmpty(Definition.Unit);

    /// The category name of <summary> is displayed in the search results. </summary>
    public string CategoryName { get; }

    /// <summary>Whether it is an advanced setting item. </summary>
    public bool IsAdvanced => Definition.IsAdvanced;

    /// <summary>Switch control. </summary>
    public bool IsBoolean => Definition.Editor == PuloniaSettingEditorKind.Boolean;

    /// <summary>Text control. </summary>
    public bool IsText => Definition.Editor == PuloniaSettingEditorKind.Text;

    /// <summary>Numeric control (integer or decimal). </summary>
    public bool IsNumber => Definition.Editor is PuloniaSettingEditorKind.Integer or PuloniaSettingEditorKind.Number;

    /// <summary>The number of decimal places allowed for numeric controls. </summary>
    public int MaxDecimalPlaces => Definition.Editor == PuloniaSettingEditorKind.Integer ? 0 : 3;

    /// <summary>Drop-down option control. </summary>
    public bool IsChoice => Definition.Editor == PuloniaSettingEditorKind.Choice;

    /// <summary>Battle strategy selector. </summary>
    public bool IsCombatStrategy => Definition.Editor == PuloniaSettingEditorKind.CombatStrategy;

    /// <summary>Special editing entrance for route CD. </summary>
    public bool IsRouteCooldown => Definition.Editor == PuloniaSettingEditorKind.RouteCooldown;

    /// <summary>Fixed options. </summary>
    public IReadOnlyList<PuloniaSettingChoice> Choices => Definition.Choices;

    /// <summary>Switch value. </summary>
    [ObservableProperty] private bool _boolValue;

    /// <summary>Text value. </summary>
    [ObservableProperty] private string _textValue = string.Empty;

    /// <summary>Numeric value; empty means not filled in (only empty numbers are valid). </summary>
    [ObservableProperty] private double? _numberValue;

    /// <summary>Selected option. </summary>
    [ObservableProperty] private PuloniaSettingChoice? _selectedChoice;

    /// <summary>Battle strategy name. </summary>
    [ObservableProperty] private string _strategyValue = string.Empty;

    /// <summary>Short text for the current value, for items such as Route CD that do not have inline editing (Route CD displays a rule summary, such as "Automatic recognition" "Daily 04:00"). </summary>
    [ObservableProperty] private string _valueText = string.Empty;

    /// <summary>Source text; the interface only displays the source icon, the text is placed in the hover description, and the route CD window also uses it to describe the configuration source. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SourceToolTip))]
    private string _sourceText = string.Empty;

    /// <summary>Source type, determines the source icon. </summary>
    [ObservableProperty] private PuloniaSharedSettingSourceKind _sourceKind;

    /// The origin of the <summary> value (hover description). </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHistory), nameof(SourceToolTip))]
    private string _historyText = string.Empty;

    /// <summary>Hover description of the source icon: source text, with values ​​for each layer of the setting chain attached to the node. </summary>
    public string SourceToolTip => string.IsNullOrEmpty(HistoryText)
        ? "source:" + SourceText
        : "source:" + SourceText + "The origin of the \n\n value: \n" + HistoryText;

    /// <summary>The editing object itself overrides this item. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReset))]
    private bool _isOverridden;

    /// <summary>The overwritten value is the same as the value after restoring inheritance. </summary>
    [ObservableProperty] private bool _isSameAsInherited;

    /// <summary>Editable according to dependency conditions. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReset))]
    private bool _isEditable = true;

    /// <summary>The reason why it cannot be edited. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDisabledReason))]
    private string? _disabledReason;

    /// <summary>Whether to display the reason why it cannot be edited. </summary>
    public bool HasDisabledReason => !string.IsNullOrEmpty(DisabledReason);

    /// <summary>Whether there is a value source that can be hovered over to view. </summary>
    public bool HasHistory => !string.IsNullOrEmpty(HistoryText);

    /// <summary>Restore button description: Restore inheritance on the node, remove in the plan. </summary>
    public string ResetToolTip => _owner.ShowsInheritance ? "Restore inheritance (remove this modification of this node)" : "Remove this item from the plan";

    /// <summary>Cross-item constraints or format prompts. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWarning))]
    private string? _warning;

    /// <summary>Is there any prompt? </summary>
    public bool HasWarning => !string.IsNullOrEmpty(Warning);

    /// <summary>Whether inheritance can be restored. </summary>
    public bool CanReset => IsOverridden && _owner.IsEditable;

    /// <summary>Create a row. </summary>
    internal PuloniaSharedSettingRowViewModel(PuloniaSharedSettingsEditorViewModel owner, PuloniaSettingDefinition definition,
        string categoryName)
    {
        _owner = owner;
        Definition = definition;
        CategoryName = categoryName;
    }

    /// <summary>The current value read from the model. </summary>
    internal JToken LoadedValue => _loadedValue;

    /// <summary>
    /// Refresh the display from the model; do not change the control when the value is the same as last time to avoid interrupting ongoing input.
    /// </summary>
    internal void Load(JToken value, string source, PuloniaSharedSettingSourceKind sourceKind, bool overridden,
        bool sameAsInherited, string history)
    {
        SourceText = source;
        SourceKind = sourceKind;
        IsOverridden = overridden;
        IsSameAsInherited = overridden && sameAsInherited;
        HistoryText = history;
        OnPropertyChanged(nameof(CanReset));
        if (JToken.DeepEquals(_loadedValue, value))
            return;
        _loadedValue = value.DeepClone();
        _isLoading = true;
        try
        {
            ValueText = PuloniaSharedSettingText.Format(Key, value);
            switch (Definition.Editor)
            {
                case PuloniaSettingEditorKind.Boolean:
                    BoolValue = value.Type == JTokenType.Boolean && value.Value<bool>();
                    break;
                case PuloniaSettingEditorKind.Integer or PuloniaSettingEditorKind.Number:
                    NumberValue = value.Type is JTokenType.Integer or JTokenType.Float ? value.Value<double>() : null;
                    break;
                case PuloniaSettingEditorKind.Choice:
                    SelectedChoice = Choices.FirstOrDefault(choice => JToken.DeepEquals(choice.Value, value));
                    break;
                case PuloniaSettingEditorKind.CombatStrategy:
                    StrategyValue = value.Type == JTokenType.String ? value.Value<string>()! : string.Empty;
                    break;
                case PuloniaSettingEditorKind.Text:
                    TextValue = value.Type == JTokenType.String ? value.Value<string>()! : string.Empty;
                    break;
            }
        }
        finally
        {
            _isLoading = false;
        }
    }

    /// <summary>The switch changes and is written. </summary>
    partial void OnBoolValueChanged(bool value) => Commit(new JValue(value));

    /// <summary>The option changes are written. </summary>
    partial void OnSelectedChoiceChanged(PuloniaSettingChoice? value)
    {
        if (value is not null)
            Commit(value.Value);
    }

    /// <summary>Combat strategy changes are written immediately. </summary>
    partial void OnStrategyValueChanged(string value) => Commit(new JValue(value ?? string.Empty));

    /// <summary>The text is written verbatim; null is written when items that allow null are cleared. </summary>
    partial void OnTextValueChanged(string value)
        => Commit(string.IsNullOrEmpty(value) && AllowsNull() ? JValue.CreateNull() : new JValue(value ?? string.Empty));

    /// <summary>Write when the number changes; if it is not filled in, only the empty items can be written as null, and the other items will keep their original values ​​and prompt. </summary>
    partial void OnNumberValueChanged(double? value)
    {
        if (_isLoading)
            return;
        if (value is null)
        {
            if (AllowsNull())
                Commit(JValue.CreateNull());
            else
                Warning = "Please fill in the value, empty value will not take effect.";
            return;
        }
        Commit(Definition.Editor == PuloniaSettingEditorKind.Integer
            ? new JValue((long)Math.Round(value.Value))
            : new JValue(value.Value));
    }

    /// <summary>Restore inheritance (remove this item in the plan). </summary>
    [RelayCommand]
    private void Reset() => _owner.Reset(this);

    /// <summary>Open the route CD editing window. </summary>
    [RelayCommand]
    private void EditRouteCooldown() => _owner.EditRouteCooldown(this);

    /// <summary>Whether the value type allows null. </summary>
    private bool AllowsNull()
        => Definition.ValueSchema["type"] is JArray types && types.Values<string>().Contains("null");

    /// <summary> Pass user input to the editor; do not write during refresh or when the value has not changed. </summary>
    private void Commit(JToken value)
    {
        if (_isLoading || JToken.DeepEquals(_loadedValue, value))
            return;
        _loadedValue = value.DeepClone();
        ValueText = PuloniaSharedSettingText.Format(Key, value);
        _owner.Commit(this, value);
    }
}
