using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.QuestVoice;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Routing;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Tts;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.ViewModel.Pages.QuestVoiceSettings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace BetterGenshinImpact.ViewModel.Pages;

/// <summary>
/// The host model of the automatic dubbing settings window, "Engine and Voice", "Character", "Recognition" and "Advanced" pages share the same instance.
/// Application-level singleton: retains unsaved drafts after closing the window, and also empties drafts through exit guard; does not have a dubbing life cycle.
/// </summary>
public partial class QuestVoiceSettingsViewModel : ViewModel
{
    /// <summary>Application-level singleton, the settings window does not have a dubbing life cycle. </summary>
    private readonly QuestVoiceService _service;
    /// <summary>Resource and path configuration service. </summary>
    private readonly QuestVoiceSessionFactory _factory;
    /// <summary>The WPF scheduler only delivers asynchronously to avoid interlocking with core synchronous notifications. </summary>
    private readonly Dispatcher _dispatcher;
    /// <summary>Merge high-frequency sampling status, and the UI can have at most one pending notification. </summary>
    private int _updateQueued;
    /// <summary>Unify the persistence configuration and do not create a separate save button. </summary>
    public QuestVoiceConfig Config { get; }
    /// <summary>Immutable state snapshot, all bound using OneWay. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConfigEditable))]
    private QuestVoiceStatus _status;
    /// <summary>Specific diagnosis of command failure. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCommandError))]
    private string _commandError = "";
    /// <summary> Temporarily freeze editing during audition or stop draining; dubbing is paused when the settings window is open. </summary>
    public bool IsConfigEditable => !Status.IsRunning && !Status.IsBusy;
    /// <summary>Whether there are any command errors that need to be displayed. </summary>
    public bool HasCommandError => !string.IsNullOrWhiteSpace(CommandError);
    /// <summary>GPT-SoVITS connection and voice library settings. </summary>
    public GptSovitsSettingsViewModel Gpt { get; }
    /// <summary>4 engines: GPT-SoVITS first, followed by the rest; ★ indicates the default engine. </summary>
    public IReadOnlyList<QuestVoiceEngineEntry> Engines { get; }
    /// <summary>The engine being edited; visible on the same page as the default engine. </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SetDefaultEngineCommand))]
    private QuestVoiceEngineEntry? _selectedEngine;

    /// <summary>Construct injection according to existing conventions; submodels are created by this model and share configuration and services. </summary>
    public QuestVoiceSettingsViewModel(AllConfig config, QuestVoiceService service, QuestVoiceSessionFactory factory,
        RoutingCatalogStore store)
    {
        Config = config.QuestVoiceConfig;
        _service = service; _factory = factory; _store = store;
        _dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
        _status = service.Status;
        service.Changed += OnServiceChanged;
        Gpt = new GptSovitsSettingsViewModel(this, factory, service);
        EngineSettingsViewModel[] others =
        [
            new VoicevoxSettingsViewModel(this, factory, service),
            new VitsSettingsViewModel(this, factory, service),
            new OpenAiSpeechSettingsViewModel(this, factory, service)
        ];
        Engines = new[] { new QuestVoiceEngineEntry(TtsProviderRegistry.GetInfo("gpt-sovits"), Gpt) }
            .Concat(others.Select(x => new QuestVoiceEngineEntry(x.Provider, x))).ToArray();
        // Old configurations may still have the removed engine selected; persist to safe defaults when settings are opened.
        if (!TtsProviderRegistry.IsRegistered(Config.ProviderId)) Config.ProviderId = "gpt-sovits";
        Config.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(QuestVoiceConfig.ProviderId)) RefreshDefaultEngine();
        };
        RefreshDefaultEngine();
        SelectedEngine = Engines.FirstOrDefault(x => x.IsDefault) ?? Engines[0];
    }

    /// <summary>Read the latest snapshot instead of the old snapshot when queued to avoid reverse overwriting of multi-threaded events. </summary>
    private void OnServiceChanged(QuestVoiceStatus value)
    {
        if (_dispatcher.HasShutdownStarted || Interlocked.Exchange(ref _updateQueued, 1) != 0) return;
        _dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            Interlocked.Exchange(ref _updateQueued, 0);
            Status = _service.Status;
        }));
    }

    /// <summary>Switching the editing object only invalidates the old request; select the first voice line when entering GPT-SoVITS. </summary>
    partial void OnSelectedEngineChanged(QuestVoiceEngineEntry? oldValue, QuestVoiceEngineEntry? newValue)
    {
        (oldValue?.Settings as EngineSettingsViewModel)?.SetActive(false);
        (newValue?.Settings as EngineSettingsViewModel)?.SetActive(true);
        if (newValue?.Settings is GptSovitsSettingsViewModel) _ = Gpt.SelectFirstProfileAsync();
    }

    /// <summary>Set the engine you are editing as the default engine used for official dubbing. </summary>
    [RelayCommand(CanExecute = nameof(CanSetDefaultEngine))]
    private void SetDefaultEngine()
    {
        if (SelectedEngine is { } entry && IsConfigEditable) Config.ProviderId = entry.Provider.Id;
    }

    /// <summary>When the current engine is already the default, no further settings are required. </summary>
    private bool CanSetDefaultEngine() => SelectedEngine is { IsDefault: false };

    /// <summary>The ★ mark in the synchronization list when the default engine changes. </summary>
    private void RefreshDefaultEngine()
    {
        foreach (var entry in Engines) entry.IsDefault = entry.Provider.Id == Config.ProviderId;
        SetDefaultEngineCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Select the role directory JSON file. </summary>
    [RelayCommand]
    private void BrowseRoutingCatalog()
    {
        if (PickFile("Select role catalog JSON file", "JSON 配置文件 (*.json)|*.json|所有文件 (*.*)|*.*", Config.RoutingCatalogPath, useRelativeIfUnderStartup: true) is { } selected)
        {
            Config.RoutingCatalogPath = selected;
        }
    }

    /// <summary>Open the file selection dialog box; supports path normalization within the program directory. </summary>
    internal static string? PickFile(string title, string filter, string? currentPath, bool useRelativeIfUnderStartup)
    {
        var dialog = new OpenFileDialog
        {
            Title = title,
            Filter = filter,
            Multiselect = false
        };
        try
        {
            if (!string.IsNullOrWhiteSpace(currentPath))
            {
                var full = Path.GetFullPath(currentPath, Global.StartUpPath);
                var directory = Path.GetDirectoryName(full);
                if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory))
                {
                    dialog.InitialDirectory = directory;
                }
            }
        }
        catch
        {
            // Ignore invalid initial paths and use the system default directory to open the dialog box.
        }

        if (dialog.ShowDialog() != true) return null;
        if (useRelativeIfUnderStartup)
        {
            try
            {
                var startup = Path.GetFullPath(Global.StartUpPath);
                var chosen = Path.GetFullPath(dialog.FileName);
                if (chosen.StartsWith(startup, StringComparison.OrdinalIgnoreCase))
                {
                    return Path.GetRelativePath(startup, chosen).Replace('\\', '/');
                }
            }
            catch
            {
                // If the relative path conversion fails, the full path will be retained directly.
            }
        }
        return dialog.FileName;
    }
}
