using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using BetterGenshinImpact.Service.AccountRecords;
using BetterGenshinImpact.View.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.Controls;

/// <summary>Dictionary read-only preview item, retaining complete original fields for inspection. </summary>
public sealed record AccountRecordsDictionaryEntry(string Name, string Details);

/// <summary>The public directory is read-only; the supplementary dictionary and source dictionary support external editing, and the supplementary dictionary can restore preset categories. </summary>
public partial class AccountRecordsDictionaryViewModel : ObservableObject
{
    private readonly string _path;
    private readonly InventoryCatalog _catalog;
    /// <summary>The storage layer provides recovery operations, and the view model does not directly rewrite the dictionary. </summary>
    private readonly Func<Task>? _restorePresetCategories;
    private AccountRecordsDictionaryEntry[] _entries = [];
    /// <summary>Window name. </summary>
    public string Title { get; }
    /// <summary>Public directories do not allow opening source files for editing. </summary>
    public bool CanEdit { get; }
    /// <summary>Only supplementary dictionary displays initial value maintenance reminder. </summary>
    public bool IsSupplementaryDictionary { get; }
    /// <summary>Explicitly open the external editing entrance. </summary>
    [ObservableProperty] private bool _editingEnabled;
    /// <summary>Name or original field search. </summary>
    [ObservableProperty] private string _searchText = "";
    /// <summary>The currently selected item. </summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Details))] private AccountRecordsDictionaryEntry? _selected;
    /// <summary>Read status. </summary>
    [ObservableProperty] private string _message = "";
    /// <summary>Filtered items. </summary>
    public ObservableCollection<AccountRecordsDictionaryEntry> Entries { get; } = [];
    /// <summary>Read-only content for copying. </summary>
    public string Details => Selected?.Details ?? "Please select an entry.";

    /// <summary>Fix files and permissions to avoid modifying public directories through the interface. </summary>
    public AccountRecordsDictionaryViewModel(string title, string path, bool canEdit, InventoryCatalog catalog,
        bool isSupplementaryDictionary = false, Func<Task>? restorePresetCategories = null)
    {
        Title = title; _path = path; CanEdit = canEdit; _catalog = catalog;
        IsSupplementaryDictionary = isSupplementaryDictionary;
        _restorePresetCategories = restorePresetCategories;
    }

    /// <summary>After confirmation, the preset categories will be restored, missing items will be filled in, and user-added entries will be retained. </summary>
    [RelayCommand]
    private async Task RestorePresetCategories()
    {
        if (!CanEdit || !IsSupplementaryDictionary || !EditingEnabled || _restorePresetCategories == null) return;
        if (await ThemedMessageBox.ShowAsync("Missing preset items will be replaced and their classification restored to default. Other items added by the user will be retained, and the inventory quantity will remain unchanged. \nThis dictionary is shared by all UIDs; the original file will be saved as a .bak backup. Continue?",
                "Restore preset categories", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        try
        {
            await AccountRecordsInteractionGate.Instance.ExecuteManualAsync(() => _restorePresetCategories());
            await Refresh();
        }
        catch (Exception ex) { await ThemedMessageBox.ShowAsync(AccountRecordsErrorMessages.Describe(ex), "Restore preset categories", MessageBoxButton.OK); }
    }

    /// <summary>Update the list when the query changes. </summary>
    partial void OnSearchTextChanged(string value) => Filter();

    /// <summary>Reload externally edited files; the public directory only reads item names and categories. </summary>
    [RelayCommand]
    public async Task Refresh()
    {
        try
        {
            var entries = await Task.Run(() => !CanEdit
                ? _catalog.Items.Select(pair => new AccountRecordsDictionaryEntry(pair.Key, $"Name:{pair.Key}\nCategory:{pair.Value}")).ToArray()
                : File.Exists(_path)
                    ? ReadDictionary().Properties().Select(property =>
                        new AccountRecordsDictionaryEntry(property.Name, property.Value.ToString(Formatting.Indented))).ToArray()
                    : []);
            _entries = entries.OrderBy(item => item.Name, StringComparer.CurrentCulture).ToArray();
            Filter();
            Message = CanEdit && !File.Exists(_path) ? "The dictionary file has not been generated yet." : $"Total {_entries.Length} items.";
        }
        catch (Exception ex)
        {
            _entries = [];
            Filter();
            Message = $"Read failed: {AccountRecordsErrorMessages.Describe(ex)}";
        }
    }

    /// <summary>Use the same validation as inventory reads to prevent the viewer from accepting dictionaries rejected by the storage layer. </summary>
    private JObject ReadDictionary()
    {
        var text = InventoryStore.NormalizeUserDictionary(_path, File.ReadAllText(_path));
        InventoryStore.ValidateDictionaryFile(_path, text);
        return JObject.Parse(text);
    }

    /// <summary>Keep the selected entries and filter them without modifying the actual dictionary. </summary>
    private void Filter()
    {
        var name = Selected?.Name;
        var query = SearchText.Trim();
        Entries.Clear();
        foreach (var item in _entries.Where(item => item.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || item.Details.Contains(query, StringComparison.OrdinalIgnoreCase))) Entries.Add(item);
        Selected = Entries.FirstOrDefault(item => item.Name == name) ?? Entries.FirstOrDefault();
    }

    /// <summary>Only allows supplementary dictionaries with source JSON passed to the default editor. </summary>
    [RelayCommand]
    private async Task OpenSource()
    {
        if (!CanEdit || !EditingEnabled) return;
        try
        {
            await AccountRecordsInteractionGate.Instance.ExecuteManualAsync(() =>
            {
                if (!File.Exists(_path)) throw new FileNotFoundException("The dictionary file has not been generated yet.", _path);
                using var process = Process.Start(new ProcessStartInfo(_path) { UseShellExecute = true });
                return Task.CompletedTask;
            });
        }
        catch (Exception ex) { await ThemedMessageBox.ShowAsync(AccountRecordsErrorMessages.Describe(ex), "Open source file", MessageBoxButton.OK); }
    }
}
