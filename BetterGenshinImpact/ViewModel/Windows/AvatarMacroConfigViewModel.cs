using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.AutoFight;
using BetterGenshinImpact.GameTask.AutoFight.Model;
using BetterGenshinImpact.GameTask.AutoFight.Script;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.Service.I18n;
using BetterGenshinImpact.View.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace BetterGenshinImpact.ViewModel.Windows;

/// <summary>
/// One-click macro configuration window: edit macro scripts and macro numbers in User/avatar_macro.json by role
/// </summary>
public partial class AvatarMacroConfigViewModel : ViewModel
{
    /// <summary>
    /// Request to close the window, the parameter is the dialog box result
    /// </summary>
    public event Action<bool?>? CloseRequested;

    /// <summary>
    /// One-click macro configuration file path
    /// </summary>
    private readonly string _jsonPath;

    /// <summary>
    /// All character macros will be written back in this order when saving.
    /// </summary>
    private readonly List<AvatarMacroItemViewModel> _allAvatars;

    /// <summary>
    /// Role list filtered by search text
    /// </summary>
    public ObservableCollection<AvatarMacroItemViewModel> FilteredAvatars { get; } = [];

    /// <summary>
    /// Macro number drop-down option, 0 means use the default combat macro number
    /// </summary>
    public List<KeyValuePair<int, string>> MacroPriorityOptions { get; }

    /// <summary>
    /// Role search text
    /// </summary>
    [ObservableProperty]
    private string _searchText = string.Empty;

    /// <summary>
    /// The currently edited role
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedAvatar))]
    private AvatarMacroItemViewModel? _selectedAvatar;

    /// <summary>
    /// Currently displayed macro tab index (0~4 corresponds to macros 1~5)
    /// </summary>
    [ObservableProperty]
    private int _selectedMacroIndex;

    /// <summary>
    /// Whether the role is selected or not. Hide the editing area if it is not selected.
    /// </summary>
    public bool HasSelectedAvatar => SelectedAvatar != null;

    /// <summary>
    /// Read the configuration file and create editing data. An exception will be thrown when the configuration file format is incorrect.
    /// </summary>
    public AvatarMacroConfigViewModel()
    {
        _jsonPath = OneKeyFightTask.GetAvatarMacroJsonPath();
        _allAvatars = LoadAvatars(_jsonPath);

        var t = I18nService.Instance;
        var defaultPriority = ConfigService.Config!.MacroConfig.CombatMacroPriority;
        MacroPriorityOptions =
        [
            new(0, string.Format(t.Translate("Use default macro number (currently {0})"), defaultPriority)),
            .. Enumerable.Range(1, 5).Select(i => new KeyValuePair<int, string>(i, string.Format(t.Translate("Macro {0}"), i)))
        ];

        ApplyFilter();
        SelectedAvatar = FilteredAvatars.FirstOrDefault(a => a.IsConfigured) ?? FilteredAvatars.FirstOrDefault();
    }

    /// <summary>
    /// Read the user configuration and supplement the new roles in the default configuration (such as new roles after version update)
    /// </summary>
    /// <param name="jsonPath">User profile path</param>
    private static List<AvatarMacroItemViewModel> LoadAvatars(string jsonPath)
    {
        var macros = ReadMacros(jsonPath);
        var names = new HashSet<string>(macros.Select(m => m.Name));

        // The user configuration is only copied from the default configuration when used for the first time. New roles later need to be supplemented from the default configuration.
        var defaultPath = Global.Absolute("User/avatar_macro_default.json");
        if (File.Exists(defaultPath))
        {
            macros.AddRange(ReadMacros(defaultPath).Where(m => names.Add(m.Name)));
        }

        return macros.Select(m => new AvatarMacroItemViewModel(m)).ToList();
    }

    /// <summary>
    /// Deserialize role macro list; model is serialized by System.Text.Json, consistent here
    /// </summary>
    /// <param name="path">Configuration file path</param>
    private static List<AvatarMacro> ReadMacros(string path)
    {
        var json = File.ReadAllText(path);
        var macros = JsonSerializer.Deserialize<List<AvatarMacro>>(json, ConfigService.JsonOptions) ?? [];
        return macros.Where(m => !string.IsNullOrWhiteSpace(m.Name)).ToList();
    }

    partial void OnSearchTextChanged(string value)
    {
        ApplyFilter();
    }

    partial void OnSelectedAvatarChanged(AvatarMacroItemViewModel? value)
    {
        if (value == null)
        {
            return;
        }

        // When switching roles, directly locate the macro that the role will actually execute.
        var priority = value.MacroPriority > 0 ? value.MacroPriority : ConfigService.Config!.MacroConfig.CombatMacroPriority;
        SelectedMacroIndex = priority is >= 1 and <= 5 ? priority - 1 : 0;
    }

    /// <summary>
    /// Refresh the character list by search text and try to keep the current selection
    /// </summary>
    private void ApplyFilter()
    {
        var selected = SelectedAvatar;
        var keyword = SearchText.Trim();

        FilteredAvatars.Clear();
        foreach (var avatar in _allAvatars.Where(a => keyword.Length == 0 || a.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase)))
        {
            FilteredAvatars.Add(avatar);
        }

        // Clear will make the list empty the selected item, restore it here
        SelectedAvatar = selected != null && FilteredAvatars.Contains(selected) ? selected : FilteredAvatars.FirstOrDefault();
    }

    /// <summary>
    /// Verify all macro scripts and write back the configuration file; the one-click macro will be automatically reloaded according to the file modification time the next time it is triggered.
    /// </summary>
    [RelayCommand]
    private void Save()
    {
        // 1. Parse non-empty scripts one by one and collect format errors
        var errors = new List<string>();
        foreach (var avatar in _allAvatars)
        {
            for (var i = 1; i <= 5; i++)
            {
                var script = avatar.GetScriptContent(i).Trim();
                if (script.Length == 0)
                {
                    continue;
                }

                try
                {
                    CombatScriptParser.ParseLineCommands(script, avatar.Name);
                }
                catch (Exception e)
                {
                errors.Add($"{avatar.Name} - {string.Format(I18nService.Instance.Translate("Macro {0}"), i)}: {e.Message}");
                }
            }
        }

        if (errors.Count > 0)
        {
            ThemedMessageBox.Error(I18nService.Instance.Translate("The format of the following macro script is incorrect, please modify it before saving:") + Environment.NewLine + string.Join(Environment.NewLine, errors));
            return;
        }

        // 2. Write back the configuration file
        try
        {
            var macros = _allAvatars.Select(a => a.ToModel()).ToList();
            File.WriteAllText(_jsonPath, JsonSerializer.Serialize(macros, ConfigService.JsonOptions));
            CloseRequested?.Invoke(true);
        }
        catch (Exception e)
        {
            ThemedMessageBox.Error(I18nService.Instance.Translate("Failed to save one-click macro configuration:") + e.Message);
        }
    }

    /// <summary>
    /// Discard changes and close window
    /// Do not prompt for unsaved changes yet
    /// </summary>
    [RelayCommand]
    private void Cancel()
    {
        CloseRequested?.Invoke(false);
    }

    /// <summary>
    /// Open the one-click macro script documentation
    /// </summary>
    [RelayCommand]
    private void GoToOneKeyMacroUrl()
    {
        Process.Start(new ProcessStartInfo("https://www.bettergi.com/feats/macro/onem.html") { UseShellExecute = true });
    }
}
