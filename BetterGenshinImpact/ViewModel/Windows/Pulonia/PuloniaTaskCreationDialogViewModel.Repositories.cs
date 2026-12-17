using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using BetterGenshinImpact.Core.Script;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Script.Repositories;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.View.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterGenshinImpact.ViewModel.Windows.Pulonia;

/// <summary>Create a pop-up window for warehouse switching and management, and only load resources for the current selection. </summary>
public partial class PuloniaTaskCreationDialogViewModel
{
    /// <summary>Replacing the warehouse list, the selection change caused by binding cannot start index loading again. </summary>
    private bool _isUpdatingRepositories;

    /// <summary>The pop-up window has been closed, and background requests must not fill in resources or submit creation results again. </summary>
    private bool _isClosed;

    /// <summary>Current index request, cancel waiting for source lock and background reading when closing the pop-up window. </summary>
    private CancellationTokenSource? _resourceLoadCancellationTokenSource;

    /// <summary>Add the stable identity that is preferred after the warehouse is completed. </summary>
    private string? _repositoryToSelect;

    /// <summary>The shared configuration of the official channel only listens after the resource selector is initialized and unsubscribes when it is closed. </summary>
    private ScriptConfig? _repositoryDisplayConfig;

    /// <summary>The open status of the management window only prevents parent window operations and does not mean that task resources are being read or extracted. </summary>
    [ObservableProperty]
    private bool _isRepositoryManagerOpen;

    /// <summary>Top selector's repository list, containing only sources that have not been removed. </summary>
    [ObservableProperty]
    private ObservableCollection<ScriptRepositoryRegistration> _repositories = [];

    /// <summary>Wrap the display item of the original registered object, provide short source and type, and do not change the identity of the task resource. </summary>
    [ObservableProperty]
    private ObservableCollection<PuloniaRepositoryChoiceViewModel> _repositoryChoices = [];

    /// <summary>The currently browsed warehouse does not affect the source of any existing tasks. </summary>
    [ObservableProperty]
    private ScriptRepositoryRegistration? _selectedRepository;

    /// <summary>Map tracking and JS display warehouse management, other tasks still use their respective resource entrances. </summary>
    public bool SupportsRepositories => SelectedDefinition?.TaskType is "javascript" or "pathing";

    /// <summary>Disable repository management during index reading, adding sources, or confirming tasks to avoid mixing selections. </summary>
    public bool CanManageRepositories => SupportsRepositories && !IsBusy && !IsRepositoryManagerOpen && !_isClosed;

    /// <summary>Guide the user to manage the current source in a separate window when it is not downloaded, failed to read, or has no resources. </summary>
    public bool ShowRepositoryGuidance => SupportsRepositories && !IsBusy && _allResources.Count == 0;

    /// <summary>The source management description corresponding to the empty status, the preview will not automatically trigger the download. </summary>
    public string RepositoryGuidance => SelectedRepository is { IsRemote: true } repository && !Directory.Exists(repository.Directory)
        ? "The current warehouse has not been synchronized yet, please open warehouse management synchronization resources." : "There are no optional resources in the current warehouse. You can open warehouse management to modify or add sources.";

    /// <summary>Shows the current local location to help distinguish the warehouse with the same name from the development directory. </summary>
    public string SelectedRepositoryDirectory => SelectedRepository?.Directory ?? "Please select or add a warehouse";

    /// <summary>Refresh the list and restore the current or last selection; only directory information, no indexes from other warehouses are read. </summary>
    private async Task ReloadRepositoriesAsync(CancellationToken ct)
    {
        var preferredId = _repositoryToSelect ?? SelectedRepository?.Id
            ?? await _resourceCatalog.Repositories.GetSelectedRepositoryIdAsync(SelectedDefinition!.TaskType, ct);
        var repositories = await _resourceCatalog.Repositories.GetRepositoriesAsync(ct);
        ct.ThrowIfCancellationRequested();
        _isUpdatingRepositories = true;
        try
        {
            Repositories = new ObservableCollection<ScriptRepositoryRegistration>(repositories);
            if (_repositoryDisplayConfig is null)
            {
                // Dialog ViewModel is new directly from the window, without injection entry, and temporarily reads the configuration root (see section 5 of task-context-removal.md)
                _repositoryDisplayConfig = BetterGenshinImpact.Service.ConfigService.Config!.ScriptConfig;
                _repositoryDisplayConfig.PropertyChanged += OnRepositoryDisplayConfigChanged;
            }
            RepositoryChoices = new ObservableCollection<PuloniaRepositoryChoiceViewModel>(
                PuloniaRepositoryChoiceViewModel.CreateChoices(repositories, _repositoryDisplayConfig.SelectedChannelName));
            SelectedRepository = Repositories.FirstOrDefault(r => r.Id == preferredId)
                ?? Repositories.FirstOrDefault(r => string.Equals(r.Directory, ScriptRepoUpdater.CenterRepoPath,
                    StringComparison.OrdinalIgnoreCase))
                ?? Repositories.FirstOrDefault();
            _repositoryToSelect = null;
        }
        finally { _isUpdatingRepositories = false; }
    }

    /// <summary>Official channel changes only refresh existing display items, and do not rebuild the list, re-select or read warehouse resources. </summary>
    private void OnRepositoryDisplayConfigChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (_isClosed || args.PropertyName != nameof(ScriptConfig.SelectedChannelName)) return;
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess()) RefreshRepositoryDisplayChannel();
        else dispatcher.BeginInvoke(RefreshRepositoryDisplayChannel);
    }

    /// <summary>Official channel summaries are propagated through the UI thread, and queued notifications are no longer processed for closed windows. </summary>
    private void RefreshRepositoryDisplayChannel()
    {
        if (_isClosed) return;
        foreach (var choice in RepositoryChoices) choice.UpdateOfficialChannel(_repositoryDisplayConfig?.SelectedChannelName);
    }

    /// <summary>When switching sources, first clear the old tree and preview, and then only read the index of the current source. </summary>
    partial void OnSelectedRepositoryChanged(ScriptRepositoryRegistration? value)
    {
        OnPropertyChanged(nameof(SelectedRepositoryDirectory));
        NotifyRepositoryCommands();
        if (_isUpdatingRepositories || _isClosed) return;
        ClearResourceSelection();
        _ = InitializeAsync();
    }

    /// <summary>Clear resource and parameter previews from old sources, and prohibit continued selection of old resources when loading fails. </summary>
    private void ClearResourceSelection()
    {
        _filterCancellationTokenSource?.Cancel();
        _allResources = [];
        FilteredResources = [];
        FilteredResourceTree = [];
        SelectedResourceTreeNode = null;
        SelectedResource = null;
    }

    /// <summary>
    /// Opens the currently selected warehouse management, after closing it refreshes the list and locates the selected source.
    /// Adding local/remote warehouses and removing warehouses are all performed in the management window. Warehouse operations can only be performed when the resource selection is idle.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanManageRepositories))]
    private async Task OpenRepositoryManagerAsync()
    {
        // Stop previews that have lost focus, allowing the management window to obtain the source lock in time when updating the repository.
        IsRepositoryManagerOpen = true;
        _previewCancellationTokenSource?.Cancel();
        ++_previewGeneration;
        IsResourceDetailsLoading = false;
        try
        {
            _repositoryToSelect = BetterGenshinImpact.View.Windows.Pulonia.PuloniaRepositoryManagerWindow.Show(
                _resourceCatalog.Repositories, SelectedRepository?.Id, GetRepositoryDialogOwner());
        }
        catch (Exception ex) when (IsRepositoryOperationError(ex))
        {
            await ThemedMessageBox.ErrorAsync("Unable to open warehouse management:" + ex.Message);
        }
        finally { IsRepositoryManagerOpen = false; }
        if (!_isClosed) await InitializeAsync(forceRefresh: true);
    }

    /// <summary>The modal state of the management window is independent of resource loading, refreshing the parent window button and progress display. </summary>
    partial void OnIsRepositoryManagerOpenChanged(bool value)
    {
        OnPropertyChanged(nameof(IsLoading));
        NotifyRepositoryCommands();
    }

    /// <summary>Refresh the warehouse selector and command executable status. </summary>
    private void NotifyRepositoryCommands()
    {
        OnPropertyChanged(nameof(CanManageRepositories));
        OpenRepositoryManagerCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(ShowRepositoryGuidance));
        OnPropertyChanged(nameof(RepositoryGuidance));
    }

    /// <summary>Convergence repository input, disk, and pull errors that can be reported to the user. </summary>
    private static bool IsRepositoryOperationError(Exception exception)
        => exception is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException
            or LibGit2Sharp.LibGit2SharpException or Newtonsoft.Json.JsonException or System.Net.Http.HttpRequestException;

    /// <summary>The input and directory dialog follows the currently active window to avoid appearing behind the creation pop-up window. </summary>
    private static Window? GetRepositoryDialogOwner()
        => Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? Application.Current?.MainWindow;

    /// <summary>Closing any entry will cancel the resource request. Background reads before task confirmation must not be submitted after closing. </summary>
    public void Close()
    {
        if (_isClosed) return;
        _isClosed = true;
        if (_repositoryDisplayConfig is not null)
            _repositoryDisplayConfig.PropertyChanged -= OnRepositoryDisplayConfigChanged;
        ++_previewGeneration;
        _resourceLoadCancellationTokenSource?.Cancel();
        _previewCancellationTokenSource?.Cancel();
        _filterCancellationTokenSource?.Cancel();
        // The window has been closed, deleting the currently previewed one-time directory.
        ReleasePreview();
        NotifyRepositoryCommands();
    }
}
