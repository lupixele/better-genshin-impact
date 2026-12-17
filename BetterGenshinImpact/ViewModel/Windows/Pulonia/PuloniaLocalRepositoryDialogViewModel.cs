using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using BetterGenshinImpact.Core.Script.Repositories;
using BetterGenshinImpact.Pulonia.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace BetterGenshinImpact.ViewModel.Windows.Pulonia;

/// <summary>Unify directory selection, ZIP selection and drag-and-drop interface, and add local sources immediately after successful verification. </summary>
public partial class PuloniaLocalRepositoryDialogViewModel : ViewModel
{
    /// <summary>Reuse warehouse index checksum sharing Repos ZIP import process. </summary>
    private readonly PuloniaRepositoryManagementService _service;
    /// <summary>Verifying, importing or registering, preventing repeated input and window closing. </summary>
    [ObservableProperty] private bool _isBusy;
    /// <summary>The drag and drop target is highlighted, returned by the file drag and drop Behavior. </summary>
    [ObservableProperty] private bool _isDraggingOver;
    /// <summary>The source path of this processing will be retained for user locating in case of failure. </summary>
    [ObservableProperty] private string _sourcePath = string.Empty;
    /// <summary>The reason for rejection or failure to add is displayed to the user. </summary>
    [ObservableProperty] private string _errorMessage = string.Empty;
    /// <summary>Current verification or import stage. </summary>
    [ObservableProperty] private string _progressText = string.Empty;
    /// <summary>Percent completion provided by the shared ZIP importer. </summary>
    [ObservableProperty] private int _progressValue;
    /// <summary>Use uncertain progress during index verification, switch to percentage after import starts. </summary>
    [ObservableProperty] private bool _isProgressIndeterminate;
    /// <summary>After successful addition, return the stable warehouse identity to the management window. </summary>
    [ObservableProperty] private ScriptRepositoryRegistration? _addedRepository;

    /// <summary>Accepts path, selector and cancel actions when idle. </summary>
    public bool CanEdit => !IsBusy;

    /// <summary>Create an independent add state and do not read or register any source when opening the window. </summary>
    public PuloniaLocalRepositoryDialogViewModel(PuloniaRepositoryManagementService service) => _service = service;

    /// <summary>Closes all inputs and clears drag-in highlighting after processing begins. </summary>
    partial void OnIsBusyChanged(bool value)
    {
        if (value) IsDraggingOver = false;
        OnPropertyChanged(nameof(CanEdit));
        AddSourceCommand.NotifyCanExecuteChanged();
        SelectDirectoryCommand.NotifyCanExecuteChanged();
        SelectZipCommand.NotifyCanExecuteChanged();
        RejectDropCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Only windows that have not yet been added and are free can accept new sources. </summary>
    private bool CanAcceptSource() => !IsBusy && AddedRepository is null;

    /// <summary>Select the local root directory containing repo.json and register directly after passing the verification without adding the automatic update target. </summary>
    [RelayCommand(CanExecute = nameof(CanAcceptSource))]
    private async Task SelectDirectoryAsync()
    {
        var dialog = new Wpf.Ui.Violeta.Win32.OpenFolderDialog
        { Description = "Select the local repository root directory containing the repo.json index", UseDescriptionForTitle = true };
        var owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(window => window.IsActive);
        var accepted = owner is null ? dialog.ShowDialog() : dialog.ShowDialog(new WindowInteropHelper(owner).Handle);
        if (accepted == true) await AddSourceAsync(dialog.SelectedPath);
    }

    /// <summary>Select offline ZIP, verify repo.json, and then extract it to the shared Repos directory through the old importer and register it. </summary>
    [RelayCommand(CanExecute = nameof(CanAcceptSource))]
    private async Task SelectZipAsync()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Select the script repository ZIP archive", Filter = "ZIP compressed package (*.zip)|*.zip",
            Multiselect = false, CheckFileExists = true
        };
        var owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(window => window.IsActive);
        if (dialog.ShowDialog(owner) == true) await AddSourceAsync(dialog.FileName);
    }

    /// <summary>Select and drag-and-drop share the immediate add process, and a single failure will retain the window and allow re-entry. </summary>
    [RelayCommand(CanExecute = nameof(CanAcceptSource))]
    private async Task AddSourceAsync(string? path)
    {
        if (!CanAcceptSource()) return;
        SourcePath = path ?? string.Empty;
        ErrorMessage = string.Empty;
        ProgressText = "Identifying local sources...";
        ProgressValue = 0;
        IsProgressIndeterminate = true;
        IsBusy = true;
        ScriptRepositoryRegistration? added = null;
        try
        {
            // Progress captures the window UI context, and the background import callback cannot directly modify bound properties.
            var progress = new Progress<(int Value, string Text)>(state =>
            {
                if (!IsBusy) return;
                ProgressValue = state.Value;
                ProgressText = state.Text;
                IsProgressIndeterminate = state.Value == 0;
            });
            added = await _service.AddLocalSourceAsync(SourcePath,
                (value, text) => ((IProgress<(int, string)>)progress).Report((value, text)));
        }
        catch (Exception ex) { ErrorMessage = "Failed to add local repository:" + ex.Message; }
        finally { IsBusy = false; }
        // After ZIP writing starts, wait for decompression and registration to complete before letting the window return a successful result.
        AddedRepository = added;
    }

    /// <summary>Shows input errors for drag-and-drop Behavior and does not result in registration or disk writing. </summary>
    [RelayCommand(CanExecute = nameof(CanAcceptSource))]
    private void RejectDrop(string message) => ErrorMessage = message;
}
