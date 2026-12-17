using BetterGenshinImpact.GameTask.AutoFight.Model;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Windows;

/// <summary>
/// A single character macro in the one-click macro configuration window is used when editing and converted back to <see cref="AvatarMacro"/> when saving.
/// </summary>
public partial class AvatarMacroItemViewModel : ObservableObject
{
    /// <summary>
    /// The character name matches the recognition result of the character in battle and is not allowed to be modified in the interface.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Macro 1 script
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConfigured))]
    private string _scriptContent1;

    /// <summary>
    /// Macro 2 script
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConfigured))]
    private string _scriptContent2;

    /// <summary>
    /// Macro 3 script
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConfigured))]
    private string _scriptContent3;

    /// <summary>
    /// Macro 4 script
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConfigured))]
    private string _scriptContent4;

    /// <summary>
    /// Macro 5 script
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConfigured))]
    private string _scriptContent5;

    /// <summary>
    /// The macro number used by the character (1~5), 0 means using the default combat macro number
    /// </summary>
    [ObservableProperty]
    private int _macroPriority;

    /// <summary>
    /// Whether at least one macro is configured for marking in the role list
    /// </summary>
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ScriptContent1)
        || !string.IsNullOrWhiteSpace(ScriptContent2)
        || !string.IsNullOrWhiteSpace(ScriptContent3)
        || !string.IsNullOrWhiteSpace(ScriptContent4)
        || !string.IsNullOrWhiteSpace(ScriptContent5);

    /// <summary>
    /// Create edit items from role macros in configuration files
    /// </summary>
    /// <param name="macro">Role macros in configuration file</param>
    public AvatarMacroItemViewModel(AvatarMacro macro)
    {
        // When null is explicitly written in JSON, it will be treated as an empty string.
        Name = macro.Name ?? string.Empty;
        _scriptContent1 = macro.ScriptContent1 ?? string.Empty;
        _scriptContent2 = macro.ScriptContent2 ?? string.Empty;
        _scriptContent3 = macro.ScriptContent3 ?? string.Empty;
        _scriptContent4 = macro.ScriptContent4 ?? string.Empty;
        _scriptContent5 = macro.ScriptContent5 ?? string.Empty;
        // Illegal numbers are treated as default numbers according to runtime logic.
        _macroPriority = macro.IsValidMacroPriority() ? macro.MacroPriority : 0;
    }

    /// <summary>
    /// Get macro script by number
    /// </summary>
    /// <param name="index">Macro number (1~5) </param>
    public string GetScriptContent(int index)
    {
        return index switch
        {
            1 => ScriptContent1,
            2 => ScriptContent2,
            3 => ScriptContent3,
            4 => ScriptContent4,
            5 => ScriptContent5,
            _ => string.Empty
        };
    }

    /// <summary>
    /// Convert to role macro for saving, script removes leading and trailing whitespace
    /// </summary>
    public AvatarMacro ToModel()
    {
        return new AvatarMacro
        {
            Name = Name,
            ScriptContent1 = ScriptContent1.Trim(),
            ScriptContent2 = ScriptContent2.Trim(),
            ScriptContent3 = ScriptContent3.Trim(),
            ScriptContent4 = ScriptContent4.Trim(),
            ScriptContent5 = ScriptContent5.Trim(),
            MacroPriority = MacroPriority
        };
    }
}
