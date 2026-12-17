using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.View.Windows;
using BetterGenshinImpact.ViewModel.Pages.Pulonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.Windows.Pulonia;

/// <summary>
/// Setting plan management: plan list on the left, and draft editing in the shared settings editor in plan mode on the right.
/// The plan affects multiple plans. Modifications are drafts and are saved explicitly. The scope of impact is listed before saving; new creation, copying, and deletion are immediately written to the storage.
/// </summary>
public partial class PuloniaSettingsProfileManagerViewModel : ObservableObject, IDisposable
{
    /// <summary>Edit session, responsible for program storage and refreshing of all documents. </summary>
    private readonly PuloniaPlanEditingSession _session;

    /// <summary>Window entrance for the editor to open the route CD form. </summary>
    private readonly IPuloniaTaskSettingsDialogs _dialogs;

    /// <summary>Read the current global configuration and convert it into shared settings; provided by the view layer, the view model does not read the global configuration directly. </summary>
    private readonly Func<JObject>? _createFromGlobal;

    /// <summary>The editing object of the current draft. </summary>
    private PuloniaProfileSharedSettingsTarget? _draftTarget;

    /// <summary>Switching selections are in progress, and you will not be asked to give up modifications during this period. </summary>
    private bool _isSwitching;

    /// <summary>Project list. </summary>
    public ObservableCollection<PuloniaSettingsProfileListItemViewModel> Profiles { get; } = [];

    /// <summary>Selected plan. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyCanExecuteChangedFor(nameof(DuplicateCommand), nameof(RenameCommand), nameof(DeleteCommand))]
    private PuloniaSettingsProfileListItemViewModel? _selectedProfile;

    /// <summary>The editor for the current draft. </summary>
    [ObservableProperty] private PuloniaSharedSettingsEditorViewModel? _editor;

    /// <summary>The draft has unsaved changes. </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand), nameof(DiscardCommand))]
    private bool _isDirty;

    /// <summary>Result of the latest operation. </summary>
    [ObservableProperty] private string? _message;

    /// <summary>Whether the plan is selected. </summary>
    public bool HasSelection => SelectedProfile is not null;

    /// <summary> Whether to provide "Create from global configuration". </summary>
    public bool CanCreateFromGlobal => _createFromGlobal is not null;

    /// <summary>Establish plan management and select the specified plan (select the first one if it is empty). </summary>
    public PuloniaSettingsProfileManagerViewModel(PuloniaPlanEditingSession session, IPuloniaTaskSettingsDialogs dialogs,
        Func<JObject>? createFromGlobal, string? selectProfileId)
    {
        _session = session;
        _dialogs = dialogs;
        _createFromGlobal = createFromGlobal;
        ReloadList(selectProfileId);
    }

    /// <summary>Create a new empty plan and save it immediately. </summary>
    [RelayCommand]
    private Task NewAsync() => CreateAsync("Create a new setup plan", "new plan", new JObject());

    /// <summary>Copy the selected plan (including unsaved draft content) as a new plan. </summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task DuplicateAsync()
        => _draftTarget is null ? Task.CompletedTask
            : CreateAsync("Copy setup plan", _draftTarget.Draft.Name + "copy", _draftTarget.Draft.Settings);

    /// <summary> Create a plan based on the current global automatic combat and map tracking condition configuration, making it easy to bring the old global settings to the mission plan. </summary>
    [RelayCommand]
    private Task CreateFromGlobalAsync()
        => _createFromGlobal is null ? Task.CompletedTask
            : CreateAsync("Create a scenario from global configuration", "Global configuration", _createFromGlobal());

    /// <summary>Modify the draft name and it will take effect after saving. </summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Rename()
    {
        if (_draftTarget is null)
            return;
        var name = PromptDialog.Prompt("Please enter a new plan name.", "Rename settings scheme", _draftTarget.Draft.Name).Trim();
        if (string.IsNullOrWhiteSpace(name) || name == _draftTarget.Draft.Name)
            return;
        _draftTarget.Draft.Name = name;
        _draftTarget.NotifyRenamed();
        Message = "The name has been modified and will take effect after clicking 'Save'.";
    }

    /// <summary>Delete selected plan; reject and list locations if still in use. </summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task DeleteAsync()
    {
        if (SelectedProfile is not { } item || _session.Profiles.FirstOrDefault(profile => profile.Id == item.Id) is not { } profile)
            return;
        if (await ThemedMessageBox.QuestionAsync($"Are you sure you want to delete the plan '{profile.Name}'? This action cannot be undone.", "Delete setup plan") != MessageBoxResult.Yes)
            return;
        try
        {
            await _session.DeleteProfileAsync(profile);
            IsDirty = false;
            ReloadList(null);
            Message = $"Project '{profile.Name}' has been deleted.";
        }
        catch (Exception ex) when (ex is InvalidOperationException or PuloniaTaskValidationException or System.IO.IOException)
        {
            await ThemedMessageBox.WarningAsync(ex.Message, "Unable to delete setup plan");
        }
    }

    /// <summary>Save the draft; before using it, list the scope of influence and confirm it. </summary>
    [RelayCommand(CanExecute = nameof(IsDirty))]
    private async Task SaveAsync()
    {
        if (_draftTarget is null)
            return;
        var usages = _session.GetProfileUsages(_draftTarget.Draft.Id);
        if (usages.Count > 0)
        {
            var shown = string.Join("\n", usages.Take(10)) + (usages.Count > 10 ? $"\n… and {usages.Count - 10}" : string.Empty);
            if (await ThemedMessageBox.QuestionAsync(
                    $"After saving, {usages.Count} nodes will be affected: \n{shown}\n\nqueued and running tasks will not be affected. Are you sure you want to save?",
                    "Save settings plan") != MessageBoxResult.Yes)
                return;
        }
        try
        {
            var saved = await _session.SaveProfileAsync(_draftTarget.Draft);
            IsDirty = false;
            ReloadList(saved.Id);
            Message = $"The plan '{saved.Name}' has been saved.";
        }
        catch (Exception ex) when (ex is PuloniaTaskValidationException or InvalidOperationException or System.IO.IOException)
        {
            // The draft is retained when revision conflicts or verification fails, and the user can give up and re-edit.
            Message = "Save failed:" + ex.Message;
        }
    }

    /// <summary>Discard the draft and re-read the saved plan. </summary>
    [RelayCommand(CanExecute = nameof(IsDirty))]
    private void Discard()
    {
        IsDirty = false;
        LoadDraft(SelectedProfile?.Id);
        Message = "Unsaved changes discarded.";
    }

    /// <summary>
    /// Confirm before closing the window; ask whether to give up if there are unsaved changes.
    /// </summary>
    /// Returns true if <returns> can be closed. </returns>
    public bool ConfirmClose()
        => !IsDirty || ThemedMessageBox.Question("The current plan has unsaved modifications that will be lost after closing. Are you sure you want to close it?", "Setup plan",
            MessageBoxButton.YesNo, MessageBoxResult.No) == MessageBoxResult.Yes;

    /// <summary>Confirm whether to abandon unsaved modifications before switching plans; if not, return to the original choice. </summary>
    partial void OnSelectedProfileChanged(PuloniaSettingsProfileListItemViewModel? oldValue,
        PuloniaSettingsProfileListItemViewModel? newValue)
    {
        if (_isSwitching)
            return;
        if (IsDirty && ThemedMessageBox.Question("The current scheme has unsaved modifications that will be lost after switching. Are you sure you want to switch?", "Setup plan",
                MessageBoxButton.YesNo, MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            // Return to the original selection; change it after the current binding update is completed to avoid confusion in the state of the list control.
            Application.Current.Dispatcher.BeginInvoke(() =>
            {
                _isSwitching = true;
                SelectedProfile = oldValue;
                _isSwitching = false;
            });
            return;
        }
        IsDirty = false;
        LoadDraft(newValue?.Id);
    }

    /// <summary>Create and save the new scheme after entering a name, then select it. </summary>
    private async Task CreateAsync(string title, string defaultName, JObject settings)
    {
        if (IsDirty && ThemedMessageBox.Question("The current plan has unsaved modifications and will be lost if you continue. Are you sure you want to continue?", "Setup plan",
                MessageBoxButton.YesNo, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        var name = PromptDialog.Prompt("Please enter a plan name.", title, defaultName).Trim();
        if (string.IsNullOrWhiteSpace(name))
            return;
        try
        {
            var saved = await _session.SaveProfileAsync(new PuloniaSettingsProfile { Name = name, Settings = (JObject)settings.DeepClone() });
            IsDirty = false;
            ReloadList(saved.Id);
            Message = $"Plan '{saved.Name}' ({saved.Settings.Count} items) has been created.";
        }
        catch (Exception ex) when (ex is PuloniaTaskValidationException or InvalidOperationException or System.IO.IOException)
        {
            Message = "Creation failed:" + ex.Message;
        }
    }

    /// <summary>Reread the list and select the specified solution. </summary>
    private void ReloadList(string? selectId)
    {
        _isSwitching = true;
        try
        {
            Profiles.Clear();
            foreach (var profile in _session.Profiles)
                Profiles.Add(new PuloniaSettingsProfileListItemViewModel(profile.Id, profile.Name, profile.Settings.Count,
                    _session.GetProfileUsages(profile.Id).Count));
            SelectedProfile = Profiles.FirstOrDefault(item => item.Id == selectId) ?? Profiles.FirstOrDefault();
        }
        finally
        {
            _isSwitching = false;
        }
        LoadDraft(SelectedProfile?.Id);
    }

    /// <summary>Create independent drafts and editors for selected solutions. </summary>
    private void LoadDraft(string? profileId)
    {
        if (_draftTarget is not null)
            _draftTarget.DraftChanged -= OnDraftChanged;
        Editor?.Dispose();
        _draftTarget = null;
        Editor = null;
        if (profileId is null || _session.Profiles.FirstOrDefault(profile => profile.Id == profileId) is not { } profile)
            return;
        _draftTarget = new PuloniaProfileSharedSettingsTarget(PuloniaTaskJson.CloneProfile(profile));
        _draftTarget.DraftChanged += OnDraftChanged;
        Editor = new PuloniaSharedSettingsEditorViewModel(_draftTarget, null, _dialogs);
    }

    /// <summary>The draft was modified and marked as unsaved. </summary>
    private void OnDraftChanged(object? sender, EventArgs e) => IsDirty = true;

    /// <summary>Release the editor. </summary>
    public void Dispose()
    {
        if (_draftTarget is not null)
            _draftTarget.DraftChanged -= OnDraftChanged;
        Editor?.Dispose();
    }
}
