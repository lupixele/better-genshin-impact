using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.KeyMacro;
using BetterGenshinImpact.Service.Interface;
using BetterGenshinImpact.Service.KeyMacro;
using BetterGenshinImpact.View.Windows;
using BetterGenshinImpact.ViewModel.Pages.KeyMacro;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using Wpf.Ui.Violeta.Controls;

namespace BetterGenshinImpact.ViewModel.Pages;

/// <summary>
/// Key macro page: macro list on the left and editing of the selected macro on the right. List synchronized with User/BgiMacro directory
/// </summary>
public partial class KeyMacroPageViewModel : ViewModel
{
    private readonly ILogger<KeyMacroPageViewModel> _logger = App.GetLogger<KeyMacroPageViewModel>();
    private readonly KeyMacroStore _store;
    private readonly KeyMacroHotkeyHost _host;

    /// <summary>
    /// Configuration root, page binding master switch
    /// </summary>
    public AllConfig Config { get; }

    /// <summary>
    /// All macros, in the same order as the macro directory (sorted by name)
    /// </summary>
    public ObservableCollection<KeyMacroItemViewModel> Items { get; } = [];

    /// <summary>
    /// selected macro
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    private KeyMacroItemViewModel? _selectedItem;

    /// <summary>
    /// Create new template
    /// </summary>
    public IReadOnlyList<KeyMacroTemplate> Templates => KeyMacroTemplates.All;

    /// <summary>
    /// Is macro selected?
    /// </summary>
    public bool HasSelection => SelectedItem != null;

    /// <summary>
    /// Are there macros?
    /// </summary>
    public bool HasItems => Items.Count > 0;

    /// <summary>
    /// Macro directory
    /// </summary>
    public string DirectoryPath => _store.DirectoryPath;

    /// <summary>
    /// Create page ViewModel
    /// </summary>
    public KeyMacroPageViewModel(KeyMacroStore store, KeyMacroHotkeyHost host, IConfigService configService)
    {
        _store = store;
        _host = host;
        Config = configService.Get();
        _store.EnsureLoaded();
        _store.Macros.CollectionChanged += OnMacrosChanged;
        _host.StatusChanged += OnHostStatusChanged;
        Config.KeyMacroConfig.PropertyChanged += (_, _) => UpdateAllStatus();
        SyncItems();
        SelectedItem = Items.FirstOrDefault();
    }

    /// <inheritdoc />
    public override void OnNavigatedTo()
    {
        // Monitoring may fail or be delayed. Re-scan the directory when entering the page.
        _store.Reload();
    }

    /// <inheritdoc />
    public override void OnNavigatedFrom()
    {
        _store.Flush();
    }

    /// <summary>
    /// Create a new macro according to the template and select it
    /// </summary>
    [RelayCommand]
    private void Create(KeyMacroTemplate? template)
    {
        template ??= KeyMacroTemplates.All[0];
        try
        {
            var definition = _store.Create(template.Name, template.Mode, template.Script);
            SelectedItem = Items.FirstOrDefault(i => ReferenceEquals(i.Definition, definition));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(e, "Failed to create new key macro");
            Toast.Error($"Failed to create new key macro: {e.Message}");
        }
    }

    /// <summary>
    /// Copy selected macro
    /// </summary>
    [RelayCommand]
    private void Duplicate(KeyMacroItemViewModel? item)
    {
        item ??= SelectedItem;
        if (item == null)
        {
            return;
        }

        try
        {
            _store.Flush();
            var definition = _store.Duplicate(item.Definition);
            SelectedItem = Items.FirstOrDefault(i => ReferenceEquals(i.Definition, definition));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(e, "Failed to copy key macro");
            Toast.Error($"Failed to copy key macro: {e.Message}");
        }
    }

    /// <summary>
    /// Delete the selected macro: After confirmation, the file will be moved to the Recycle Bin
    /// </summary>
    [RelayCommand]
    private void Delete(KeyMacroItemViewModel? item)
    {
        item ??= SelectedItem;
        if (item == null)
        {
            return;
        }

        var result = ThemedMessageBox.Question($"Are you sure you want to delete the key macro '{item.Name}'? The file will be moved to the Recycle Bin.", "Delete key macro",
            MessageBoxButton.OKCancel, MessageBoxResult.Cancel);
        if (result != MessageBoxResult.OK)
        {
            return;
        }

        var index = Items.IndexOf(item);
        try
        {
            _store.Delete(item.Definition);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            _logger.LogError(e, "Failed to delete key macro");
            Toast.Error($"Failed to delete key macro: {e.Message}");
            return;
        }

        SelectedItem = Items.Count == 0 ? null : Items[Math.Clamp(index, 0, Items.Count - 1)];
    }

    /// <summary>
    /// Import the txt macro file and clear the shortcut keys to avoid conflict with the existing shortcut keys of the machine.
    /// </summary>
    [RelayCommand]
    private void Import()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Import key macros",
            Filter = "Key macro (*.txt)|*.txt",
            Multiselect = true
        };
        if (dialog.ShowDialog(Application.Current.MainWindow) != true)
        {
            return;
        }

        var imported = _store.Import(dialog.FileNames);
        if (imported.Count == 0)
        {
            Toast.Warning("No macros were imported, please check the logs");
            return;
        }

        SelectedItem = Items.FirstOrDefault(i => ReferenceEquals(i.Definition, imported[0]));
        Toast.Success($"{imported.Count} macros have been imported, please set shortcut keys for them");
    }

    /// <summary>
    /// Open the macro directory in Explorer
    /// </summary>
    [RelayCommand]
    private void OpenFolder()
    {
        try
        {
            Directory.CreateDirectory(_store.DirectoryPath);
            Process.Start("explorer.exe", _store.DirectoryPath);
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "Failed to open key macro directory");
            Toast.Error($"Unable to open directory: {e.Message}");
        }
    }

    /// <summary>
    /// Synchronize list after macro directory changes
    /// </summary>
    private void OnMacrosChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        SyncItems();
    }

    /// <summary>
    /// Synchronize with macro directory: reuse existing editing objects, arrange them in directory order, and retain selected items
    /// </summary>
    private void SyncItems()
    {
        var existing = Items.ToDictionary(i => i.Definition);
        var desired = _store.Macros
            .Select(d => existing.TryGetValue(d, out var vm) ? vm : new KeyMacroItemViewModel(d, _store, _host, Config))
            .ToList();

        // Remove deleted macros
        foreach (var removed in Items.Except(desired).ToList())
        {
            Items.Remove(removed);
            removed.Dispose();
        }

        // Insert or move in directory order without rebuilding the entire collection to avoid the list losing its selected status
        for (var i = 0; i < desired.Count; i++)
        {
            var current = Items.IndexOf(desired[i]);
            if (current < 0)
            {
                Items.Insert(i, desired[i]);
            }
            else if (current != i)
            {
                Items.Move(current, i);
            }
        }

        if (SelectedItem != null && !Items.Contains(SelectedItem))
        {
            SelectedItem = Items.FirstOrDefault();
        }

        OnPropertyChanged(nameof(HasItems));
    }

    /// <summary>
    /// Hot key registration or running status change
    /// </summary>
    private void OnHostStatusChanged(object? sender, EventArgs e)
    {
        UpdateAllStatus();
    }

    /// <summary>
    /// Refresh the status display of all macros
    /// </summary>
    private void UpdateAllStatus()
    {
        foreach (var item in Items)
        {
            item.UpdateStatus();
        }
    }
}
