using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Script;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.Music.Model;
using BetterGenshinImpact.GameTask.Music.Service;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Service.Interface;
using BetterGenshinImpact.View;
using BetterGenshinImpact.View.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Wpf.Ui.Violeta.Win32;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using System.Windows.Threading;
using Wpf.Ui;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.ViewModel.Pages;

public partial class MusicPageViewModel : ViewModel
{
    private readonly IMusicLibraryService _libraryService;
    private readonly IMusicCoverService _coverService;
    private readonly IMusicPlaybackService _playbackService;
    private readonly IInstrumentProfileService _profileService;
    private readonly IMusicTimelineBuilder _timelineBuilder;
    private readonly IMusicStateStore _stateStore;
    private readonly ISnackbarService _snackbarService;

    /// <summary>Game running environment service; guided follow-up reads Current every time and does not hold the running environment</summary>
    private readonly GameRuntimeService _runtimeService;
    private readonly ILogger<MusicPageViewModel> _logger = App.GetLogger<MusicPageViewModel>();
    private CancellationTokenSource? _refreshCancellationTokenSource;
    private CancellationTokenSource? _coverLoadCancellationTokenSource;
    private Task? _sessionTask;
    private IReadOnlyList<PerformanceScore> _activePlaybackQueue = [];
    private MusicGuidedSession? _guidedSession;
    private MusicGuidedWindow? _guidedWindow;
    private bool _isLoading;
    private bool _isUpdatingSelection;
    private bool _isSeeking;
    private bool _isInitialized;
    private string _lastSavedPlaybackPath = string.Empty;
    private long _lastSavedPlaybackSecond = -1;

    public MusicPageViewModel(
        IMusicLibraryService libraryService,
        IMusicCoverService coverService,
        IMusicPlaybackService playbackService,
        IInstrumentProfileService profileService,
        IMusicTimelineBuilder timelineBuilder,
        IMusicStateStore stateStore,
        IConfigService configService,
        ISnackbarService snackbarService,
        GameRuntimeService runtimeService)
    {
        _runtimeService = runtimeService;
        _libraryService = libraryService;
        _coverService = coverService;
        _playbackService = playbackService;
        _profileService = profileService;
        _timelineBuilder = timelineBuilder;
        _stateStore = stateStore;
        _snackbarService = snackbarService;
        Config = configService.Get();
        MusicFolderDisplayText = string.IsNullOrWhiteSpace(Config.MusicConfig.MusicFolder)
            ? "No score directory selected yet"
            : GetFolderDisplayName(Config.MusicConfig.MusicFolder);
        MusicFolderHistory = new ObservableCollection<MusicFolderHistoryItem>(
            _stateStore.State.MusicFolderHistory
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(x => new MusicFolderHistoryItem(x)));
        if (!string.IsNullOrWhiteSpace(Config.MusicConfig.MusicFolder))
        {
            AddMusicFolderToHistory(Config.MusicConfig.MusicFolder);
            SelectedMusicFolder = Config.MusicConfig.MusicFolder;
        }

        MusicItemsView = CollectionViewSource.GetDefaultView(MusicItems);
        MusicItemsView.Filter = FilterMusicItem;
        MusicItems.CollectionChanged += OnMusicItemsCollectionChanged;

        Profiles = profileService.Profiles;
        MappingModes = new ObservableCollection<InstrumentMappingMode>(
            Enum.GetValues<InstrumentMappingMode>());
        UseBackgroundInput = Config.MusicConfig.InputMode != nameof(MusicInputMode.ForegroundSendInput);
        PlaybackMode = Config.MusicConfig.PlaybackMode switch
        {
            nameof(MusicPlaybackMode.SingleLoop) => MusicPlaybackMode.SingleLoop,
            nameof(MusicPlaybackMode.Shuffle) => MusicPlaybackMode.Shuffle,
            _ => MusicPlaybackMode.Sequential
        };
        IsGuidedPlayMode = string.Equals(Config.MusicConfig.PlayMode, MusicPlayModeNames.Guided,
            StringComparison.OrdinalIgnoreCase);

        _libraryService.FilesChanged += OnLibraryFilesChanged;
        _libraryService.ScoreParseFailed += OnScoreParseFailed;
        _playbackService.SnapshotChanged += OnPlaybackSnapshotChanged;
    }

    public AllConfig Config { get; }

    public ObservableCollection<PerformanceScore> MusicItems { get; } = [];

    public ICollectionView MusicItemsView { get; }

    public ObservableCollection<InstrumentProfile> Profiles { get; }

    public ObservableCollection<InstrumentMappingMode> MappingModes { get; }

    public ObservableCollection<MusicFolderHistoryItem> MusicFolderHistory { get; }

    public ObservableCollection<string> FormatFilters { get; } = ["All formats"];

    public ObservableCollection<string> InstrumentFilters { get; } = ["All instruments"];

    [ObservableProperty]
    private PerformanceScore? _selectedMusicItem;

    [ObservableProperty]
    private PerformanceScore? _currentMusicItem;

    [ObservableProperty]
    private InstrumentProfile? _selectedInstrumentProfile;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private string _selectedFormatFilter = "All formats";

    [ObservableProperty]
    private string _selectedInstrumentFilter = "All instruments";

    [ObservableProperty]
    private string? _selectedMusicFolder;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InputModeDisplayText))]
    [NotifyPropertyChangedFor(nameof(InputModeToolTip))]
    private bool _useBackgroundInput = true;

    /// <summary>true = guided follow-up, false = automatic playing </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlayModeDisplayText))]
    private bool _isGuidedPlayMode;

    /// <summary>Guided follow-up in progress (used to display progress on the interface) </summary>
    [ObservableProperty]
    private bool _isGuidedPlaying;

    /// <summary>Guide progress text, such as "Page 2 / 12" </summary>
    [ObservableProperty]
    private string _guidedStatusText = string.Empty;

    public string PlayModeDisplayText => IsGuidedPlayMode ? "Guided Play" : "Auto Play";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlaybackModeSymbol))]
    [NotifyPropertyChangedFor(nameof(PlaybackModeToolTip))]
    private MusicPlaybackMode _playbackMode;

    [ObservableProperty]
    private int _transpose;

    [ObservableProperty]
    private double _currentPositionMilliseconds;

    [ObservableProperty]
    private double _totalDurationMilliseconds = 1;

    [ObservableProperty]
    private string _currentTimeText = "00:00";

    [ObservableProperty]
    private string _totalTimeText = "00:00";

    [ObservableProperty]
    private string _currentTrackName = "Not played";

    [ObservableProperty]
    private bool _isPlaying;

    [ObservableProperty]
    private bool _isPaused;

    [ObservableProperty]
    private bool _isRefreshing;

    [ObservableProperty]
    private bool _hasMusicItems;

    [ObservableProperty]
    private string _libraryStatusText = "Score directory not scanned yet";

    [ObservableProperty]
    private string _lastRefreshText = "Waiting for refresh";

    [ObservableProperty]
    private string _musicFolderDisplayText = "No score directory selected yet";

    public SymbolRegular PlayPauseSymbol => IsPlaying
        ? SymbolRegular.Pause24
        : SymbolRegular.Play24;

    public SymbolRegular PlaybackModeSymbol => PlaybackMode switch
    {
        MusicPlaybackMode.SingleLoop => SymbolRegular.ArrowRepeatAll24,
        MusicPlaybackMode.Shuffle => SymbolRegular.ArrowShuffle24,
        _ => SymbolRegular.ArrowWrap20
    };

    public string PlaybackModeToolTip => $"Play mode: {GetPlaybackModeText(PlaybackMode)} (click to switch)";

    public string InputModeDisplayText => UseBackgroundInput ? "Backstage" : "front desk";

    public string InputModeToolTip => UseBackgroundInput
        ? "Background PostMessage: Will continue to send keys to the associated game window."
        : "Foreground SendInput: The game needs to remain in the foreground.";

    partial void OnIsPlayingChanged(bool value)
    {
        OnPropertyChanged(nameof(PlayPauseSymbol));
    }

    public override Task OnNavigatedToAsync()
    {
        return InitializeAsync();
    }

    public override void OnNavigatedFrom()
    {
        // Don't leave the top navigation layer and keyboard hook behind when leaving the music page.
        StopGuidedSession("Have left the music page");
    }

    [RelayCommand]
    private async Task InitializeAsync()
    {
        if (!_isInitialized)
        {
            _isInitialized = true;
            _libraryService.Watch(Config.MusicConfig.MusicFolder);
            // Let the navigation complete the layout and first frame rendering first, and then start reading the music library to avoid page switching that looks stuck.
            await Application.Current.Dispatcher.InvokeAsync(
                static () => { },
                DispatcherPriority.ContextIdle);
            await RefreshLibraryAsync();
        }
    }

    partial void OnSelectedMusicItemChanged(PerformanceScore? value)
    {
        if (value == null)
        {
            return;
        }

        _isUpdatingSelection = true;
        var preferredProfile = string.IsNullOrWhiteSpace(value.OutputProfileName)
            ? _profileService.Find(value.Instrument)
            : _profileService.Find(value.OutputProfileName);
        SelectedInstrumentProfile = preferredProfile;
        value.OutputProfileName = preferredProfile.Name;
        Transpose = value.Transpose;
        _isUpdatingSelection = false;
        RefreshMapping();
        if (!_isLoading && _playbackService.Snapshot.State == MusicPlaybackState.Stopped)
        {
            CurrentMusicItem = value;
            UpdateStoppedPlaybackDisplay(value, TimeSpan.Zero);
            SavePlaybackState(value, TimeSpan.Zero, true);
        }
    }

    partial void OnSelectedInstrumentProfileChanged(InstrumentProfile? value)
    {
        if (_isUpdatingSelection || value == null || SelectedMusicItem == null)
        {
            return;
        }

        SelectedMusicItem.OutputProfileName = value.Name;
        Config.MusicConfig.SelectedInstrumentProfile = value.Name;
        SaveSelectedPreference();
        RefreshMapping();
    }

    partial void OnTransposeChanged(int value)
    {
        if (_isUpdatingSelection || SelectedMusicItem == null)
        {
            return;
        }

        SelectedMusicItem.Transpose = Math.Clamp(value, -24, 24);
        SaveSelectedPreference();
        RefreshMapping();
    }

    partial void OnCurrentPositionMillisecondsChanged(double value)
    {
        if (!_isSeeking)
        {
            return;
        }

        var milliseconds = Math.Clamp(value, 0, TotalDurationMilliseconds);
        CurrentTimeText = FormatTime(TimeSpan.FromMilliseconds(milliseconds));
    }

    partial void OnSearchTextChanged(string value)
    {
        MusicItemsView.Refresh();
    }

    partial void OnSelectedFormatFilterChanged(string value)
    {
        MusicItemsView.Refresh();
    }

    partial void OnSelectedInstrumentFilterChanged(string value)
    {
        MusicItemsView.Refresh();
    }

    partial void OnUseBackgroundInputChanged(bool value)
    {
        Config.MusicConfig.InputMode = GetInputMode().ToString();
    }

    partial void OnPlaybackModeChanged(MusicPlaybackMode value)
    {
        Config.MusicConfig.PlaybackMode = value.ToString();
        _playbackService.SetPlaybackMode(value);
    }

    partial void OnIsGuidedPlayModeChanged(bool value)
    {
        Config.MusicConfig.PlayMode = value ? MusicPlayModeNames.Guided : MusicPlayModeNames.Auto;

        // When switching modes, stop the other path to prevent "automatic playing" and "guided follow-up" from running at the same time.
        if (value)
        {
            _playbackService.Stop();
        }
        else if (IsGuidedPlaying)
        {
            StopGuidedSession("Switched to autoplay");
        }
    }

    [RelayCommand]
    private void CyclePlaybackMode()
    {
        PlaybackMode = PlaybackMode switch
        {
            MusicPlaybackMode.Sequential => MusicPlaybackMode.SingleLoop,
            MusicPlaybackMode.SingleLoop => MusicPlaybackMode.Shuffle,
            _ => MusicPlaybackMode.Sequential
        };
    }

    [RelayCommand]
    private async Task ChooseFolderAsync()
    {
        var dialog = new OpenFolderDialog
        {
            Description = "Select score root directory",
            UseDescriptionForTitle = true,
            SelectedPath = Directory.Exists(Config.MusicConfig.MusicFolder)
                ? Config.MusicConfig.MusicFolder
                : string.Empty
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        await SelectMusicFolderAsync(dialog.SelectedPath);
    }

    [RelayCommand]
    private async Task SelectMusicFolderAsync(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            return;
        }

        if (!Directory.Exists(folder))
        {
            _snackbarService.Show(
                "Score catalog unavailable",
                "The history directory does not exist or is currently inaccessible.",
                ControlAppearance.Caution,
                null,
                TimeSpan.FromSeconds(3));
            return;
        }

        var normalizedFolder = Path.GetFullPath(folder);
        if (string.Equals(
                Config.MusicConfig.MusicFolder,
                normalizedFolder,
                StringComparison.OrdinalIgnoreCase))
        {
            SelectedMusicFolder = normalizedFolder;
            return;
        }

        if (!string.Equals(
                Config.MusicConfig.MusicFolder,
                normalizedFolder,
                StringComparison.OrdinalIgnoreCase))
        {
            _playbackService.Stop();
        }

        AddMusicFolderToHistory(normalizedFolder);
        SelectedMusicFolder = normalizedFolder;
        Config.MusicConfig.MusicFolder = normalizedFolder;
        MusicFolderDisplayText = GetFolderDisplayName(normalizedFolder);
        _libraryService.Watch(normalizedFolder);
        await RefreshLibraryAsync();
    }

    [RelayCommand]
    private async Task DeleteMusicFolderAsync(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            return;
        }

        var historyItem = MusicFolderHistory.FirstOrDefault(x =>
            string.Equals(x.FullPath, folder, StringComparison.OrdinalIgnoreCase));
        if (historyItem == null)
        {
            return;
        }

        MusicFolderHistory.Remove(historyItem);
        SaveMusicFolderHistory();
        if (!string.Equals(
                Config.MusicConfig.MusicFolder,
                historyItem.FullPath,
                StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var nextFolder = MusicFolderHistory.FirstOrDefault(x => Directory.Exists(x.FullPath))?.FullPath;
        if (nextFolder != null)
        {
            await SelectMusicFolderAsync(nextFolder);
            return;
        }

        _playbackService.Stop();
        SelectedMusicFolder = null;
        Config.MusicConfig.MusicFolder = string.Empty;
        MusicFolderDisplayText = "No score directory selected yet";
        _libraryService.Watch(string.Empty);
        await RefreshLibraryAsync();
    }

    [RelayCommand]
    private void OpenFolder()
    {
        if (!Directory.Exists(Config.MusicConfig.MusicFolder))
        {
            _snackbarService.Show(
                "Score catalog unavailable",
                "Please select a valid score directory first.",
                ControlAppearance.Caution,
                null,
                TimeSpan.FromSeconds(3));
            return;
        }

        Process.Start(new ProcessStartInfo("explorer.exe", Config.MusicConfig.MusicFolder)
        {
            UseShellExecute = true
        });
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        _libraryService.Watch(Config.MusicConfig.MusicFolder);
        await RefreshLibraryAsync();
    }

    [RelayCommand]
    private void OpenSettings()
    {
        var window = new MusicSettingsWindow(this)
        {
            Owner = Application.Current.MainWindow
        };
        window.ShowDialog();
    }

    [RelayCommand]
    private void PlayPause()
    {
        if (IsGuidedPlayMode)
        {
            if (IsGuidedPlaying)
            {
                StopGuidedSession("Guided follow-up stopped");
                return;
            }

            StartGuidedSessionAsync(SelectedMusicItem);
            return;
        }

        var snapshot = _playbackService.Snapshot;
        if (snapshot.State == MusicPlaybackState.Playing)
        {
            _playbackService.Pause();
            return;
        }

        if (snapshot.State == MusicPlaybackState.Paused)
        {
            _playbackService.Resume();
            return;
        }

        StartPlaybackSession();
    }

    [RelayCommand]
    private async Task PlaySelectedAsync(PerformanceScore? musicItem)
    {
        if (musicItem is not { IsValid: true })
        {
            _snackbarService.Show(
                "Unable to play",
                musicItem?.Error ?? "Please select a valid score.",
                ControlAppearance.Danger,
                null,
                TimeSpan.FromSeconds(4));
            return;
        }

        if (IsGuidedPlayMode)
        {
            SelectedMusicItem = musicItem;
            StartGuidedSessionAsync(musicItem);
            return;
        }

        var currentSession = _sessionTask;
        if (_playbackService.Snapshot.State != MusicPlaybackState.Stopped)
        {
            _playbackService.Stop();
            if (currentSession != null)
            {
                await ObserveSessionAsync(currentSession);
            }
        }

        SelectedMusicItem = musicItem;
        StartPlaybackSession(false);
    }

    [RelayCommand]
    private void Stop()
    {
        if (IsGuidedPlaying)
        {
            StopGuidedSession("Guided follow-up stopped");
        }

        _playbackService.Stop();
        if (SelectedMusicItem != null)
        {
            UpdateStoppedPlaybackDisplay(SelectedMusicItem, TimeSpan.Zero);
            SavePlaybackState(SelectedMusicItem, TimeSpan.Zero, true);
        }
    }

    [RelayCommand]
    private void Next()
    {
        if (IsGuidedPlaying)
        {
            StopGuidedSession("Switched to next song");
        }

        _playbackService.Next();
    }

    [RelayCommand]
    private void Previous()
    {
        if (IsGuidedPlaying)
        {
            StopGuidedSession("Switched to previous song");
        }

        _playbackService.Previous();
    }

    [RelayCommand]
    private void BeginSeek()
    {
        _isSeeking = true;
    }

    [RelayCommand]
    private void Seek(double milliseconds)
    {
        var position = TimeSpan.FromMilliseconds(
            Math.Clamp(milliseconds, 0, TotalDurationMilliseconds));
        if (_playbackService.Snapshot.State == MusicPlaybackState.Stopped)
        {
            var score = CurrentMusicItem ?? SelectedMusicItem;
            if (score != null)
            {
                UpdateStoppedPlaybackDisplay(score, position);
                SavePlaybackState(score, position, true);
            }
        }
        else
        {
            _playbackService.Seek(position);
        }

        _isSeeking = false;
    }

    [RelayCommand]
    private void RefreshMapping()
    {
        if (SelectedMusicItem == null || SelectedInstrumentProfile == null)
        {
            return;
        }

        _timelineBuilder.Build(SelectedMusicItem, SelectedInstrumentProfile, Transpose);
    }

    [RelayCommand]
    private void UpdateTrackSelection()
    {
        RefreshMapping();
        SaveSelectedPreference();
    }

    [RelayCommand]
    private void SaveProfiles()
    {
        _profileService.Save();
        RefreshMapping();
        _snackbarService.Show(
            "Instrument file saved",
            "The new pitch mapping will take effect the next time you start a track.",
            ControlAppearance.Success,
            null,
            TimeSpan.FromSeconds(2));
    }

    private async Task RefreshLibraryAsync()
    {
        Volatile.Read(ref _coverLoadCancellationTokenSource)?.Cancel();
        var refreshCancellationTokenSource = new CancellationTokenSource();
        var previousRefresh = Interlocked.Exchange(
            ref _refreshCancellationTokenSource,
            refreshCancellationTokenSource);
        previousRefresh?.Cancel();
        var cancellationToken = refreshCancellationTokenSource.Token;

        IsRefreshing = true;
        LibraryStatusText = "Scanning sheet music directory...";
        try
        {
            var scores = await _libraryService.ScanAsync(Config.MusicConfig.MusicFolder, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            _isLoading = true;
            var selectedPath = SelectedMusicItem?.FullPath;
            if (string.IsNullOrWhiteSpace(selectedPath))
            {
                selectedPath = _stateStore.State.CurrentTrackFullPath;
            }

            MusicItems.Clear();
            foreach (var score in scores)
            {
                if (string.IsNullOrWhiteSpace(score.OutputProfileName))
                {
                    score.OutputProfileName = _profileService.Find(score.Instrument).Name;
                }

                MusicItems.Add(score);
            }

            SelectedMusicItem = MusicItems.FirstOrDefault(x =>
                                    string.Equals(x.FullPath, selectedPath, StringComparison.OrdinalIgnoreCase))
                                ?? MusicItems.FirstOrDefault();
            RebuildFilters();
            if (_playbackService.Snapshot.State == MusicPlaybackState.Stopped)
            {
                RestorePlaybackState();
            }

            _isLoading = false;
            StartCoverLoading();

            var playableCount = MusicItems.Count(x => x.IsValid);
            LibraryStatusText = Directory.Exists(Config.MusicConfig.MusicFolder)
                ? $"{MusicItems.Count} tracks loaded, {playableCount} of which are playable"
                : "No valid score directory has been selected yet";
            LastRefreshText = $"Last updated {DateTime.Now:HH:mm:ss}";
        }
        catch (OperationCanceledException)
        {
            // A new round of refreshes has taken over
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Failed to refresh music library: {MusicFolder}", Config.MusicConfig.MusicFolder);
            LibraryStatusText = "Refresh failed, please check the score directory";
            _snackbarService.Show(
                "Failed to refresh music library",
                e.Message,
                ControlAppearance.Danger,
                null,
                TimeSpan.FromSeconds(4));
        }
        finally
        {
            if (Interlocked.CompareExchange(
                    ref _refreshCancellationTokenSource,
                    null,
                    refreshCancellationTokenSource) == refreshCancellationTokenSource)
            {
                IsRefreshing = false;
            }

            _isLoading = false;
            refreshCancellationTokenSource.Dispose();
        }
    }

    private void StartCoverLoading()
    {
        var coverLoadCancellationTokenSource = new CancellationTokenSource();
        var previous = Interlocked.Exchange(
            ref _coverLoadCancellationTokenSource,
            coverLoadCancellationTokenSource);
        previous?.Cancel();
        _ = LoadCoversAsync([.. MusicItems], coverLoadCancellationTokenSource);
    }

    private async Task LoadCoversAsync(
        IReadOnlyList<PerformanceScore> scores,
        CancellationTokenSource cancellationTokenSource)
    {
        try
        {
            foreach (var score in scores)
            {
                cancellationTokenSource.Token.ThrowIfCancellationRequested();
                score.Artwork = await _coverService.GetCoverAsync(
                    score.DisplayTitle,
                    cancellationTokenSource.Token);
            }
        }
        catch (OperationCanceledException)
        {
            // A new round of cover loading has taken over
        }
        catch (Exception e)
        {
            _logger.LogDebug(e, "Failed to load music cover");
        }
        finally
        {
            Interlocked.CompareExchange(
                ref _coverLoadCancellationTokenSource,
                null,
                cancellationTokenSource);
            cancellationTokenSource.Dispose();
        }
    }

    private void StartPlaybackSession(bool restoreSavedPosition = true)
    {
        if (IsGuidedPlaying)
        {
            StopGuidedSession("Switched to autoplay");
        }

        if (SelectedMusicItem is not { IsValid: true })
        {
            _snackbarService.Show(
                "Unable to play",
                SelectedMusicItem?.Error ?? "Please select a valid score.",
                ControlAppearance.Danger,
                null,
                TimeSpan.FromSeconds(4));
            return;
        }

        SaveAllPreferences();
        // The playback queue should be consistent with the filter results currently seen by the user. This snapshot is used for the previous song, next song and automatic playback.
        var queue = MusicItemsView.Cast<PerformanceScore>().Where(x => x.IsValid).ToList();
        var startIndex = queue.IndexOf(SelectedMusicItem);
        if (startIndex < 0)
        {
            return;
        }

        var options = new MusicPlaybackOptions
        {
            InputMode = GetInputMode(),
            PlaybackMode = PlaybackMode,
            Speed = Config.MusicConfig.Speed,
            CustomBpm = Config.MusicConfig.UseCustomBpm
                ? Math.Clamp(Config.MusicConfig.CustomBpm, 1, 1000)
                : null,
            AutoSwitchInstrument = Config.MusicConfig.AutoSwitchInstrument,
            StartPosition = restoreSavedPosition
                ? GetSavedPlaybackPosition(SelectedMusicItem)
                : TimeSpan.Zero
        };

        _activePlaybackQueue = queue;
        // The performance service is a process-level service that reads the current running environment by itself. Only the cancellation token of this round is needed here.
        _sessionTask = new TaskRunner().RunThreadAsync(
            (_, ct) => _playbackService.RunPlaylistAsync(
                queue,
                startIndex,
                options,
                ct));
        _ = ObserveSessionAsync(_sessionTask);
    }

    private async Task ObserveSessionAsync(Task sessionTask)
    {
        try
        {
            await sessionTask;
        }
        catch (Exception)
        {
            // TaskRunner has recorded and displayed task exceptions
        }
    }

    /// <summary>
    /// Start guided follow-up: No more automatic key presses, only the guidance circle for each segment is displayed on the game screen.
    /// </summary>
    private void StartGuidedSessionAsync(PerformanceScore? musicItem)
    {
        if (musicItem is not { IsValid: true })
        {
            _snackbarService.Show(
                "Unable to boot",
                musicItem?.Error ?? "Please select a valid score.",
                ControlAppearance.Danger,
                null,
                TimeSpan.FromSeconds(4));
            return;
        }

        StopGuidedSession("Switched to new track");

        SelectedMusicItem = musicItem;
        SaveAllPreferences();

        var profile = _profileService.Find(musicItem.OutputProfileName);
        musicItem.OutputProfileName = profile.Name;

        var timeline = _timelineBuilder.Build(musicItem, profile, Transpose);
        var presses = MusicGuidedSegmentBuilder.Build(timeline);
        if (presses.Count == 0)
        {
            _snackbarService.Show(
                "Unable to boot",
                "This score does not have any playable keys on the current instrument.",
                ControlAppearance.Danger,
                null,
                TimeSpan.FromSeconds(4));
            return;
        }

        var layoutConfig = Config.MusicConfig.GuidedKeyLayout;
        _guidedWindow = new MusicGuidedWindow { IsGameForeground = IsGuidedGameForeground };
        // Overlays and sessions share the same key parameters: this allows for live fine-tuning on the overlay (hold down Ctrl + arrow keys)
        // At this time, the window changes the configuration that the session is using, and it is redrawn immediately after the change.
        _guidedWindow.KeyLayout = layoutConfig;
        _guidedWindow.ExitRequested += OnGuidedExitRequested;

        var options = new MusicGuidedSessionOptions
        {
            SegmentSize = Math.Max(1, Config.MusicConfig.GuidedSegmentSize),
            OverlayEnabled = Config.MusicConfig.GuidedOverlayEnabled,
            ErrorFlashMilliseconds = Config.MusicConfig.GuidedErrorFlashMilliseconds,
            TrackName = musicItem.DisplayTitle,
            InstrumentName = profile.Name,
            KeyProfile = profile,
            KeyLayout = layoutConfig,
            // Before starting, measure the actual position of the keys from the game screen (you don’t need to configure the key parameters yourself for 1080P / 2K / 4K)
            AutoDetectKeys = Config.MusicConfig.GuidedAutoDetectKeys,
            // The sections must be played in order from left to right (on by default; if turned off, any order within the section will be considered correct)
            StrictOrder = Config.MusicConfig.GuidedStrictOrder,
            Overlay = _guidedWindow,
            // When the screenshotter is not bound, "judge the foreground by process" instead of by window handle: boot mode does not require that the screenshotter has been bound to the game window.
            // When players switch out of the game to chat, they will not misjudge the chat button as a piano button.
            IsGameActive = IsGuidedGameForeground,
            Logger = message => _logger.LogInformation("{Message}", message),
            OnSegmentChanged = OnGuidedSegmentChanged,
            // When the screenshot is started, the current running environment is used to screenshot and position the window, otherwise the session will temporarily create a screenshot
            CurrentRuntime = () => _runtimeService.Current,
            Config = Config
        };

        // Automatically identifying key positions requires cutting into the "Performance Interface", so first switch the game window to the foreground before starting:
        // The recognition occurs inside session.Start() and the screenshot is taken before the overlay is attached (the overlay is also drawn on the game screen,
        // If you paste it first and then take a screenshot, you may be able to capture the guide circle as well).
        // Manually calibrated parameters will no longer be recognized, so there is no need to switch to the front desk for screenshots.
        if (Config.MusicConfig.GuidedAutoDetectKeys && !layoutConfig.ManualCalibrated)
        {
            FocusGameWindow();
        }

        try
        {
            var session = new MusicGuidedSession(presses, options);
            if (!session.Start())
            {
                session.Dispose();
                StopGuidedSession("Boot failed");
                _snackbarService.Show(
                    "Unable to boot",
                    "Failed to start keyboard monitoring. Please check whether other programs are occupying the input.",
                    ControlAppearance.Danger,
                    null,
                    TimeSpan.FromSeconds(4));
                return;
            }

            _guidedSession = session;
            _guidedWindow.Session = session;
            IsGuidedPlaying = true;

            // The player double-clicked the music score on the BetterGI interface and did not return the front desk to the game.
            // The next keys you hit will all fall on BetterGI's own window (the game won't receive them, but it will be judged as a wrong press).
            FocusGameWindow();
            TotalDurationMilliseconds = Math.Max(1, timeline.Duration.TotalMilliseconds);
            CurrentPositionMilliseconds = 0;
            CurrentTrackName = musicItem.DisplayTitle;
            CurrentMusicItem = musicItem;
            _snackbarService.Show(
                "Guided follow-up has begun",
                $"There are {session.SegmentCount} segments in total, each segment requires {options.SegmentSize} keystrokes; press Esc to exit.",
                ControlAppearance.Success,
                null,
                TimeSpan.FromSeconds(4));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to start guided follow-up: {TrackName}", musicItem.DisplayTitle);
            StopGuidedSession("Boot failed");
            _snackbarService.Show(
                "Unable to boot",
                ex.Message,
                ControlAppearance.Danger,
                null,
                TimeSpan.FromSeconds(4));
        }
    }

    /// <summary>
    /// Guided follow-up to determine whether the game is in the foreground: look at its window when there is a running environment, and judge by the process name of the foreground window when the screenshot maker is not started.
    /// </summary>
    /// <returns>Returns true when the game is in the foreground. </returns>
    private bool IsGuidedGameForeground() => SystemControl.IsGameForeground(_runtimeService.Current?.Window);

    /// <summary>
    /// After the boot starts, return the front desk to the game window (the overlay itself is WS_EX_NOACTIVATE + click-through and will no longer steal the focus).
    /// </summary>
    private void FocusGameWindow()
    {
        try
        {
            var handle = _runtimeService.Current?.Window.Handle ?? IntPtr.Zero;
            if (handle == IntPtr.Zero)
            {
                handle = SystemControl.FindGenshinImpactHandle();
            }

            if (handle != IntPtr.Zero)
            {
                SystemControl.RestoreWindow(handle);
                return;
            }

            _logger.LogWarning("Guided follow-up: The Genshin Impact window is not found and cannot automatically switch back to the game. Please click on the game window manually.");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Guided follow-up: Failed to switch back to the game window.");
        }
    }

    /// <summary>
    /// Switching paragraphs during the guidance process: 0 means that the entire song has been played and will end automatically.
    /// </summary>
    private void OnGuidedSegmentChanged(int segmentIndex, int totalSegments)
    {
        void Update()
        {
            if (segmentIndex <= 0)
            {
                if (IsGuidedPlaying)
                {
                    _logger.LogInformation("Guided follow-up: The entire track has been played.");
                    StopGuidedSession("The entire song has been played");
                }

                return;
            }

            GuidedStatusText = $"No.{segmentIndex + 1} / {totalSegments}part";
            CurrentPositionMilliseconds = 0;
        }

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.CheckAccess())
        {
            Update();
        }
        else
        {
            dispatcher.BeginInvoke(Update);
        }
    }

    private void OnGuidedExitRequested()
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.CheckAccess())
        {
            StopGuidedSession("Exited guided follow-up");
        }
        else
        {
            dispatcher.BeginInvoke(() => StopGuidedSession("Exited guided follow-up"));
        }
    }

    private void StopGuidedSession(string reason)
    {
        var session = _guidedSession;
        if (session != null)
        {
            session.ExitRequested -= OnGuidedExitRequested;
            session.Stop(reason);
            session.Dispose();
            _guidedSession = null;
        }

        if (_guidedWindow != null)
        {
            _guidedWindow.ExitRequested -= OnGuidedExitRequested;
            _guidedWindow.Close();
            _guidedWindow = null;
        }

        IsGuidedPlaying = false;
        GuidedStatusText = string.Empty;
    }

    private bool FilterMusicItem(object item)
    {
        if (item is not PerformanceScore score)
        {
            return false;
        }

        var matchesSearch = string.IsNullOrWhiteSpace(SearchText)
                            || score.DisplayTitle.Contains(SearchText, StringComparison.OrdinalIgnoreCase)
                            || score.Author.Contains(SearchText, StringComparison.OrdinalIgnoreCase)
                            || score.RelativePath.Contains(SearchText, StringComparison.OrdinalIgnoreCase);
        var matchesFormat = string.IsNullOrWhiteSpace(SelectedFormatFilter)
                            || SelectedFormatFilter == "All formats"
                            || score.FormatName == SelectedFormatFilter;
        var matchesInstrument = string.IsNullOrWhiteSpace(SelectedInstrumentFilter)
                                || SelectedInstrumentFilter == "All instruments"
                                || score.Instrument.Split(',', StringSplitOptions.TrimEntries)
                                    .Contains(SelectedInstrumentFilter, StringComparer.OrdinalIgnoreCase);
        return matchesSearch && matchesFormat && matchesInstrument;
    }

    private void RebuildFilters()
    {
        var selectedFormat = SelectedFormatFilter;
        var selectedInstrument = SelectedInstrumentFilter;

        FormatFilters.Clear();
        FormatFilters.Add("All formats");
        foreach (var format in MusicItems.Select(x => x.FormatName).Distinct().Order())
        {
            FormatFilters.Add(format);
        }

        InstrumentFilters.Clear();
        InstrumentFilters.Add("All instruments");
        foreach (var instrument in MusicItems
                     .SelectMany(x => x.Instrument.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                     .Distinct(StringComparer.OrdinalIgnoreCase)
                     .Order())
        {
            InstrumentFilters.Add(instrument);
        }

        SelectedFormatFilter = !string.IsNullOrWhiteSpace(selectedFormat)
                               && FormatFilters.Contains(selectedFormat)
            ? selectedFormat
            : "All formats";
        SelectedInstrumentFilter = !string.IsNullOrWhiteSpace(selectedInstrument)
                                   && InstrumentFilters.Contains(selectedInstrument)
            ? selectedInstrument
            : "All instruments";
        MusicItemsView.Refresh();
    }

    private void SaveSelectedPreference()
    {
        if (SelectedMusicItem == null)
        {
            return;
        }

        SavePreference(SelectedMusicItem);
        _stateStore.Save();
    }

    private void SaveAllPreferences()
    {
        foreach (var item in MusicItems)
        {
            SavePreference(item);
        }

        _stateStore.Save();
    }

    private void SavePreference(PerformanceScore score)
    {
        _stateStore.State.Items[score.RelativePath] = new MusicItemPreference
        {
            OutputProfileName = score.OutputProfileName,
            Transpose = score.Transpose,
            DisabledTrackIndexes = score.Tracks.Where(x => !x.IsEnabled).Select(x => x.Index).ToList()
        };
    }

    private void AddMusicFolderToHistory(string folder)
    {
        var existingItem = MusicFolderHistory.FirstOrDefault(x =>
            string.Equals(x.FullPath, folder, StringComparison.OrdinalIgnoreCase));
        if (existingItem != null)
        {
            if (MusicFolderHistory.IndexOf(existingItem) == 0)
            {
                return;
            }

            MusicFolderHistory.Remove(existingItem);
        }

        MusicFolderHistory.Insert(0, new MusicFolderHistoryItem(folder));
        SaveMusicFolderHistory();
    }

    private void SaveMusicFolderHistory()
    {
        _stateStore.State.MusicFolderHistory = [.. MusicFolderHistory.Select(x => x.FullPath)];
        _stateStore.Save();
    }

    private void RestorePlaybackState()
    {
        if (SelectedMusicItem == null)
        {
            CurrentMusicItem = null;
            CurrentPositionMilliseconds = 0;
            TotalDurationMilliseconds = 1;
            CurrentTimeText = "00:00";
            TotalTimeText = "00:00";
            CurrentTrackName = "Not played";
            return;
        }

        var position = GetSavedPlaybackPosition(SelectedMusicItem);
        UpdateStoppedPlaybackDisplay(SelectedMusicItem, position);
        if (!string.Equals(
                _stateStore.State.CurrentTrackFullPath,
                SelectedMusicItem.FullPath,
                StringComparison.OrdinalIgnoreCase))
        {
            SavePlaybackState(SelectedMusicItem, TimeSpan.Zero, true);
        }
    }

    private TimeSpan GetSavedPlaybackPosition(PerformanceScore score)
    {
        if (!string.Equals(
                _stateStore.State.CurrentTrackFullPath,
                score.FullPath,
                StringComparison.OrdinalIgnoreCase))
        {
            return TimeSpan.Zero;
        }

        var milliseconds = _stateStore.State.CurrentPositionMilliseconds;
        if (double.IsNaN(milliseconds) || double.IsInfinity(milliseconds) || milliseconds <= 0)
        {
            return TimeSpan.Zero;
        }

        return TimeSpan.FromMilliseconds(Math.Min(milliseconds, score.Duration.TotalMilliseconds));
    }

    private void UpdateStoppedPlaybackDisplay(PerformanceScore score, TimeSpan position)
    {
        CurrentMusicItem = score;
        position = position > score.Duration ? score.Duration : position;
        CurrentPositionMilliseconds = position.TotalMilliseconds;
        TotalDurationMilliseconds = Math.Max(1, score.Duration.TotalMilliseconds);
        CurrentTimeText = FormatTime(position);
        TotalTimeText = FormatTime(score.Duration);
        CurrentTrackName = score.DisplayTitle;
    }

    private void SavePlaybackState(PerformanceScore score, TimeSpan position, bool force = false)
    {
        var pathChanged = !string.Equals(
            _lastSavedPlaybackPath,
            score.FullPath,
            StringComparison.OrdinalIgnoreCase);
        var playbackSecond = Math.Max(0, (long)position.TotalSeconds);

        _stateStore.State.CurrentTrackFullPath = score.FullPath;
        _stateStore.State.CurrentPositionMilliseconds = Math.Max(0, position.TotalMilliseconds);
        if (!force && !pathChanged && playbackSecond == _lastSavedPlaybackSecond)
        {
            return;
        }

        _lastSavedPlaybackPath = score.FullPath;
        _lastSavedPlaybackSecond = playbackSecond;
        _stateStore.Save();
    }

    private void OnMusicItemsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        HasMusicItems = MusicItems.Count > 0;
    }

    private void OnLibraryFilesChanged(object? sender, EventArgs e)
    {
        _ = Application.Current.Dispatcher.InvokeAsync(RefreshLibraryAsync).Task.Unwrap();
    }

    private void OnScoreParseFailed(object? sender, MusicScoreParseFailedEventArgs e)
    {
        _ = Application.Current.Dispatcher.BeginInvoke(() =>
        {
            _snackbarService.Show(
                "Score parsing failed",
                $"Skipped {Path.GetFileName(e.FilePath)}: {e.ErrorMessage}",
                ControlAppearance.Caution,
                null,
                TimeSpan.FromSeconds(5));
        });
    }

    private void OnPlaybackSnapshotChanged(object? sender, PlaybackSnapshot snapshot)
    {
        var playbackQueue = _activePlaybackQueue;
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (!_isSeeking)
            {
                CurrentPositionMilliseconds = snapshot.Position.TotalMilliseconds;
                CurrentTimeText = FormatTime(snapshot.Position);
            }

            TotalDurationMilliseconds = Math.Max(1, snapshot.Duration.TotalMilliseconds);
            TotalTimeText = FormatTime(snapshot.Duration);
            CurrentTrackName = string.IsNullOrWhiteSpace(snapshot.TrackName) ? "Not played" : snapshot.TrackName;
            IsPlaying = snapshot.State == MusicPlaybackState.Playing;
            IsPaused = snapshot.State == MusicPlaybackState.Paused;

            if (snapshot.QueueIndex >= 0
                && snapshot.QueueIndex < playbackQueue.Count)
            {
                var currentItem = playbackQueue[snapshot.QueueIndex];
                CurrentMusicItem = currentItem;
                if (!ReferenceEquals(SelectedMusicItem, currentItem))
                {
                    SelectedMusicItem = currentItem;
                }

                if (snapshot.State is MusicPlaybackState.Playing or MusicPlaybackState.Paused)
                {
                    SavePlaybackState(
                        currentItem,
                        snapshot.Position,
                        snapshot.State == MusicPlaybackState.Paused);
                }
            }
        });
    }

    private MusicInputMode GetInputMode()
    {
        return UseBackgroundInput
            ? MusicInputMode.BackgroundPostMessage
            : MusicInputMode.ForegroundSendInput;
    }

    private static string GetPlaybackModeText(MusicPlaybackMode mode)
    {
        return mode switch
        {
            MusicPlaybackMode.SingleLoop => "single loop",
            MusicPlaybackMode.Shuffle => "shuffle",
            _ => "Play sequentially"
        };
    }

    private static string FormatTime(TimeSpan time)
    {
        return time.TotalHours >= 1
            ? time.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture)
            : time.ToString(@"mm\:ss", CultureInfo.InvariantCulture);
    }

    private static string GetFolderDisplayName(string folder)
    {
        var trimmedPath = folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var folderName = Path.GetFileName(trimmedPath);
        return string.IsNullOrWhiteSpace(folderName) ? folder : folderName;
    }
}

public sealed class MusicFolderHistoryItem(string fullPath)
{
    public string FullPath { get; } = fullPath;

    public string DisplayName
    {
        get
        {
            var trimmedPath = FullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var folderName = Path.GetFileName(trimmedPath);
            return string.IsNullOrWhiteSpace(folderName) ? FullPath : folderName;
        }
    }
}
