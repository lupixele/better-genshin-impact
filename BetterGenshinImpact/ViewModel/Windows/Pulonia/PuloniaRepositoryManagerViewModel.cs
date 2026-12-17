using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using BetterGenshinImpact.Core.Script.Repositories;
using BetterGenshinImpact.Helpers.Win32;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.View.Windows;
using BetterGenshinImpact.View.Windows.Pulonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Meziantou.Framework.Win32;

namespace BetterGenshinImpact.ViewModel.Windows.Pulonia;

/// <summary>The configuration and operation status of the compact warehouse management window, the channel and the old official window are bidirectionally synchronized. </summary>
public partial class PuloniaRepositoryManagerViewModel : ViewModel
{
    /// <summary>Warehouse configuration and fixed directory update service. </summary>
    private readonly PuloniaRepositoryManagementService _service;
    /// <summary>Locate the warehouse selected on the add task page when opening it for the first time. </summary>
    private readonly string? _initialRepositoryId;
    /// <summary>Do not write back the same channel information in reverse during configuration synchronization. </summary>
    private bool _applyingConfig;
    /// <summary>No more background progress or error dialog boxes will be displayed after closing. </summary>
    private bool _closed;
    /// <summary>Cancellation source of window initialization and operation, released when the corresponding request ends. </summary>
    private CancellationTokenSource? _operationCancellation;
    /// <summary>The Credential Manager key used by the old window does not write the authentication token to the repository JSON. </summary>
    private const string CredentialName = "BetterGenshinImpact.GitCredentials";

    /// <summary>The official repository that can be cited is always ranked first. </summary>
    [ObservableProperty] private ObservableCollection<ScriptRepositoryRegistration> _repositories = [];
    /// <summary>The short source display shared by the two windows does not affect the original registration object used by the form and service. </summary>
    [ObservableProperty] private ObservableCollection<PuloniaRepositoryChoiceViewModel> _repositoryChoices = [];
    /// <summary>The repository currently being viewed or edited. </summary>
    [ObservableProperty] private ScriptRepositoryRegistration? _selectedRepository;
    /// <summary>The name of the third-party warehouse can be edited, and the official and local source names are read-only. </summary>
    [ObservableProperty] private string _repositoryName = string.Empty;
    /// <summary>Current remote address; only official custom channels allow editing. </summary>
    [ObservableProperty] private string _remoteUrl = string.Empty;
    /// <summary>Third-party pull branch, official fixed release. </summary>
    [ObservableProperty] private string _branch = "release";
    /// <summary>Official channel name synchronized with ScriptConfig. </summary>
    [ObservableProperty] private string _selectedOfficialChannel = "CNB";
    /// <summary> Whether it is currently loading, saving, pulling or resetting. </summary>
    [ObservableProperty] private bool _isBusy;
    /// <summary>The configuration status and operation results displayed to the user. </summary>
    [ObservableProperty] private string _statusMessage = string.Empty;
    /// <summary> Pull progress, switch to confirm progress after receiving object count. </summary>
    [ObservableProperty] private int _progressValue;
    /// <summary>has not received countable Git progress. </summary>
    [ObservableProperty] private bool _isProgressIndeterminate;
    /// <summary>Current Git stage text. </summary>
    [ObservableProperty] private string _progressText = string.Empty;
    /// <summary>Username in Windows credentials. </summary>
    [ObservableProperty] private string _gitUsername = string.Empty;
    /// <summary>Only Git tokens that reside in Windows memory are explicitly saved to the Windows Credential Manager. </summary>
    [ObservableProperty] private string _gitToken = string.Empty;

    /// <summary>The official interface retains the existing three channels, and third parties do not display multi-remote selectors. </summary>
    public string[] OfficialChannels { get; } = ["CNB", "GitHub", "Custom"];
    /// <summary>The official identity is only determined by the current real registration, and the added draft is maintained in a separate window. </summary>
    public bool IsOfficial => SelectedRepository?.IsOfficial == true;
    /// <summary>The third-party editing area is only available for selected remote sources. </summary>
    public bool IsThirdParty => SelectedRepository is { Kind: "remote", IsOfficial: false };
    /// <summary>The local warehouse only displays directory operations and does not display Git functions. </summary>
    public bool IsLocal => SelectedRepository is { IsRemote: false };
    /// <summary>The Git zone is for hosted origins only. </summary>
    public bool IsRemote => SelectedRepository?.IsRemote == true;
    /// <summary>You cannot switch sources or edit submission configurations during pulling. </summary>
    public bool CanEdit => !IsBusy && !_closed;
    /// <summary>Only custom images can be edited in the official address. </summary>
    public bool CanEditRemoteUrl => CanEdit && (IsThirdParty || IsOfficial && SelectedOfficialChannel == "Custom");
    /// <summary>The fixed position of the current source. </summary>
    public string DirectoryText => SelectedRepository?.Directory ?? string.Empty;
    /// <summary>The operation area clearly displays the real warehouse name targeted by the current action. </summary>
    public string SelectedRepositoryName => SelectedRepository?.Name ?? string.Empty;
    /// <summary>Only unofficial real registrations will display the warehouse removal operation. </summary>
    public bool CanShowRemove => SelectedRepository is { IsOfficial: false };
    /// <summary>The remote source displays a copy of the local warehouse, and the local source displays the user-maintained directory. </summary>
    public string DirectoryLabel => IsRemote ? "local repository copy" : "Local warehouse directory";
    /// <summary>A description of the source type that users see. </summary>
    public string RepositoryKindText => IsOfficial ? "Official repository · cannot be removed" : IsLocal ? "Local repository · Maintained by user" : "Third-party remote warehouse";
    /// <summary>Remote sources use synchronization semantics uniformly, and the first operation is only to create a copy of the local warehouse. </summary>
    public string UpdateButtonText => "Sync warehouse";
    /// <summary>Return to stable identity after closing, allowing the add task page to refresh and locate the source. </summary>
    public string? SelectedRepositoryId => SelectedRepository?.Id;

    /// <summary> Use the resource service of the added page to establish management status and subscribe to the shared configuration of the official channel. </summary>
    public PuloniaRepositoryManagerViewModel(PuloniaRepositoryManagementService service, string? repositoryId)
    {
        _service = service;
        _initialRepositoryId = repositoryId;
        _service.OfficialConfig.PropertyChanged += OnOfficialConfigChanged;
        ApplyOfficialConfig();
        try
        {
            var credential = CredentialManagerHelper.ReadCredential(CredentialName);
            GitUsername = credential?.UserName ?? string.Empty;
            GitToken = credential?.Password ?? string.Empty;
        }
        catch (Exception ex) { StatusMessage = "Unable to read Git certification, you can use a public repository or refill the certification:" + ex.Message; }
    }

    /// <summary>Read the registration record after the window is displayed, and do not download or expand any warehouse content. </summary>
    public Task InitializeAsync() => RunAsync(async ct => await ReloadAsync(_initialRepositoryId, ct));

    /// <summary>Replace the list and restore the same identity, and the removed selection will return to the official list. </summary>
    private async Task ReloadAsync(string? selectedId, CancellationToken ct)
    {
        var repositories = await _service.Repositories.GetRepositoriesAsync(ct);
        ct.ThrowIfCancellationRequested();
        Repositories = new ObservableCollection<ScriptRepositoryRegistration>(repositories);
        RepositoryChoices = new ObservableCollection<PuloniaRepositoryChoiceViewModel>(
            PuloniaRepositoryChoiceViewModel.CreateChoices(repositories, _service.OfficialConfig.SelectedChannelName));
        SelectedRepository = Repositories.FirstOrDefault(r => r.Id == selectedId) ?? Repositories.FirstOrDefault(r => r.IsOfficial);
        FillRepository();
        if (!Directory.Exists(SelectedRepository?.Directory)) StatusMessage = "It has not been synchronized yet, please click to synchronize the warehouse.";
    }

    /// <summary>The saved configuration is displayed when switching sources, and other remote ends hidden by the third party will not be overwritten. </summary>
    partial void OnSelectedRepositoryChanged(ScriptRepositoryRegistration? value)
    {
        FillRepository();
    }

    /// <summary>Fill the current form, and the configuration assignment cannot be regarded as the user editing the official image. </summary>
    private void FillRepository()
    {
        _applyingConfig = true;
        try
        {
            RepositoryName = SelectedRepository?.Name ?? string.Empty;
            RemoteUrl = SelectedRepository is { } repository ? _service.GetRemoteUrl(repository) : string.Empty;
            Branch = SelectedRepository?.Branch ?? "release";
        }
        finally { _applyingConfig = false; }
        NotifyState();
        if (!IsBusy) StatusMessage = SelectedRepository is not { } current ? string.Empty
            : !Directory.Exists(current.Directory) ? "It has not been synchronized yet, please click to synchronize the warehouse."
            : current.IsRemote ? "A local copy of the repository is available; synchronizing the repository does not modify the version used by the task schedule."
            : "The local repository is available; refreshing the directory does not modify the version used by the task schedule.";
    }

    /// <summary>Receive the channel changes of the old official window, and always handle the binding in the UI thread to which the window belongs. </summary>
    private void OnOfficialConfigChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (_closed || args.PropertyName is not ("SelectedChannelName" or "CustomRepoUrl")) return;
        var dispatcher = Application.Current.Dispatcher;
        if (dispatcher.CheckAccess()) ApplyOfficialConfig();
        else dispatcher.BeginInvoke(ApplyOfficialConfig);
    }

    /// <summary>The shared configuration is the only source of the official channel, and the official current remote is not saved separately. </summary>
    private void ApplyOfficialConfig()
    {
        if (_closed || _applyingConfig) return;
        _applyingConfig = true;
        try
        {
            var channel = _service.OfficialConfig.SelectedChannelName;
            SelectedOfficialChannel = OfficialChannels.Contains(channel) ? channel : "CNB";
            if (IsOfficial) RemoteUrl = _service.GetRemoteUrl(SelectedRepository!);
            // Channel refreshes keep the same impressions, so they don't clear selections or overwrite unsaved forms from third parties.
            foreach (var choice in RepositoryChoices) choice.UpdateOfficialChannel(SelectedOfficialChannel);
        }
        finally { _applyingConfig = false; }
        NotifyState();
    }

    /// <summary>Select the official channel in the new window and synchronize the shared configuration used in the old window. </summary>
    partial void OnSelectedOfficialChannelChanged(string value)
    {
        if (_applyingConfig) return;
        _service.OfficialConfig.SelectedChannelName = value;
        ApplyOfficialConfig();
    }

    /// <summary>Customized official images follow the configuration saving semantics of the old window in real time. </summary>
    partial void OnRemoteUrlChanged(string value)
    {
        if (!_applyingConfig && IsOfficial && SelectedOfficialChannel == "Custom")
            _service.OfficialConfig.CustomRepoUrl = value;
    }

    /// <summary>Refresh binding and command executable status after busy and source type changes. </summary>
    partial void OnIsBusyChanged(bool value) => NotifyState();

    /// <summary>Executable conditions for public editing actions. </summary>
    private bool CanManage() => CanEdit;
    /// <summary>Save is for third-party configuration only. </summary>
    private bool CanSave() => CanEdit && IsThirdParty;
    /// <summary>Synchronization can only operate on saved managed warehouses. </summary>
    private bool CanUpdate() => CanEdit && SelectedRepository?.IsRemote == true;
    /// <summary>Reset must already exist clone copy. </summary>
    private bool CanReset() => CanUpdate() && Directory.Exists(SelectedRepository!.Directory);
    /// <summary>Refreshing the directory is only used for existing local repositories. </summary>
    private bool CanRefreshLocal() => CanEdit && IsLocal && Directory.Exists(SelectedRepository!.Directory);
    /// <summary>The official remove button is not executable, and the service layer will verify the identity again. </summary>
    private bool CanRemove() => CanEdit && CanShowRemove;
    /// <summary>Opening a directory can only locate existing copies. </summary>
    private bool CanOpenDirectory() => CanEdit && SelectedRepository is { } repository && Directory.Exists(repository.Directory);

    /// <summary>Fill in the unsaved third-party configuration in a separate window, select New Registration after confirmation, and do not download it immediately. </summary>
    [RelayCommand(CanExecute = nameof(CanManage))]
    private async Task AddRemoteAsync()
    {
        var owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(window => window.IsActive);
        var repository = PuloniaRemoteRepositoryDialog.Show(_service.Repositories, owner);
        if (repository is null) return;
        await RunAsync(async ct =>
        {
            await ReloadAsync(repository.Id, ct);
            StatusMessage = "The remote warehouse has been added, please synchronize the warehouse to get a copy of the local warehouse.";
        });
    }

    /// <summary>Select the local directory or ZIP in the independent window, verify and add it and refresh the real warehouse list. </summary>
    [RelayCommand(CanExecute = nameof(CanManage))]
    private async Task AddLocalAsync()
    {
        var owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(window => window.IsActive);
        var repository = PuloniaLocalRepositoryDialog.Show(_service, owner);
        if (repository is null) return;
        await RunAsync(async ct =>
        {
            await ReloadAsync(repository.Id, ct);
            StatusMessage = "The local repository has been added; the resource version used by the task schedule has not changed.";
        });
    }

    /// <summary>Save the current remote and branch of the selected third party. The third-party configuration will not modify the official channel. </summary>
    [RelayCommand(CanExecute = nameof(CanSave))]
    private Task SaveAsync() => RunAsync(async ct =>
    {
        var repository = await _service.SaveRemoteAsync(SelectedRepository!.Id, RepositoryName, RemoteUrl, Branch, ct);
        await ReloadAsync(repository.Id, ct);
        StatusMessage = "The configuration has been saved and the warehouse can be synchronized.";
    });

    /// <summary>Save third-party edits before pulling, and display Git stage progress through the UI context. </summary>
    [RelayCommand(CanExecute = nameof(CanUpdate))]
    private Task UpdateAsync() => RunAsync(async ct =>
    {
        var repository = SelectedRepository!;
        if (IsThirdParty) repository = await _service.SaveRemoteAsync(repository.Id, RepositoryName, RemoteUrl, Branch, ct);
        StatusMessage = "Synchronizing the repository; the version used by the task schedule will not change...";
        var progress = new Progress<(string Text, int Done, int Total)>(state =>
        {
            if (_closed || ct.IsCancellationRequested) return;
            ProgressText = state.Text;
            IsProgressIndeterminate = state.Total <= 0;
            ProgressValue = state.Total > 0 ? (int)Math.Clamp(100d * state.Done / state.Total, 0, 100) : 0;
        });
        var updated = await _service.UpdateAsync(repository.Id,
            (text, done, total) => ((IProgress<(string, int, int)>)progress).Report((text, done, total)), ct);
        await ReloadAsync(repository.Id, ct);
        StatusMessage = updated ? "Completed synchronously; task resources need to be updated in the task plan before new content will be adopted." : "It is already the latest remote version; the version used by the task has not changed.";
    });

    /// <summary>Reread the local warehouse directory and notify the task to check, without accessing the remote end. </summary>
    [RelayCommand(CanExecute = nameof(CanRefreshLocal))]
    private Task RefreshLocalAsync() => RunAsync(async ct =>
    {
        await _service.RefreshLocalAsync(SelectedRepository!.Id, ct);
        StatusMessage = "The local repository has been refreshed; the task resources need to be updated in the task plan before the changes are adopted.";
    });

    /// <summary>Clean the hosting copy after confirmation, and the registration and confirmed content will be retained. </summary>
    [RelayCommand(CanExecute = nameof(CanReset))]
    private async Task ResetAsync()
    {
        var repository = SelectedRepository!;
        var result = await ThemedMessageBox.QuestionAsync("Resetting will clean the current local repository copy and will require resynchronization afterwards. Old content used by tasks will be retained.",
            "Reset Repo", MessageBoxButton.YesNo);
        if (result != MessageBoxResult.Yes || _closed) return;
        await RunAsync(async ct =>
        {
            await _service.ResetAsync(repository.Id, ct);
            await ReloadAsync(repository.Id, ct);
            StatusMessage = "The warehouse has been reset, please synchronize again.";
        });
    }

    /// <summary>Remove the warehouse registration without deleting the source files, and the current selection will then return to the official one. </summary>
    [RelayCommand(CanExecute = nameof(CanRemove))]
    private Task RemoveAsync() => RunAsync(async ct =>
    {
        await _service.Repositories.RemoveRepositoryAsync(SelectedRepository!.Id, ct);
        await ReloadAsync(ScriptRepositoryStore.OfficialRepositoryId, ct);
        StatusMessage = "The warehouse has been removed; only the warehouse registration is removed, and the local files and task versions are still retained.";
    });

    /// <summary>View the local directory in the system file manager. </summary>
    [RelayCommand(CanExecute = nameof(CanOpenDirectory))]
    private void OpenDirectory() => Process.Start(new ProcessStartInfo(SelectedRepository!.Directory) { UseShellExecute = true });

    /// <summary>Authentication only writes existing Windows credential entries and both windows continue to be shared. </summary>
    [RelayCommand(CanExecute = nameof(CanManage))]
    private void SaveCredentials()
    {
        try
        {
            CredentialManagerHelper.SaveCredential(CredentialName, GitUsername, GitToken,
                "Git credentials for BetterGenshinImpact script repository", CredentialPersistence.LocalMachine);
            StatusMessage = "Git certification saved to Windows Credential Manager.";
        }
        catch (Exception ex) { StatusMessage = "Failed to save authentication:" + ex.Message; }
    }

    /// <summary>Handle cancellation, error and busy status in a unified manner, and release the cancellation source after the background operation is completed. </summary>
    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        if (IsBusy || _closed) return;
        var cancellation = new CancellationTokenSource();
        _operationCancellation = cancellation;
        IsBusy = true;
        IsProgressIndeterminate = true;
        ProgressText = string.Empty;
        ProgressValue = 0;
        try { await action(cancellation.Token); }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!_closed)
            {
                StatusMessage = ex.Message;
                await ThemedMessageBox.ErrorAsync(ex.Message, "Warehouse operation failed");
            }
        }
        finally
        {
            _operationCancellation = null;
            cancellation.Dispose();
            IsBusy = false;
        }
    }

    /// <summary>Derived display properties and commands are refreshed along with the real warehouse selection and operation status. </summary>
    private void NotifyState()
    {
        foreach (var property in new[] { nameof(IsOfficial), nameof(IsThirdParty), nameof(IsLocal), nameof(IsRemote), nameof(CanEdit),
                     nameof(CanEditRemoteUrl), nameof(DirectoryText), nameof(DirectoryLabel), nameof(RepositoryKindText), nameof(UpdateButtonText),
                     nameof(SelectedRepositoryName), nameof(CanShowRemove) })
            OnPropertyChanged(property);
        AddRemoteCommand.NotifyCanExecuteChanged(); AddLocalCommand.NotifyCanExecuteChanged();
        SaveCommand.NotifyCanExecuteChanged();
        UpdateCommand.NotifyCanExecuteChanged(); ResetCommand.NotifyCanExecuteChanged(); RemoveCommand.NotifyCanExecuteChanged();
        RefreshLocalCommand.NotifyCanExecuteChanged(); OpenDirectoryCommand.NotifyCanExecuteChanged(); SaveCredentialsCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Stop progress and configure monitoring after closing, and the waiting native pull is ended by canceling the token. </summary>
    public void Close()
    {
        if (_closed) return;
        _closed = true;
        _service.OfficialConfig.PropertyChanged -= OnOfficialConfigChanged;
        _operationCancellation?.Cancel();
        GitToken = string.Empty;
    }
}
