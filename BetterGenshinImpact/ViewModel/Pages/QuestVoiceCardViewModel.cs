using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.QuestVoice;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.View.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterGenshinImpact.ViewModel.Pages;

/// <summary>Real-time trigger page "Automatic dubbing" card: switch, running status, recent events and settings entry; does not have a dubbing life cycle. </summary>
public partial class QuestVoiceCardViewModel : ObservableObject
{
    /// <summary> Application-level dubbing service, automatically starts and stops according to the switch and screenshotter status. </summary>
    private readonly QuestVoiceService _service;
    /// <summary>Set the singleton model of the window and keep the draft after closing the window. </summary>
    private readonly QuestVoiceSettingsViewModel _settings;
    /// <summary>The WPF scheduler only delivers asynchronously to avoid interlocking with core synchronous notifications. </summary>
    private readonly Dispatcher _dispatcher;
    /// <summary>Merge high-frequency sampling status, and the UI can have at most one pending notification. </summary>
    private int _updateQueued;
    /// <summary>Switches and other settings are automatically saved by AllConfig. </summary>
    public QuestVoiceConfig Config { get; }
    /// <summary>Immutable state snapshot, all bound using OneWay. </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmBackendRestartedCommand))]
    private QuestVoiceStatus _status;
    /// <summary>Specific diagnosis of command failure. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCommandError))]
    private string _commandError = "";
    /// <summary>Whether there are any command errors that need to be displayed. </summary>
    public bool HasCommandError => !string.IsNullOrWhiteSpace(CommandError);

    /// <summary>Construct injection service and setup model. </summary>
    public QuestVoiceCardViewModel(AllConfig config, QuestVoiceService service, QuestVoiceSettingsViewModel settings)
    {
        Config = config.QuestVoiceConfig;
        _service = service;
        _settings = settings;
        _dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
        _status = service.Status;
        service.Changed += OnServiceChanged;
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

    /// <summary>Open the settings window: pause the dubbing while the window is open. After closing, save the draft of the character catalog and then resume according to the new settings. </summary>
    [RelayCommand]
    private async Task OpenSettingsAsync()
    {
        CommandError = "";
        using var pause = _service.BeginSettingsEdit();
        try
        {
            await _settings.Management.EnsureLoadedAsync();
            var window = new QuestVoiceSettingsWindow(_settings) { Owner = Application.Current.MainWindow };
            window.ShowDialog();
            if (!await _settings.FlushSettingsAsync())
                CommandError = "There are unsaved changes to the character directory: please correct the input or handle file conflicts in the settings window.";
        }
        catch (Exception exception) { CommandError = exception.Message; }
    }

    /// <summary>Perform static configuration verification, and the results are displayed in the card. </summary>
    [RelayCommand]
    private async Task ValidateAsync(CancellationToken token)
    {
        CommandError = "";
        try { await _service.ValidateAsync(token); }
        catch (OperationCanceledException) { }
        catch (Exception exception) { CommandError = exception.Message; }
    }

    /// <summary>The user manually restarts GPT-SoVITS and explicitly confirms it, and then presses the switch to automatically restore. </summary>
    [RelayCommand(CanExecute = nameof(CanConfirmBackendRestarted))]
    private void ConfirmBackendRestarted()
    {
        try { _service.ConfirmBackendRestarted(); }
        catch (Exception exception) { CommandError = exception.Message; }
    }

    /// <summary> Confirmation is only required when the backend status is unknown and not running. </summary>
    private bool CanConfirmBackendRestarted() => Status.BackendUnknown && !Status.IsRunning && !Status.IsBusy;

    /// <summary>Open BetterGI’s current main log file; if there is no log file yet, open the log directory. </summary>
    [RelayCommand]
    private void OpenLogFile()
    {
        try
        {
            var logFolder = Global.Absolute("log");
            Directory.CreateDirectory(logFolder);
            var latestLog = new DirectoryInfo(logFolder)
                .GetFiles("better-genshin-impact*.log")
                .OrderByDescending(file => file.LastWriteTimeUtc)
                .FirstOrDefault();
            var target = latestLog?.FullName ?? logFolder;
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception exception) { CommandError = exception.Message; }
    }

    /// <summary>Reuse BetterGI’s existing log directory entry to open the log folder. </summary>
    [RelayCommand]
    private void OpenLogFolder()
    {
        try
        {
            var logFolder = Global.Absolute("log");
            Directory.CreateDirectory(logFolder);
            Process.Start("explorer.exe", logFolder);
        }
        catch (Exception exception) { CommandError = exception.Message; }
    }
}
