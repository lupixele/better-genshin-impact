using System;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Script.Repositories;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterGenshinImpact.ViewModel.Windows.Pulonia;

/// <summary>Independently maintain remote warehouse addition drafts, and only create real warehouse registration after user confirmation. </summary>
public partial class PuloniaRemoteRepositoryDialogViewModel : ViewModel
{
    /// <summary>There is already a registered storage for the warehouse, and the adding process does not call remote synchronization. </summary>
    private readonly ScriptRepositoryStore _repositories;
    /// <summary>The display name of the new warehouse. </summary>
    [ObservableProperty] private string _repositoryName = "Third-party script repository";
    /// <summary>The Git remote address filled in by the user. </summary>
    [ObservableProperty] private string _remoteUrl = string.Empty;
    /// <summary>The branch that will be used for the first sync. </summary>
    [ObservableProperty] private string _branch = "release";
    /// <summary>Real-time verification results of name, address and branch, empty string means valid. </summary>
    [ObservableProperty] private string _validationMessage = string.Empty;
    /// <summary>The reason displayed when registration fails, and the second layer error window does not pop up. </summary>
    [ObservableProperty] private string _errorMessage = string.Empty;
    /// <summary>Saving registration, preventing repeated submissions or closing the window. </summary>
    [ObservableProperty] private bool _isBusy;
    /// <summary>After successful confirmation, return the real warehouse to the management window. The draft will not be assigned this attribute. </summary>
    [ObservableProperty] private ScriptRepositoryRegistration? _addedRepository;

    /// <summary> Allow filling in or canceling when free. </summary>
    public bool CanEdit => !IsBusy;

    /// <summary>Create a draft and verify the default value immediately, without reading or writing the warehouse registry. </summary>
    public PuloniaRemoteRepositoryDialogViewModel(ScriptRepositoryStore repositories)
    {
        _repositories = repositories;
        Validate();
    }

    /// <summary>Recheck the confirmation button after changing the name. </summary>
    partial void OnRepositoryNameChanged(string value) => Validate();
    /// <summary>Recheck the confirmation button after the remote address is modified. </summary>
    partial void OnRemoteUrlChanged(string value) => Validate();
    /// <summary>Recheck the confirmation button after modifying the branch. </summary>
    partial void OnBranchChanged(string value) => Validate();
    /// <summary>Disable the form and confirm and cancel buttons during saving. </summary>
    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanEdit));
        AddCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Reuse the storage layer Git address and branch verification to avoid inconsistency between the interface and the actual saving rules. </summary>
    private void Validate()
    {
        ErrorMessage = string.Empty;
        try
        {
            if (string.IsNullOrWhiteSpace(RepositoryName)) throw new ArgumentException("Warehouse name cannot be empty.");
            ScriptRepositoryStore.ValidateRemote(RemoteUrl, Branch);
            ValidationMessage = string.Empty;
        }
        catch (ArgumentException ex) { ValidationMessage = ex.Message; }
        AddCommand.NotifyCanExecuteChanged();
    }

    /// <summary>A valid draft can only be submitted when it is free and has not been added yet. </summary>
    private bool CanAdd() => !IsBusy && AddedRepository is null && string.IsNullOrEmpty(ValidationMessage);

    /// <summary>The registration is created after the user confirms; the successful result triggers the window to close, and the local copy is not created or synchronized. </summary>
    [RelayCommand(CanExecute = nameof(CanAdd))]
    private async Task AddAsync()
    {
        if (!CanAdd()) return;
        IsBusy = true;
        ErrorMessage = string.Empty;
        ScriptRepositoryRegistration? added = null;
        try { added = await _repositories.AddRemoteRepositoryAsync(RepositoryName, RemoteUrl, Branch); }
        catch (Exception ex) { ErrorMessage = "Failed to add remote warehouse:" + ex.Message; }
        finally { IsBusy = false; }
        // Release the busy state first, and then notify the window to accept the results. Registration will not be interrupted when closing.
        AddedRepository = added;
        AddCommand.NotifyCanExecuteChanged();
    }
}
