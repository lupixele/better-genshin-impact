using System;
using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recorder;
using BetterGenshinImpact.Core.Script;
using BetterGenshinImpact.GameTask.AutoCombo.ComboRun;
using BetterGenshinImpact.GameTask.AutoFight.Strategy;
using BetterGenshinImpact.View.Pages;
using BetterGenshinImpact.ViewModel.Message;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Logging;
using Wpf.Ui;
using Wpf.Ui.Controls;
using Wpf.Ui.Violeta.Controls;

namespace BetterGenshinImpact.ViewModel.Controls.CombatStrategy;

/// <summary>The root VM of the policy selection control, responsible for directory snapshot, selection, recording and life cycle. </summary>
public partial class CombatStrategyPickerViewModel : ObservableObject
{
    /// <summary>Shared recording service. </summary>
    private readonly Lazy<KeyMouseRecordService> _recordService;
    /// <summary>Main window page navigation service. </summary>
    private readonly Lazy<INavigationService> _navigation;
    /// <summary>Notify the view to write back the dependent attributes when the user actually selects the strategy. </summary>
    public event Action<string>? StrategySelected;
    /// <summary>Directory loading cancellation source. </summary>
    private CancellationTokenSource? _loadCts;
    /// <summary>Search for anti-shake cancellation source. </summary>
    private CancellationTokenSource? _searchCts;
    /// <summary>Automatically match page-independent metadata requests and cancel when switching categories. </summary>
    private CancellationTokenSource? _autoMetadataCts;
    /// <summary>Latest directory snapshot; retained after closing. </summary>
    private CombatStrategyCatalogSnapshot? _snapshot;
    /// <summary>Whether the message has been hooked up. </summary>
    private bool _attached;
    /// <summary>Whether the current recording is initiated by this control. </summary>
    private bool _ownsRecording;
    /// <summary>Original value, must be retained when invalid or unsupported. </summary>
    private string? _value;
    /// <summary>Locate the current file when opening the menu; normal refresh retains the browsing directory. </summary>
    private bool _locateCurrentOnRefresh;
    /// <summary>Currently allowed types. </summary>
    public CombatStrategyKind AllowedKinds { get; private set; } = CombatStrategyKind.All;
    /// <summary>The current reference after resolution. </summary>
    [ObservableProperty] private CombatStrategyRef? _current;
    /// <summary>Whether the pop-up panel is open. </summary>
    [ObservableProperty] private bool _isOpen;
    /// <summary>Whether the directory is being scanned. </summary>
    [ObservableProperty] private bool _isLoading;
    /// <summary>Directory loading failure prompt. </summary>
    [ObservableProperty] private string _loadError = "";
    /// <summary>Search text shared by each category. </summary>
    [ObservableProperty] private string _searchText = "";
    /// <summary>Whether any entry is recording. </summary>
    [ObservableProperty] private bool _isRecording;
    /// <summary>Whether the host allows navigation to recording management. </summary>
    [ObservableProperty] private bool _canNavigate;
    /// <summary>First level category list. </summary>
    public ObservableCollection<StrategyCategoryViewModel> Categories { get; } = [];
    /// <summary>The current browsing category, the current strategy will not be changed when switching. </summary>
    [ObservableProperty] private StrategyCategoryViewModel? _selectedCategory;
    /// <summary>The mode or type label of the trigger area. </summary>
    public string Badge => HasWarning ? "!" : Current?.Kind switch
    {
        null or CombatStrategyKind.AutoSelect or CombatStrategyKind.Combo => "automatic",
        CombatStrategyKind.Txt => "txt", CombatStrategyKind.Json => "JSON", _ => "Keyboard and mouse",
    };
    /// <summary>Whether it is in automatic mode, displayed with a stroke label. </summary>
    public bool IsAutomatic => Current?.Kind is null or CombatStrategyKind.AutoSelect or CombatStrategyKind.Combo;
    /// <summary>The current value is invalid, not supported by the entrance, or the combo has not been established. </summary>
    public bool HasWarning => Current is { } current && (!current.Exists || (AllowedKinds & current.Kind) == 0
        || current.Kind == CombatStrategyKind.Combo && AutoComboRuntime.Session == null);
    /// <summary>A fixed warning for the current invalid value, and a warning for building a tree in a combo is displayed in the corresponding category. </summary>
    public string CurrentWarning => Current is { Exists: false } ? $"Current value does not exist: {_value}" : Current is { } current && (AllowedKinds & current.Kind) == 0
        ? $"The current entrance does not support this strategy: {_value}" : "";
    /// <summary>The current recording is initiated by this control, and the trigger area displays the stop operation. </summary>
    public bool IsOwnRecording => _ownsRecording && IsRecording;
    /// <summary>Whether to display the current value warning. </summary>
    public bool HasCurrentWarning => CurrentWarning.Length > 0;
    /// <summary> Whether to display directory read errors. </summary>
    public bool HasLoadError => LoadError.Length > 0;
    /// <summary>Whether the search box displays a clear button. </summary>
    public bool HasSearchText => SearchText.Length > 0;
    /// <summary>Trigger area displays text. </summary>
    public string TriggerText => IsOwnRecording ? "Recording... Click to stop"
        : Current is { Exists: false } ? $"{_value}(does not exist)" : Current?.DisplayName ?? "Match by team";
    /// <summary>The directory part of the manual strategy is displayed in secondary text color. </summary>
    public string TriggerDirectory => !IsAutomatic && Current is { Exists: true } && !IsOwnRecording
        && Current.DisplayName.LastIndexOf(" / ", StringComparison.Ordinal) is var index && index >= 0
            ? Current.DisplayName[..(index + 3)] : "";
    /// <summary>The policy file name or automatic mode description of the trigger zone. </summary>
    public string TriggerName => TriggerDirectory.Length > 0 ? TriggerText[TriggerDirectory.Length..] : TriggerText;
    /// <summary>Trigger zone complete prompt. </summary>
    public string ToolTipText => $"{Current?.Value}\n{Current?.Path}\n{CombatStrategyMetadataProvider.GetCachedSummary(Current?.Path)}"
        + (HasWarning ? "\n" + (CurrentWarning.Length > 0 ? CurrentWarning : "The automatic combo has not been established yet") : "");
    /// <summary>The name of the accessibility trigger zone. </summary>
    public string AutomationName => $"Combat Strategy: {Badge} {TriggerText}";
    /// <summary>Whether the current recording category is keyboard and mouse. </summary>
    public bool IsKeyMouseCategory => SelectedCategory?.Kind == CombatStrategyKind.KeyMouse;
    /// <summary>Whether to display the script warehouse button. </summary>
    public bool ShowRepository => SelectedCategory?.Kind is CombatStrategyKind.Txt or CombatStrategyKind.Json or CombatStrategyKind.AutoSelect;
    /// <summary>Whether the record button is available. </summary>
    public bool CanStartRecord => !IsRecording;
    /// <summary>The recording page jump is only displayed in the main window. </summary>
    public bool ShowRecordManagement => IsKeyMouseCategory && CanNavigate;
    /// <summary>When there is no matching result in the current category, you can jump directly to other categories. </summary>
    public IEnumerable<StrategyBrowserViewModel> SearchAlternatives => Categories.OfType<StrategyBrowserViewModel>()
        .Where(b => b != SelectedCategory && b.MatchCount > 0);
    /// <summary>Suggestions for booting and recording when hotkeys are not configured. </summary>
    public string RecordHint => "Suitable for scenes with fixed positions, such as secret realms and bosses. It is recommended that a single paragraph macro should not exceed 20 seconds."
        + (string.IsNullOrWhiteSpace(Service.ConfigService.Config?.HotKeyConfig.KeyMouseMacroRecordHotkey)
            ? "Keyboard and mouse recording hotkeys can be configured in hotkey settings." : "Recording hotkeys can be stopped using keyboard and mouse.");

    /// <summary>Each control creates its own VM and reuses global recording and navigation services. </summary>
    public CombatStrategyPickerViewModel(KeyMouseRecordService recordService, INavigationService navigation)
        : this(() => recordService, () => navigation)
    {
    }

    /// <summary>Delay the acquisition of services. When constructing a dedicated setting template, only the display state is created and the application host is not started. </summary>
    internal CombatStrategyPickerViewModel(Func<KeyMouseRecordService> recordService, Func<INavigationService> navigation)
    {
        _recordService = new Lazy<KeyMouseRecordService>(recordService);
        _navigation = new Lazy<INavigationService>(navigation);
        SetAllowedKinds(CombatStrategyKind.All);
    }

    /// <summary>Rebuild categories according to the types allowed by the entry, and do not scan the disk in the closed state. </summary>
    public void SetAllowedKinds(CombatStrategyKind kinds)
    {
        // After the entry type is changed, the old scan results cannot be written back to the new category.
        _loadCts?.Cancel();
        _autoMetadataCts?.Cancel();
        _searchCts?.Cancel();
        foreach (var category in Categories) category.CancelLoading();
        AllowedKinds = kinds;
        _snapshot = null;
        Categories.Clear();
        if (kinds.HasFlag(CombatStrategyKind.AutoSelect)) Categories.Add(new AutoMatchCategoryViewModel(Select, ShowErrors));
        if (kinds.HasFlag(CombatStrategyKind.Combo)) Categories.Add(new ComboCategoryViewModel(Select));
        foreach (var (kind, title) in new[] { (CombatStrategyKind.Txt, "text strategy"), (CombatStrategyKind.Json, "JSON strategy"), (CombatStrategyKind.KeyMouse, "Keyboard and mouse recording") })
            if (kinds.HasFlag(kind)) Categories.Add(new StrategyBrowserViewModel(kind, title, Select));
        SelectedCategory = Categories.FirstOrDefault(c => c.Kind == Current?.Kind) ?? Categories.FirstOrDefault();
        NotifyTrigger();
        if (IsOpen) _ = RefreshAsync();
    }

    /// <summary>Changes from external bindings only update the display, and invalid values ​​are not automatically overwritten. </summary>
    public void SetCurrent(string? value)
    {
        _value = value;
        Current = CombatStrategyResolver.Parse(value);
        foreach (var browser in Categories.OfType<StrategyBrowserViewModel>()) browser.SetCurrent(Current.Path);
        if (Categories.OfType<AutoMatchCategoryViewModel>().FirstOrDefault() is { } auto)
        {
            // Check the synchronization range when switching configuration externally, and the configuration will not be written back just because a certain row is browsed.
            for (var i = 0; i < auto.Scopes.Count; i++)
            {
                var scope = auto.Scopes[i];
                var isCurrent = string.Equals(scope.Value, Current.Value, StringComparison.OrdinalIgnoreCase);
                if (scope.IsCurrent != isCurrent) auto.Scopes[i] = scope with { IsCurrent = isCurrent };
            }
            auto.SelectedScope = auto.Scopes.FirstOrDefault(s => s.IsCurrent) ?? auto.Scopes.FirstOrDefault();
        }
        NotifyTrigger();
    }

    /// <summary> Subscribe to weak reference messages in pairs when the control is loaded. </summary>
    public void Attach(bool canNavigate)
    {
        CanNavigate = canNavigate;
        IsRecording = _recordService.Value.IsRecording;
        if (_attached) return;
        _attached = true;
        WeakReferenceMessenger.Default.Register<KeyMouseRecordStateChangedMessage>(this, static (recipient, message) =>
        {
            var vm = (CombatStrategyPickerViewModel)recipient;
            vm.IsRecording = message.IsRecording;
            if (!message.IsRecording) vm._ownsRecording = false;
            vm.NotifyTrigger();
        });
        WeakReferenceMessenger.Default.Register<KeyMouseRecordSavedMessage>(this, static (recipient, message) =>
        {
            var vm = (CombatStrategyPickerViewModel)recipient;
            if (!ReferenceEquals(message.Requester, vm)) return;
            vm.Select(CombatStrategyResolver.Parse(message.Path));
            App.GetService<ISnackbarService>()?.Show("Saved and selected", "Can be renamed in recording management", ControlAppearance.Success, null, TimeSpan.FromSeconds(3));
        });
    }

    /// <summary>The loading source and message are released when the control is unloaded; the recording file is still saved by the service. </summary>
    public void Detach()
    {
        Close();
        WeakReferenceMessenger.Default.UnregisterAll(this);
        _attached = false;
        _ownsRecording = false;
    }

    /// <summary>Open the selector via Alt+↓. </summary>
    [RelayCommand]
    private void Show() => IsOpen = true;

    /// <summary>When opening, locate the current strategy and load a new snapshot. The existing list can be displayed immediately. </summary>
    [RelayCommand]
    private void Opened()
    {
        if (_ownsRecording && IsRecording) { _recordService.Value.Stop(); IsOpen = false; return; }
        SetCurrent(_value);
        ClearSearch();
        SelectedCategory = Categories.FirstOrDefault(c => c.Kind == Current?.Kind) ?? Categories.FirstOrDefault();
        if (SelectedCategory is ComboCategoryViewModel combo) combo.Refresh();
        _locateCurrentOnRefresh = true;
        // A new request is started immediately every time it is opened, and the execution status of the last asynchronous command is not allowed to prevent reopening.
        _ = RefreshAsync();
    }

    /// <summary>Reload the directory after canceling the old scan, the failure is displayed in the panel and retry is provided. </summary>
    [RelayCommand]
    public async Task RefreshAsync()
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        var cts = _loadCts = new();
        var ct = cts.Token;
        IsLoading = _snapshot == null;
        LoadError = "";
        try
        {
            var snapshot = await CombatStrategyCatalog.LoadAsync(AllowedKinds, ct);
            ct.ThrowIfCancellationRequested();
            ApplySnapshot(snapshot, _locateCurrentOnRefresh);
            if (SelectedCategory is AutoMatchCategoryViewModel auto) await LoadAutoMetadataAsync(auto, ct);
            _locateCurrentOnRefresh = false;
            OnPropertyChanged(nameof(SearchAlternatives));
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (ct.IsCancellationRequested) return;
            LoadError = "Failed to read directory:" + ex.Message;
            App.GetLogger<CombatStrategyPickerViewModel>().LogWarning(ex, "Failed to read combat strategy directory");
        }
        finally { if (ReferenceEquals(_loadCts, cts)) IsLoading = false; }
    }

    /// <summary>Apply catalog snapshots to each category; separate loading and display to facilitate verification of the real view. </summary>
    public void ApplySnapshot(CombatStrategyCatalogSnapshot snapshot, bool locateCurrent = false)
    {
        _snapshot = snapshot;
        foreach (var browser in Categories.OfType<StrategyBrowserViewModel>())
        {
            if (snapshot.Roots.TryGetValue(browser.Kind, out var root))
                browser.SetRoot(root, locateCurrent && browser.Kind == Current?.Kind ? Current.Path : null);
            browser.SetCurrent(Current?.Path);
            browser.SetActive(IsOpen && ReferenceEquals(browser, SelectedCategory));
        }
        if (Categories.OfType<AutoMatchCategoryViewModel>().FirstOrDefault() is { } auto)
        {
            auto.Scopes.Clear();
            foreach (var node in snapshot.AutoMatchScopes)
            {
                var value = node.RelativePath.Length == 0 ? CombatStrategyResolver.AutoSelectName : CombatStrategyResolver.AutoScopePrefix + node.RelativePath;
                auto.Scopes.Add(new(node, string.Equals(Current?.Value, value, StringComparison.OrdinalIgnoreCase)));
            }
            auto.SelectedScope = auto.Scopes.FirstOrDefault(s => s.IsCurrent) ?? auto.Scopes.FirstOrDefault();
        }
    }

    /// <summary>Cancel catalog, search and metadata reading when closing, retaining the last snapshot. </summary>
    [RelayCommand]
    public void Close()
    {
        IsOpen = false;
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = null;
        IsLoading = false;
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = null;
        _autoMetadataCts?.Cancel();
        _autoMetadataCts?.Dispose();
        _autoMetadataCts = null;
        foreach (var browser in Categories.OfType<StrategyBrowserViewModel>()) browser.SetActive(false);
        NotifyTrigger();
    }

    /// <summary>Exit the search or close the panel for Esc. </summary>
    [RelayCommand]
    private void Escape()
    {
        if (SearchText.Length > 0) ClearSearch();
        else if (SelectedCategory is StrategyBrowserViewModel { IsSearching: true } browser) browser.ApplySearch("");
        else Close();
    }

    /// <summary>Open the resource manager in the current browsing directory; create the directory first if it does not exist. </summary>
    [RelayCommand]
    private void OpenFolder()
    {
        var root = Global.Absolute(IsKeyMouseCategory ? @"User\KeyMouseScript" : @"User\AutoFight");
        var folder = Path.Combine(root, (SelectedCategory as StrategyBrowserViewModel)?.FolderRelativePath ?? "");
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start("explorer.exe", $"\"{folder}\"");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            LoadError = "Failed to open directory:" + ex.Message;
        }
    }

    /// <summary>Open the script repository. </summary>
    [RelayCommand]
    private void OpenRepository()
    {
        Close();
        ScriptRepoUpdater.Instance.OpenScriptRepoWindow();
    }

    /// <summary>Initiate recording from the control, and the result is automatically selected by the requester ID. </summary>
    [RelayCommand(CanExecute = nameof(CanStartRecord))]
    private async Task RecordAsync()
    {
        Close();
        _ownsRecording = true;
        if (!await _recordService.Value.StartAsync("AutoFight", this)) _ownsRecording = false;
        IsRecording = _recordService.Value.IsRecording;
        NotifyTrigger();
    }

    /// <summary>Only the main window host allows jump recording management. </summary>
    [RelayCommand]
    private void NavigateRecord()
    {
        if (!CanNavigate) return;
        Close();
        _navigation.Value.Navigate(typeof(KeyMouseRecordPage));
    }

    /// <summary> Jump from empty search results to another category, keeping the search text. </summary>
    [RelayCommand]
    private void SwitchCategory(StrategyCategoryViewModel? category)
    {
        if (category != null) SelectedCategory = category;
    }

    /// <summary>Switching categories only changes the browsing content and does not modify the binding value. </summary>
    partial void OnSelectedCategoryChanged(StrategyCategoryViewModel? value)
    {
        _autoMetadataCts?.Cancel();
        _autoMetadataCts?.Dispose();
        _autoMetadataCts = null;
        foreach (var browser in Categories.OfType<StrategyBrowserViewModel>()) browser.SetActive(IsOpen && ReferenceEquals(value, browser));
        if (value is ComboCategoryViewModel combo) combo.Refresh();
        if (value is AutoMatchCategoryViewModel auto && _loadCts != null) _ = LoadAutoMetadataAsync(auto, _loadCts.Token);
        OnPropertyChanged(nameof(IsKeyMouseCategory));
        OnPropertyChanged(nameof(ShowRepository));
        OnPropertyChanged(nameof(ShowRecordManagement));
        OnPropertyChanged(nameof(SearchAlternatives));
    }

    /// <summary>The recording status is synchronized to the record button of all instances. </summary>
    partial void OnIsRecordingChanged(bool value) { OnPropertyChanged(nameof(CanStartRecord)); RecordCommand.NotifyCanExecuteChanged(); NotifyTrigger(); }
    /// <summary>Update the bottom bar when the host’s navigation capabilities change. </summary>
    partial void OnCanNavigateChanged(bool value) => OnPropertyChanged(nameof(ShowRecordManagement));
    /// <summary>Collapse or display the status area when loading error changes. </summary>
    partial void OnLoadErrorChanged(string value) => OnPropertyChanged(nameof(HasLoadError));

    /// <summary>Search uses 150ms anti-shake; clearing takes effect immediately to avoid delayed requests from overwriting incorrect filtering. </summary>
    partial void OnSearchTextChanged(string value)
    {
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = null;
        OnPropertyChanged(nameof(HasSearchText));
        if (value.Length == 0) ApplySearch("");
        else
        {
            _searchCts = new();
            _ = ApplySearchAsync(value, _searchCts.Token);
        }
    }

    /// <summary>Clear search and error filters, including cases where the text was originally empty. </summary>
    [RelayCommand]
    private void ClearSearch()
    {
        _searchCts?.Cancel();
        SearchText = "";
        ApplySearch("");
    }

    /// <summary>Apply the search to all manual categories and only operate on the in-memory directory tree. </summary>
    private void ApplySearch(string text)
    {
        foreach (var browser in Categories.OfType<StrategyBrowserViewModel>()) browser.ApplySearch(text);
        OnPropertyChanged(nameof(SearchAlternatives));
    }

    /// <summary>After anti-shake is completed, only the memory will be searched, and the directory will not be scanned. </summary>
    private async Task ApplySearchAsync(string text, CancellationToken ct)
    {
        try
        {
            await Task.Delay(150, ct);
            ct.ThrowIfCancellationRequested();
            ApplySearch(text);
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Auto-matching page pre-reads the text strategy in the selected range. The number of failures is only counted in this batch, up to 200. </summary>
    private async Task LoadAutoMetadataAsync(AutoMatchCategoryViewModel auto, CancellationToken ct)
    {
        _autoMetadataCts?.Cancel();
        _autoMetadataCts?.Dispose();
        _autoMetadataCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        ct = _autoMetadataCts.Token;
        auto.MetadataStatus = "Checking text policy...";
        auto.ErrorSummary = "";
        try
        {
            var scope = auto.Scopes.FirstOrDefault(s => s.IsCurrent) ?? auto.Scopes.FirstOrDefault();
            if (scope == null) { auto.MetadataStatus = ""; return; }
            var files = CombatStrategyCatalog.Flatten(scope.Node).Take(200).ToArray();
            var metadata = await CombatStrategyMetadataProvider.GetAsync(files, ct);
            ct.ThrowIfCancellationRequested();
            var errors = metadata.Values.Count(m => m.Error != null);
            auto.ErrorSummary = errors > 0 ? $"{errors} text policy parsing failed and will be skipped when matching" : "";
            auto.MetadataStatus = scope.Node.FileCount > 200 ? "Only the first 200 text policies for the current scope are checked."
                : scope.Node.FileCount == 0 ? "There is currently no text strategy in the scope. You can subscribe from the script repository." : "";
            Categories.OfType<StrategyBrowserViewModel>().FirstOrDefault(b => b.Kind == CombatStrategyKind.Txt)?.ApplyMetadata(metadata);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!ct.IsCancellationRequested) auto.MetadataStatus = "Failed to read policy information:" + ex.Message; }
    }

    /// <summary>The specification value is only written back when the user actually selects or when this control is successfully recorded. </summary>
    private void Select(CombatStrategyRef strategy)
    {
        if ((AllowedKinds & strategy.Kind) == 0) return;
        SetCurrent(strategy.Value);
        StrategySelected?.Invoke(strategy.Value);
        Close();
    }

    /// <summary> Switch from automatic matching page to error filtering of text category. </summary>
    private void ShowErrors()
    {
        var browser = Categories.OfType<StrategyBrowserViewModel>().FirstOrDefault(b => b.Kind == CombatStrategyKind.Txt);
        if (browser == null) return;
        ClearSearch();
        SelectedCategory = browser;
        browser.ShowErrorsOnly();
    }

    /// <summary>Refreshes all derived display values ​​of the trigger zone. </summary>
    private void NotifyTrigger()
    {
        foreach (var property in new[] { nameof(Badge), nameof(IsAutomatic), nameof(IsOwnRecording), nameof(HasWarning), nameof(CurrentWarning), nameof(HasCurrentWarning), nameof(TriggerText), nameof(TriggerDirectory), nameof(TriggerName), nameof(ToolTipText), nameof(AutomationName) })
            OnPropertyChanged(property);
    }
}
