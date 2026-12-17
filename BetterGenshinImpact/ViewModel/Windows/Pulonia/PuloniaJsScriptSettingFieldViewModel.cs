using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.Json;
using BetterGenshinImpact.Model;
using CommunityToolkit.Mvvm.ComponentModel;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.Windows.Pulonia;

/// <summary>
/// Convert existing JS script settings_ui configuration items into new bindable task form fields.
/// </summary>
public partial class PuloniaJsScriptSettingFieldViewModel : ObservableObject
{
    /// <summary>
    /// The setting key name read by the script.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// The field name displayed to the user.
    /// </summary>
    public string Label { get; }

    /// <summary>
    /// The control type declared in settings_ui.
    /// </summary>
    public string Type { get; }

    /// <summary>
    /// Candidate values ​​for the radio field.
    /// </summary>
    public IReadOnlyList<string> Options { get; }

    /// <summary>
    /// Two levels of candidate values ​​for a cascading selection field.
    /// </summary>
    public Dictionary<string, List<string>>? CascadeOptions { get; }

    /// <summary>
    /// Candidates for multi-select fields.
    /// </summary>
    public ObservableCollection<PuloniaJsScriptSettingOptionViewModel> MultiOptions { get; } = [];

    /// <summary>
    /// Whether the current field is only used to separate content.
    /// </summary>
    public bool IsSeparator => Type == "separator";

    /// <summary>
    /// Whether the current field uses a text input box.
    /// </summary>
    public bool IsTextInput => Type == "input-text";

    /// <summary>
    /// Whether the current field uses a radio drop-down box.
    /// </summary>
    public bool IsSelect => Type == "select";

    /// <summary>
    /// Whether the current field uses a boolean switch.
    /// </summary>
    public bool IsCheckbox => Type == "checkbox";

    /// <summary>
    /// Whether the current field uses a multi-select list.
    /// </summary>
    public bool IsMultiCheckbox => Type == "multi-checkbox";

    /// <summary>
    /// Whether the current field uses the project's existing cascading select controls.
    /// </summary>
    public bool IsCascadeSelect => Type == "cascade-select";

    /// <summary>
    /// Whether the current field is a type supported by the existing script settings protocol.
    /// </summary>
    public bool IsSupported => IsSeparator || IsTextInput || IsSelect || IsCheckbox || IsMultiCheckbox
                               || IsCascadeSelect;

    /// <summary>
    /// Text input value.
    /// </summary>
    [ObservableProperty]
    private string _textValue = string.Empty;

    /// <summary>
    /// Single or cascading selection values.
    /// </summary>
    [ObservableProperty]
    private string? _selectedValue;

    /// <summary>
    /// Boolean switch value.
    /// </summary>
    [ObservableProperty]
    private bool _booleanValue;

    /// <summary>
    /// Whether the field already has a default value or a user-entered value; unvalued fields will not be written to settings for no reason.
    /// </summary>
    private bool _hasValue;

    /// <summary>
    /// When initializing the default value, avoid misjudging the initial value of the control as user input.
    /// </summary>
    private bool _isInitializing = true;

    /// <summary>
    /// Create an editable field from the project's existing SettingItem model; the saved value takes precedence over the default value declared in settings_ui.
    /// </summary>
    /// Setting items declared in <param name="item">settings_ui. </param>
    /// <param name="savedValue">The saved setting value in the task; when empty or JSON null, the default value is used. </param>
    public PuloniaJsScriptSettingFieldViewModel(SettingItem item, JToken? savedValue = null)
    {
        Name = item.Name;
        Label = item.Label;
        Type = item.Type;
        Options = item.Options ?? [];
        CascadeOptions = item.CascadeOptions;

        // JValue implements IConvertible, and JArray implements IEnumerable, which can directly reuse the string and list conversion of default values.
        var defaultValue = savedValue is null || savedValue.Type == JTokenType.Null ? item.Default : savedValue;
        _hasValue = defaultValue is not null || IsMultiCheckbox;
        if (IsTextInput)
            _textValue = ConvertDefaultToString(defaultValue);
        else if (IsSelect || IsCascadeSelect)
            _selectedValue = defaultValue is null ? null : ConvertDefaultToString(defaultValue);
        else if (IsCheckbox)
            _booleanValue = bool.TryParse(ConvertDefaultToString(defaultValue), out var value) && value;
        else if (IsMultiCheckbox)
        {
            var selectedValues = ReadStringList(defaultValue);
            foreach (var option in Options)
                MultiOptions.Add(new PuloniaJsScriptSettingOptionViewModel(option, selectedValues.Contains(option)));
        }
        _isInitializing = false;
    }

    /// <summary>
    /// Recording this setting requires writing the results after the text has been edited.
    /// </summary>
    partial void OnTextValueChanged(string value)
    {
        if (!_isInitializing)
            _hasValue = true;
    }

    /// <summary>
    /// Recording this setting after a selection change requires writing the results.
    /// </summary>
    partial void OnSelectedValueChanged(string? value)
    {
        if (!_isInitializing)
            _hasValue = value is not null;
    }

    /// <summary>
    /// Logging this setting after a switch change requires writing the results.
    /// </summary>
    partial void OnBooleanValueChanged(bool value)
    {
        if (!_isInitializing)
            _hasValue = true;
    }

    /// <summary>
    /// Converts the current form value to a JSON value in the script's runtime settings; returns empty for no value or delimited items.
    /// </summary>
    public JToken? BuildValue()
    {
        if (!IsSupported || IsSeparator || string.IsNullOrWhiteSpace(Name))
            return null;
        if (IsMultiCheckbox)
            return new JArray(MultiOptions.Where(option => option.IsSelected).Select(option => option.Value));
        if (!_hasValue)
            return null;
        if (IsCheckbox)
            return new JValue(BooleanValue);
        if (IsSelect || IsCascadeSelect)
            return SelectedValue is null ? null : new JValue(SelectedValue);
        return new JValue(TextValue);
    }

    /// <summary>
    /// Stable conversion of default values ​​produced by System.Text.Json deserialization to strings.
    /// </summary>
    private static string ConvertDefaultToString(object? value)
    {
        return value switch
        {
            null => string.Empty,
            JsonElement element when element.ValueKind == JsonValueKind.String => element.GetString() ?? string.Empty,
            JsonElement element => element.ToString(),
            _ => Convert.ToString(value) ?? string.Empty
        };
    }

    /// <summary>
    /// Read the string array default value of a multi-select field.
    /// </summary>
    private static HashSet<string> ReadStringList(object? value)
    {
        if (value is JsonElement { ValueKind: JsonValueKind.Array } element)
        {
            return element.EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.String)
                .Select(item => item.GetString())
                .Where(item => item is not null)
                .Cast<string>()
                .ToHashSet(StringComparer.Ordinal);
        }
        if (value is IEnumerable enumerable and not string)
        {
            return enumerable.Cast<object?>()
                .Select(ConvertDefaultToString)
                .ToHashSet(StringComparer.Ordinal);
        }
        return [];
    }
}
