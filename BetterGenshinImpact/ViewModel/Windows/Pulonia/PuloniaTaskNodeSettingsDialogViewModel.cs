using System;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.Pulonia.Executors;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.ViewModel.Pages.Pulonia;
using BetterGenshinImpact.ViewModel.SoloTaskSettings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.Windows.Pulonia;

/// <summary>
/// Edit the task node pop-up view model: the name, activation status, number of executions, resource path and task settings are all drafts, click "Save" and submit them all at once;
/// The advanced setting area is calculated on demand by the window-specific <see cref="Advanced"/>, and takes effect immediately after clicking the respective "Apply".
/// </summary>
public partial class PuloniaTaskNodeSettingsDialogViewModel : ObservableObject
{
    /// <summary>Independent task registry, used to find exclusive setting interface. </summary>
    private readonly SoloTaskRegistry? _registry;

    /// <summary>The capability definition corresponding to the node; grouped or unregistered capabilities are empty. </summary>
    private readonly PuloniaTaskDefinition? _definition;

    /// <summary>Edit sessions, providing session-level commands such as updating resources and setting plans. </summary>
    public PuloniaPlanEditingSession Session { get; }

    /// The planning document to which the <summary> node belongs. </summary>
    public PuloniaTaskPlanDocumentViewModel Document { get; }

    /// <summary>The original JSON of the shared setting portal, script setting portal and advanced area only exists while this window is open. </summary>
    public PuloniaTaskNodeAdvancedSettingsViewModel Advanced { get; }

    /// <summary>The node being edited. </summary>
    public PuloniaTaskNodeViewModel Node { get; }

    /// <summary>Draft name. </summary>
    [ObservableProperty]
    private string _name;

    /// <summary>Enable status draft. </summary>
    [ObservableProperty]
    private bool _isEnabled;

    /// <summary>Draft number of group execution times. </summary>
    [ObservableProperty]
    private int _repeatCount;

    /// <summary>Draft resource path. </summary>
    [ObservableProperty]
    private string? _path;

    /// <summary>Task setting editor; only independent tasks are provided, and the other nodes are empty. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSettings), nameof(HasTaskTools))]
    private PuloniaTaskSettingsEditorViewModel? _settings;

    /// <summary>Save failure and other prompt messages. </summary>
    [ObservableProperty]
    private string _statusMessage = string.Empty;

    /// <summary>Pop-up window title. </summary>
    public string WindowTitle => $"Editing task: {Node.Name}";

    /// <summary>Whether to display the task setting area. </summary>
    public bool HasSettings => Settings is not null;

    /// <summary>Whether it is allowed to edit the number of group execution times. </summary>
    public bool CanConfigureRepeat => Node.CanConfigureRepeat;

    /// <summary>Whether it is allowed to edit resource paths: Only map tracking, JS and recording playback tasks that are not bound to warehouse resources use local paths. </summary>
    public bool CanEditPath => Node.Model.Resource is null && Node.TaskType is "pathing" or "javascript" or "keymouse";

    /// <summary>Whether to display resource version updates. </summary>
    public bool CanUpdateResourceVersion => Node.CanUpdateResourceVersion;

    /// <summary>Whether to display the execution or resource settings in the "Basic" area. </summary>
    public bool HasBasicOptions => CanConfigureRepeat || CanEditPath || CanUpdateResourceVersion;

    /// <summary>Whether independent tasks provide a script customization setting entry. </summary>
    public bool HasTaskTools => !HasSettings && Advanced.CanEditScriptSettings;

    /// <summary> Whether the node is an independent task. </summary>
    private bool IsSoloTask => PuloniaSoloTaskExecutor.IsSoloTaskType(Node.TaskType);

    /// <summary>Requests the host window to be closed by pressing Save (true) or Cancel (false). </summary>
    public event EventHandler<bool>? RequestClose;

    /// <summary>
    /// Establish an editing pop-up window view model; the advanced settings area is calculated based on the edited node and does not depend on the currently selected node of the document.
    /// </summary>
    /// <param name="session">Edit session. </param>
    /// <param name="node">The node being edited. </param>
    /// <param name="definition">Node capability definition. </param>
    /// <param name="registry">Independent task registry. </param>
    /// <param name="dialogs">Enter the Shared Settings, Route CD and Script Settings windows; these windows are unavailable when empty. </param>
    public PuloniaTaskNodeSettingsDialogViewModel(PuloniaPlanEditingSession session, PuloniaTaskNodeViewModel node,
        PuloniaTaskDefinition? definition, SoloTaskRegistry? registry, IPuloniaTaskSettingsDialogs? dialogs = null)
    {
        Session = session;
        Node = node;
        Document = node.Document;
        Advanced = new PuloniaTaskNodeAdvancedSettingsViewModel(node.Document, node, dialogs, session);
        _definition = definition;
        _registry = registry;
        _name = node.Name;
        _isEnabled = node.IsEnabled;
        _repeatCount = node.RepeatCount;
        _path = node.Model.Path;
        _settings = CreateSettings();
        // Advanced settings can instantly modify parameters and refresh the task setting area synchronously to ensure that the latest valid values ​​are displayed.
        Document.ContentChanged += OnDocumentContentChanged;
    }

    /// <summary>
    /// Verify and submit all drafts at once, and close the pop-up window after success.
    /// </summary>
    [RelayCommand]
    private void Save()
    {
        var name = Name.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            StatusMessage = "Task name cannot be empty.";
            return;
        }
        try
        {
            // 1. Collect task setting changes and confirm that these fields have not been overwritten by advanced settings after opening the pop-up window.
            var changes = Settings?.CollectChanges() ?? new JObject();
            if (Settings is not null && !Settings.IsSourceUnchanged(Document.GetOneDragonParameters(Node), changes))
                throw new InvalidOperationException("Some settings have been modified in the advanced settings, please cancel and reopen before editing.");

            // 2. The name, activation, times, path and parameters are submitted as a revocable edit.
            Document.ApplyNodeSettings(Node, name, IsEnabled, RepeatCount, CanEditPath ? Path : Node.Model.Path, changes);
            RequestClose?.Invoke(this, true);
        }
        catch (Exception ex) when (ex is FormatException or Newtonsoft.Json.JsonException
                                       or PuloniaTaskValidationException or InvalidOperationException)
        {
            StatusMessage = ex.Message;
        }
    }

    /// <summary>Discard the draft and close the pop-up window; changes already applied in the advanced settings will not be affected. </summary>
    [RelayCommand]
    private void Cancel() => RequestClose?.Invoke(this, false);

    /// <summary>Unsubscribe from document events when the pop-up window is closed. </summary>
    public void Close()
    {
        Document.ContentChanged -= OnDocumentContentChanged;
        Advanced.Dispose();
    }

    /// <summary>The independent task creates a setting editor based on the currently valid parameters, and is not provided for other nodes. </summary>
    /// <returns>Set the editor or null. </returns>
    private PuloniaTaskSettingsEditorViewModel? CreateSettings()
    {
        var settings = _definition is not null && Node.IsLeaf && IsSoloTask
            ? PuloniaTaskSettingsEditorViewModel.Create(_registry, _definition, Document.GetOneDragonParameters(Node))
            : null;
        // The accumulated times are based on the account whose route CD is displayed on this page (overall design 5.6, including the temporary selection of "CD by account")
        if (settings?.DedicatedSettings is AutoBossSettingsViewModel boss)
            _ = boss.SetProgressScopeAsync(Document.Id, Node.Id, Session.GetCooldownAccount(Document)?.Id);
        return settings;
    }

    /// <summary>After the parameters are modified immediately in the advanced settings, if there are no unsaved inputs in the task settings, they will be rebuilt according to the latest values. </summary>
    private void OnDocumentContentChanged(object? sender, EventArgs e)
    {
        if (Settings is null || Settings.HasPendingChanges())
            return;
        Settings = CreateSettings();
    }
}
