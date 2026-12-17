using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Model;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.ViewModel.Pages.Pulonia;
using BetterGenshinImpact.Service.Instance;
using BetterGenshinImpact.View.Controls.Webview;
using BetterGenshinImpact.View.Pages;
using BetterGenshinImpact.View.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Wpf.Ui;
using Wpf.Ui.Violeta.Controls;

namespace BetterGenshinImpact.ViewModel.Windows;

/// <summary>
/// The Yuanshin management interface in the master instance reuses existing storage, initiators, and IPC services to manage the instance life cycle.
/// </summary>
public sealed partial class CloudWebInstanceWindowViewModel : ObservableObject, IDisposable
{
    /// <summary>Instance directory and name verification service. </summary>
    private readonly WebViewInstanceStore _store;

    /// <summary>Stand-alone process launcher. </summary>
    private readonly WebViewInstanceLauncher _launcher;

    /// <summary>Online connection, window activation and closing services. </summary>
    private readonly InstanceService _instanceService;

    /// <summary>Independent task name query service. </summary>
    private readonly SoloTaskRegistry _registry;

    /// <summary> Return to the main interface and open the task page. </summary>
    private readonly INavigationService _navigationService;

    /// <summary>Pulonia Account Service: Write its current account when creating a new instance. </summary>
    private readonly IPuloniaAccountService _accounts;

    /// <summary>Only check instance process and directory changes during the duration of the window. </summary>
    private readonly DispatcherTimer _refreshTimer;

    /// <summary>Cancel the startup wait after the window is closed to avoid asynchronous operations from continuing to update the released interface. </summary>
    private readonly CancellationTokenSource _lifetimeCancellation = new();

    /// <summary>Prevent repeated release and background event access to closed windows. </summary>
    private bool _disposed;

    /// <summary>A collection of rows reused by instance name. Refreshing does not change the position of the list that the user is viewing. </summary>
    public ObservableCollection<CloudWebInstanceRowViewModel> Instances { get; } = [];

    /// <summary>Whether there is an instance for list and first use prompt switching. </summary>
    public bool HasInstances => Instances.Count > 0;

    /// <summary>Compact summary at the top, the number of online processes is not called the number of ready games. </summary>
    public string SummaryText => $"{Instances.Count} instances · {Instances.Count(row => row.IsRunning)} running";

    /// <summary>Expand the new form above the list. </summary>
    [ObservableProperty]
    private bool _isCreating;

    /// <summary>The instance name entered by the user, the specific rules are still uniformly verified by the storage service. </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateAndLaunchCommand))]
    private string _newInstanceName = string.Empty;

    /// <summary>Validation error in new form. </summary>
    [ObservableProperty]
    private string? _creationError;

    /// <summary> will be displayed in the window when the operation fails or the directory fails to be read, to avoid repeated pop-ups of polling. </summary>
    [ObservableProperty]
    private string? _errorMessage;

    /// <summary>The current operation prompt is displayed together with the progress ring at the top. </summary>
    [ObservableProperty]
    private string _operationText = string.Empty;

    /// <summary>Disable modification commands during unconfirmed operations to prevent startup, deletion and shutdown from interleaving. </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(BeginCreateCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelCreateCommand))]
    [NotifyCanExecuteChangedFor(nameof(CreateAndLaunchCommand))]
    private bool _isOperationPending;

    /// <summary>The current account that can be selected when creating a new instance: all accounts in the account directory, the first one by default. </summary>
    public ObservableCollection<PuloniaAccountChoiceViewModel> AccountOptions { get; } = [];

    /// <summary>The current account ID of the newly created instance; it is null when the account directory fails to be read. When the new instance is used for the first time, it will get the first account. </summary>
    [ObservableProperty]
    private string? _newInstanceAccountId;

    /// <summary>The "Current Account" drop-down box is displayed only when the account directory has multiple accounts; when there is only one account, it is the current account of the new instance. </summary>
    public bool ShowAccountChoice => AccountOptions.Count > 1;

    /// <summary>The window responds to the closing request; ViewModel does not directly operate the window control. </summary>
    public event EventHandler? CloseRequested;

    /// <summary>Create management window state, subscribe to IPC changes and initiate lightweight process state refresh. </summary>
    public CloudWebInstanceWindowViewModel(
        WebViewInstanceStore store,
        WebViewInstanceLauncher launcher,
        InstanceService instanceService,
        SoloTaskRegistry registry,
        INavigationService navigationService,
        IPuloniaAccountService accounts)
    {
        _store = store;
        _launcher = launcher;
        _instanceService = instanceService;
        _registry = registry;
        _navigationService = navigationService;
        _accounts = accounts;
        _refreshTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _refreshTimer.Tick += OnInstancesChanged;
        _instanceService.ConnectedInstancesChanged += OnInstancesChanged;
        _instanceService.SoloTaskStatusesChanged += OnInstancesChanged;
        RefreshInstances();
        _refreshTimer.Start();
    }

    /// <summary>Synchronize the permissions of each row immediately at the beginning and end of the operation. </summary>
    partial void OnIsOperationPendingChanged(bool value)
    {
        RefreshInstances();
    }

    /// <summary>Whether editing of the instance is currently allowed. </summary>
    private bool CanEdit() => !_disposed && !IsOperationPending;

    /// <summary>Only non-empty names are allowed to be submitted; complete verification is performed when submitting. </summary>
    private bool CanCreateAndLaunch() => CanEdit() && !string.IsNullOrWhiteSpace(NewInstanceName);

    /// <summary>Expand the inline new form, retaining unsubmitted names. </summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task BeginCreateAsync()
    {
        CreationError = null;
        ErrorMessage = null;
        IsCreating = true;
        await LoadAccountOptionsAsync();
    }

    /// <summary>Read the account directory as the "current account" option of the new instance, defaulting to the first account; the drop-down box will not be displayed when the read fails. </summary>
    private async Task LoadAccountOptionsAsync()
    {
        try
        {
            var settings = await _accounts.LoadAccountsAsync(_lifetimeCancellation.Token);
            if (_disposed)
            {
                return;
            }

            var selected = settings.Accounts.Any(account => account.Id == NewInstanceAccountId)
                ? NewInstanceAccountId
                : settings.Accounts.FirstOrDefault()?.Id;
            AccountOptions.Clear();
            foreach (var account in settings.Accounts)
            {
                AccountOptions.Add(new PuloniaAccountChoiceViewModel(account));
            }

            NewInstanceAccountId = selected;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AccountOptions.Clear();
            NewInstanceAccountId = null;
            CreationError = "Failed to read the account directory. The first account in the account list will be taken when the new instance is used for the first time:" + ex.Message;
        }
        catch (OperationCanceledException) when (_disposed)
        {
            // The window has been closed and the interface will no longer be updated.
        }

        OnPropertyChanged(nameof(ShowAccountChoice));
    }

    /// <summary>
    /// Write the selected account into the settings of the new instance (instance key <c>webview:&lt;lowercase instance name &gt;</c>); if the writing fails, it will only prompt that the new instance will take the first account when it is used for the first time.
    /// </summary>
    /// <param name="name">Created instance name</param>
    private async Task SaveNewInstanceAccountAsync(string name)
    {
        if (NewInstanceAccountId is not { } accountId)
        {
            return;
        }

        try
        {
            await _accounts.SetCurrentAccountAsync(PuloniaInstanceKey.ForWebView(name), accountId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ErrorMessage = $"The instance was created, but its current account could not be set: {ex.Message}. This can be modified later in the instance menu in the title bar of the main window.";
        }
    }

    /// <summary>Collapse the form without creating any instance or browser data. </summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void CancelCreate()
    {
        IsCreating = false;
        NewInstanceName = string.Empty;
        CreationError = null;
    }

    /// <summary>After verifying the name, create an instance and open the game. The first login is completed in the independent game window. </summary>
    [RelayCommand(CanExecute = nameof(CanCreateAndLaunch))]
    private async Task CreateAndLaunchAsync()
    {
        CreationError = null;
        ErrorMessage = null;
        // If a runtime is missing, explain and guide the installation first to avoid creating an instance and then starting a process that is doomed to fail.
        if (!await WebViewRuntimePrompt.EnsureAvailableAsync())
        {
            return;
        }

        string name;
        try
        {
            name = _store.Create(NewInstanceName);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            CreationError = ex.Message;
            return;
        }

        // The current account is written before the new instance process is started. The account is selected when the process reads the settings for the first time.
        await SaveNewInstanceAccountAsync(name);
        IsCreating = false;
        NewInstanceName = string.Empty;
        RefreshInstances();
        var row = Instances.FirstOrDefault(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));
        if (row is not null)
        {
            // After the creation is successful, this line will be retained even if the opening fails. The user can retry directly without creating it again.
            await OpenInstanceAsync(row);
        }
    }

    /// <summary>Determine whether to allow opening the game or viewing the window based on the latest status of the row. </summary>
    private bool CanOpenInstance(CloudWebInstanceRowViewModel? row) => CanEdit() && row?.CanOpen == true;

    /// <summary>Start a separate process when not running; activate the game window via IPC when connected. </summary>
    [RelayCommand(CanExecute = nameof(CanOpenInstance))]
    private async Task OpenInstanceAsync(CloudWebInstanceRowViewModel? row)
    {
        if (row is null || !CanOpenInstance(row))
        {
            return;
        }

        ErrorMessage = null;
        OperationText = $"Opening 「{row.Name}」…";
        IsOperationPending = true;
        try
        {
            if (row.Endpoint is { } endpoint)
            {
                await _instanceService.ActivateChildInstanceAsync(endpoint, _lifetimeCancellation.Token);
            }
            else
            {
                // Check the runtime before starting a new process. If it is missing, explain and guide the installation.
                if (!await WebViewRuntimePrompt.EnsureAvailableAsync())
                {
                    return;
                }

                _launcher.Launch(row.Name);
                // It takes a while for the new process to obtain the instance name mutex, and the running status will be refreshed later.
                await Task.Delay(3000, _lifetimeCancellation.Token);
            }
        }
        catch (OperationCanceledException) when (_disposed)
        {
            // The user closes the management window and only cancels the interface waiting, and the already opened game continues to run.
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception or IOException or UnauthorizedAccessException or TimeoutException)
        {
            ErrorMessage = $"Failed to open instance: {ex.Message}";
        }
        finally
        {
            IsOperationPending = false;
        }
    }

    /// <summary>Only connected instances can be shut down gracefully via IPC. </summary>
    private bool CanCloseInstance(CloudWebInstanceRowViewModel? row) => CanEdit() && row?.CanClose == true;

    /// <summary>After confirmation, shut down the specified instance normally and retain its login status. </summary>
    [RelayCommand(CanExecute = nameof(CanCloseInstance))]
    private async Task CloseInstanceAsync(CloudWebInstanceRowViewModel? row)
    {
        if (row?.Endpoint is not { } endpoint || !CanCloseInstance(row))
        {
            return;
        }

        ErrorMessage = null;
        OperationText = $"Closing '{row.Name}'…";
        IsOperationPending = true;
        try
        {
            var result = await ThemedMessageBox.QuestionAsync(
                $"Close instance '{row.Name}'? \nThe tasks being executed by the instance will also be stopped, and the login status will be retained.",
                "Close the Yuanyuanshin instance");
            if (result == MessageBoxResult.Yes && !_disposed)
            {
                await _instanceService.CloseChildInstanceAsync(endpoint, _lifetimeCancellation.Token);
            }
        }
        catch (OperationCanceledException) when (_disposed)
        {
            // After the management window is closed, it no longer waits for remote confirmation, and the final status of the instance is reflected by the connection event.
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or TimeoutException)
        {
            ErrorMessage = $"Failed to close instance: {ex.Message}";
        }
        finally
        {
            IsOperationPending = false;
        }
    }

    /// <summary>Deletion is allowed only after the instance has completely exited. </summary>
    private bool CanDeleteInstance(CloudWebInstanceRowViewModel? row) => CanEdit() && row?.CanDelete == true;

    /// <summary>Before deleting, clearly state that the login status and web page data will be cleared together, and the storage layer will check the process again. </summary>
    [RelayCommand(CanExecute = nameof(CanDeleteInstance))]
    private async Task DeleteInstanceAsync(CloudWebInstanceRowViewModel? row)
    {
        if (row is null || !CanDeleteInstance(row))
        {
            return;
        }

        ErrorMessage = null;
        OperationText = $"Deleting '{row.Name}'…";
        IsOperationPending = true;
        try
        {
            var result = await ThemedMessageBox.QuestionAsync(
                $"Are you sure you want to delete instance '{row.Name}'? \nThe login status and other WebView data of this instance will be deleted and cannot be restored.",
                "Delete the Yuanyuanshin web version instance");
            if (result == MessageBoxResult.Yes && !_disposed)
            {
                _store.Delete(row.Name);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            ErrorMessage = $"Failed to delete instance: {ex.Message}";
        }
        finally
        {
            IsOperationPending = false;
        }
    }

    /// <summary>Same as deletion, cache clearing is only allowed after the instance has completely exited, to avoid deleting files that are in use by the browser. </summary>
    private bool CanClearCache(CloudWebInstanceRowViewModel? row) => CanDeleteInstance(row);

    /// <summary>Clear the web page cache of the instance and retain the login status; after completion, explain how much space has been released. </summary>
    [RelayCommand(CanExecute = nameof(CanClearCache))]
    private async Task ClearCacheAsync(CloudWebInstanceRowViewModel? row)
    {
        if (row is null || !CanClearCache(row))
        {
            return;
        }

        ErrorMessage = null;
        OperationText = $"Cleaning cache of '{row.Name}'...";
        IsOperationPending = true;
        try
        {
            var result = await Task.Run(() => _store.ClearCache(row.Name));
            var skipped = result.SkippedFiles > 0 ? $", {result.SkippedFiles} files in use, skipped" : string.Empty;
            Toast.Success($"The cache of '{row.Name}' has been cleared and {ByteSizeFormatter.Format(result.FreedBytes)}{skipped} has been released. Login status reserved");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            ErrorMessage = $"Failed to clear cache: {ex.Message}";
        }
        finally
        {
            IsOperationPending = false;
        }
    }

    /// <summary>Close the management window first, and then select the execution instance and task parameters through the existing task page. </summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void OpenTasks()
    {
        Close();
        _navigationService.Navigate(typeof(TaskSettingsPage));
    }

    /// <summary>Close the management window without stopping any open games. </summary>
    [RelayCommand]
    private void Close()
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Instance connection, task events and timing checks are unified and switched back to the UI thread of the current window. </summary>
    private void OnInstancesChanged(object? sender, EventArgs e)
    {
        if (_disposed || _refreshTimer.Dispatcher.HasShutdownStarted)
        {
            return;
        }

        if (_refreshTimer.Dispatcher.CheckAccess())
        {
            RefreshInstances();
        }
        else
        {
            _refreshTimer.Dispatcher.BeginInvoke(RefreshInstances);
        }
    }

    /// <summary>Reread the instance list and running status, and try to keep the existing display rows and list positions. </summary>
    private void RefreshInstances()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            var names = _store.List();
            var endpoints = _instanceService.GetConnectedChildInstances()
                .Where(endpoint => endpoint.InstanceType == BetterGiInstanceType.WebView)
                .ToArray();

            // The directory is the only storage for instance names; only actual deleted rows are removed, instances are not removed because the process is offline.
            foreach (var row in Instances.Where(row => !names.Contains(row.Name, StringComparer.OrdinalIgnoreCase)).ToArray())
            {
                Instances.Remove(row);
            }

            for (var index = 0; index < names.Count; index++)
            {
                var name = names[index];
                var row = Instances.FirstOrDefault(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));
                if (row is null)
                {
                    row = new CloudWebInstanceRowViewModel(name);
                    Instances.Insert(index, row);
                }
                else if (Instances.IndexOf(row) != index)
                {
                    Instances.Move(Instances.IndexOf(row), index);
                }

                var endpoint = endpoints.FirstOrDefault(item => string.Equals(item.InstanceName, name, StringComparison.OrdinalIgnoreCase));
                var instance = new CloudWebInstanceItem(name, WebViewInstanceStore.IsRunning(name));
                var status = endpoint is null ? null : _instanceService.GetSoloTaskStatus(endpoint);
                row.Update(instance, endpoint, status, _registry.GetDisplayName, IsOperationPending);
            }

            OnPropertyChanged(nameof(HasInstances));
            OnPropertyChanged(nameof(SummaryText));
            OpenInstanceCommand.NotifyCanExecuteChanged();
            CloseInstanceCommand.NotifyCanExecuteChanged();
            DeleteInstanceCommand.NotifyCanExecuteChanged();
            ClearCacheCommand.NotifyCanExecuteChanged();
            OpenTasksCommand.NotifyCanExecuteChanged();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ErrorMessage = $"Failed to read instance list: {ex.Message}";
        }
    }

    /// <summary>Stop polling, unsubscribe from instance events, and cancel the pending interface wait. </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _refreshTimer.Stop();
        _refreshTimer.Tick -= OnInstancesChanged;
        _instanceService.ConnectedInstancesChanged -= OnInstancesChanged;
        _instanceService.SoloTaskStatusesChanged -= OnInstancesChanged;
        _lifetimeCancellation.Cancel();
        _lifetimeCancellation.Dispose();
    }
}
