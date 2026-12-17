using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.KeyMacro;
using BetterGenshinImpact.GameTask.KeyMacro.Script;
using BetterGenshinImpact.Model;
using BetterGenshinImpact.Service.KeyMacro;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Windows.Input;
using System.Windows.Threading;
using Wpf.Ui.Violeta.Controls;

namespace BetterGenshinImpact.ViewModel.Pages.KeyMacro;

/// <summary>
/// Editing of a key macro: name, trigger settings, step view and script view.
/// The script text is the only saved form, and the step view is its parsing result; editing in the step view will write the steps back to the script
/// </summary>
public partial class KeyMacroItemViewModel : ObservableObject, IDisposable
{
    /// <summary>
    /// Maximum number of undo records
    /// </summary>
    private const int MaxUndoSteps = 50;

    /// <summary>
    /// Continuous step edits within this time are merged into one undo record (such as continuous input of notes)
    /// </summary>
    private static readonly TimeSpan UndoMergeWindow = TimeSpan.FromMilliseconds(800);

    /// <summary>
    /// How long does it take for a script view to reparse after it stops input
    /// </summary>
    private static readonly TimeSpan ParseDelay = TimeSpan.FromMilliseconds(300);

    private readonly KeyMacroStore _store;
    private readonly KeyMacroHotkeyHost _host;

    /// <summary>
    /// Configuration root: main switch, last used edit view, Genshin Impact key positions
    /// </summary>
    private readonly AllConfig _config;

    /// <summary>
    /// Parsing anti-shake after script view input
    /// </summary>
    private readonly DispatcherTimer _parseTimer;

    /// <summary>
    /// Undo Recording: Script Before Step Editing
    /// </summary>
    private readonly List<string> _undo = [];

    /// <summary>
    /// redo record
    /// </summary>
    private readonly List<string> _redo = [];

    /// <summary>
    /// The time when the revocation was last recorded
    /// </summary>
    private DateTime _lastUndoRecord = DateTime.MinValue;

    /// <summary>
    /// The reconstruction step is in progress according to the parsing results, and the collection changes at this time are not written back to the script.
    /// </summary>
    private bool _rebuildingSteps;

    /// <summary>
    /// The write-back script has been arranged to avoid repeated write-back of multiple collection changes caused by one operation such as drag sorting.
    /// </summary>
    private bool _writePending;

    /// <summary>
    /// The script defined by the macro is being modified by this object, ignoring the subsequent property change notifications.
    /// </summary>
    private bool _settingScript;

    /// <summary>
    /// Editor request number
    /// </summary>
    private int _requestId;

    /// <summary>
    /// Edit macro
    /// </summary>
    public KeyMacroDefinition Definition { get; }

    /// <summary>
    /// The content of the name input box is submitted for renaming when it loses focus.
    /// </summary>
    [ObservableProperty]
    private string _editingName;

    /// <summary>
    /// Is the macro running?
    /// </summary>
    [ObservableProperty]
    private bool _isRunning;

    /// <summary>
    /// Status description below shortcut keys
    /// </summary>
    [ObservableProperty]
    private string _hotkeyStatus = string.Empty;

    /// <summary>
    /// Whether the shortcut key status is error (not effective)
    /// </summary>
    [ObservableProperty]
    private bool _hotkeyStatusIsError;

    /// <summary>
    /// Whether the shortcut key status is a reminder (not set, conflicting with game keys, switch off)
    /// </summary>
    [ObservableProperty]
    private bool _hotkeyStatusIsWarning;

    /// <summary>
    /// Parsing results of the current script
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Diagnostics), nameof(HasErrors), nameof(IsStepEditable), nameof(SummaryText),
        nameof(StatusText), nameof(StepsReadOnlyMessage), nameof(HasDiagnostics), nameof(ShowEmptyStepsHint))]
    private KeyMacroDocument _document = KeyMacroDocument.Empty;

    /// <summary>
    /// Selected step in step view
    /// </summary>
    [ObservableProperty]
    private KeyMacroStepViewModel? _selectedStep;

    /// <summary>
    /// Latest requests for script editor
    /// </summary>
    [ObservableProperty]
    private KeyMacroEditorRequest? _editorRequest;

    /// <summary>
    /// The key name captured by "Insert Key" in the script view toolbar is cleared after insertion.
    /// </summary>
    [ObservableProperty]
    private string _insertKeyName = string.Empty;

    /// <summary>
    /// Steps in step view
    /// </summary>
    public ObservableCollection<KeyMacroStepViewModel> Steps { get; } = [];

    /// <summary>
    /// Grammar cheat list
    /// </summary>
    public IReadOnlyList<KeyMacroCommandInfo> CommandHelp => KeyMacroCommandCatalog.All;

    /// <summary>
    /// Create a macro editing object
    /// </summary>
    public KeyMacroItemViewModel(KeyMacroDefinition definition, KeyMacroStore store, KeyMacroHotkeyHost host, AllConfig config)
    {
        Definition = definition;
        _store = store;
        _host = host;
        _config = config;
        _editingName = definition.Name;
        _parseTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = ParseDelay };
        _parseTimer.Tick += (_, _) =>
        {
            _parseTimer.Stop();
            Reparse(true);
        };
        Definition.PropertyChanged += OnDefinitionPropertyChanged;
        Steps.CollectionChanged += OnStepsCollectionChanged;
        Reparse(true);
        UpdateStatus();
    }

    #region 名称与列表展示

    /// <summary>
    /// Macro name
    /// </summary>
    public string Name => Definition.Name;

    /// <summary>
    /// Whether to enable
    /// </summary>
    public bool Enabled
    {
        get => Definition.Enabled;
        set => Definition.Enabled = value;
    }

    /// <summary>
    /// Shortcut keys shown in the list
    /// </summary>
    public string ListHotkeyText => string.IsNullOrEmpty(Definition.Hotkey) ? "No shortcut keys set" : Definition.Hotkey;

    /// <summary>
    /// Trigger method name
    /// </summary>
    public string ModeName => Definition.TriggerMode switch
    {
        KeyMacroTriggerMode.Hold => "Hold cycle",
        KeyMacroTriggerMode.Toggle => "switch loop",
        _ => "Single"
    };

    /// <summary>
    /// Submit the rename when the name input box loses focus, and prompt and restore the original name when it fails.
    /// </summary>
    partial void OnEditingNameChanged(string value)
    {
        if (value == Definition.Name)
        {
            return;
        }

        if (!_store.TryRename(Definition, value, out var error))
        {
            Toast.Warning(error ?? "Rename failed");
            EditingName = Definition.Name;
        }
    }

    #endregion

    #region 触发设置

    /// <summary>
    /// Shortcut key, bound to HotKeyTextBox
    /// </summary>
    public HotKey HotKey
    {
        get
        {
            try
            {
                return HotKey.FromString(Definition.Hotkey);
            }
            catch (ArgumentException)
            {
                return HotKey.None;
            }
        }
        set
        {
            if (Definition.EffectiveHotkeyType == HotKeyTypeEnum.KeyboardMonitor && value.Modifiers != ModifierKeys.None)
            {
                Toast.Warning("Keyboard and mouse monitoring does not support key combinations. Please use single keys instead, or switch the type to global hotkeys.");
                OnPropertyChanged();
                return;
            }

            Definition.Hotkey = value.IsEmpty ? string.Empty : value.ToString();
        }
    }

    /// <summary>
    /// The Chinese name of the hotkey type, according to which HotKeyTextBox determines the capture rules
    /// </summary>
    public string HotKeyTypeName => Definition.EffectiveHotkeyType.ToChineseName();

    /// <summary>
    /// The name displayed on the hotkey type button
    /// </summary>
    public string LocalizedHotKeyTypeName => Definition.EffectiveHotkeyType.ToLocalizedName();

    /// <summary>
    /// Is it possible to switch hotkey types. Pressing and holding the loop requires a release event, which can only be monitored using the keyboard and mouse.
    /// </summary>
    public bool CanSwitchHotKeyType => Definition.TriggerMode != KeyMacroTriggerMode.Hold;

    /// <summary>
    /// Trigger method: single
    /// </summary>
    public bool IsOnceMode
    {
        get => Definition.TriggerMode == KeyMacroTriggerMode.Once;
        set
        {
            if (value)
            {
                SetTriggerMode(KeyMacroTriggerMode.Once);
            }
        }
    }

    /// <summary>
    /// Trigger method: press and hold to cycle
    /// </summary>
    public bool IsHoldMode
    {
        get => Definition.TriggerMode == KeyMacroTriggerMode.Hold;
        set
        {
            if (value)
            {
                SetTriggerMode(KeyMacroTriggerMode.Hold);
            }
        }
    }

    /// <summary>
    /// Trigger mode: switch loop
    /// </summary>
    public bool IsToggleMode
    {
        get => Definition.TriggerMode == KeyMacroTriggerMode.Toggle;
        set
        {
            if (value)
            {
                SetTriggerMode(KeyMacroTriggerMode.Toggle);
            }
        }
    }

    /// <summary>
    /// Description of the current trigger method
    /// </summary>
    public string ModeDescription => Definition.TriggerMode switch
    {
        KeyMacroTriggerMode.Hold => "Repeat execution when pressed; terminate immediately when released, even if the current cycle is not completed, and release the key pressed in the macro. You can only use keyboard and mouse to monitor",
        KeyMacroTriggerMode.Toggle => "Click once to start the loop; click again to terminate immediately, even if the current cycle is not completed, and release the key pressed in the macro",
        _ => "Click once to execute once; pressing again during execution will be ignored."
    };

    /// <summary>
    /// Switch hotkey type. Consistent with the shortcut key page, the key value is cleared after switching and needs to be reset.
    /// </summary>
    [RelayCommand]
    private void SwitchHotKeyType()
    {
        if (!CanSwitchHotKeyType)
        {
            return;
        }

        Definition.HotkeyType = Definition.HotkeyType == HotKeyTypeEnum.GlobalRegister
            ? HotKeyTypeEnum.KeyboardMonitor
            : HotKeyTypeEnum.GlobalRegister;
        Definition.Hotkey = string.Empty;
    }

    /// <summary>
    /// Set the trigger method. Switch to the hotkey type when holding down the cycle and change it to keyboard and mouse monitoring. The key combinations are no longer available and are cleared together.
    /// </summary>
    private void SetTriggerMode(KeyMacroTriggerMode mode)
    {
        if (Definition.TriggerMode == mode)
        {
            return;
        }

        if (mode == KeyMacroTriggerMode.Hold && Definition.HotkeyType == HotKeyTypeEnum.GlobalRegister)
        {
            Definition.HotkeyType = HotKeyTypeEnum.KeyboardMonitor;
            if (HotKey.Modifiers != ModifierKeys.None)
            {
                Definition.Hotkey = string.Empty;
                Toast.Information("You can only use keyboard and mouse to monitor while holding down the cycle. The original key combination has been cleared. Please reset the single button or mouse side button.");
            }
        }

        Definition.TriggerMode = mode;
    }

    /// <summary>
    /// Update running status and shortcut key descriptions based on host registration results
    /// </summary>
    public void UpdateStatus()
    {
        IsRunning = _host.IsRunning(Definition);
        var error = _host.GetError(Definition);
        string status;
        var isError = false;
        var isWarning = false;
        if (!_config.KeyMacroConfig.Enabled)
        {
            status = "Key macro switch is turned off";
            isWarning = true;
        }
        else if (!Definition.Enabled)
        {
            status = "This macro has been disabled and will take effect after turning on the switch in the upper right corner.";
            isWarning = true;
        }
        else if (string.IsNullOrEmpty(Definition.Hotkey))
        {
            status = "No shortcut keys have been set yet: click the input box and press the key you want to use";
            isWarning = true;
        }
        else if (error != null)
        {
            status = "The shortcut key does not take effect:" + error;
            isError = true;
        }
        else
        {
            var conflicts = Definition.EffectiveHotkeyType == HotKeyTypeEnum.KeyboardMonitor
                ? HotKeyPageViewModel.GetGameKeyBindingConflictLines(HotKey, _config.KeyBindingsConfig)
                : [];
            if (conflicts.Count > 0)
            {
                status = "This key is also bound in Genshin Impact, and the game will respond when pressed:" + string.Join("、", conflicts.Select(c => c.TrimStart('-', ' ')));
                isWarning = true;
            }
            else if (Definition.EffectiveHotkeyType == HotKeyTypeEnum.KeyboardMonitor)
            {
                status = "has taken effect. Keyboard and mouse monitoring requires first starting the screenshot capturer on the startup page. It will only respond when the game is in the foreground, and the keystrokes will be transmitted to the game at the same time.";
            }
            else
            {
                status = "has taken effect. Global hotkeys do not pass keys to the game and are only executed when the game is in the foreground";
            }
        }

        HotkeyStatus = status;
        HotkeyStatusIsError = isError;
        HotkeyStatusIsWarning = isWarning;
    }

    #endregion

    #region 脚本与解析

    /// <summary>
    /// Macro script, bound to script view
    /// </summary>
    public string Script
    {
        get => Definition.Script;
        set
        {
            if (Definition.Script == value)
            {
                return;
            }

            SetDefinitionScript(value);
            // Analyze the input of the script view after stabilization, and then reconstruct the steps based on the results.
            _parseTimer.Stop();
            _parseTimer.Start();
        }
    }

    /// <summary>
    /// All diagnostics
    /// </summary>
    public IReadOnlyList<KeyMacroDiagnostic> Diagnostics => Document.Diagnostics;

    /// <summary>
    /// Are there any diagnostics that need to be displayed?
    /// </summary>
    public bool HasDiagnostics => Document.Diagnostics.Count > 0;

    /// <summary>
    /// Is there any error in the script?
    /// </summary>
    public bool HasErrors => Document.HasError;

    /// <summary>
    /// Whether the step view is editable. Read only when there is an error in the script to avoid losing unparsable content when writing back
    /// </summary>
    public bool IsStepEditable => !Document.HasError;

    /// <summary>
    /// Whether the step view displays the prompt "No steps yet"
    /// </summary>
    public bool ShowEmptyStepsHint => Steps.Count == 0 && !Document.HasError;

    /// <summary>
    /// Tips when step view is read-only
    /// </summary>
    public string StepsReadOnlyMessage
    {
        get
        {
            var first = Document.Diagnostics.FirstOrDefault(d => d.IsError);
            return first == null ? string.Empty : $"There is an error in line {first.Line} of the script. Please correct it in the script view. The step view before correction is read-only.";
        }
    }

    /// <summary>
    /// Number of instructions and duration of each round
    /// </summary>
    public string SummaryText =>
        $"{Document.Commands.Count} instructions · Approximately {KeyMacroScriptWriter.FormatSeconds(Document.TotalWaitMs)} seconds per round";

    /// <summary>
    /// status bar text
    /// </summary>
    public string StatusText
    {
        get
        {
            if (Document.HasError)
            {
                return $"There are {Document.ErrorCount} errors, and the erroneous instructions will be skipped during execution.";
            }

            var warnings = Document.Diagnostics.Count(d => !d.IsError);
            return warnings > 0 ? $"Correct grammar, {warnings} reminders" : "Grammatically correct";
        }
    }

    /// <summary>
    /// Editing view: 0 is step view, 1 is script view, remember the last selection
    /// </summary>
    public int SelectedTabIndex
    {
        get => _config.KeyMacroConfig.PreferScriptView ? 1 : 0;
        set
        {
            _config.KeyMacroConfig.PreferScriptView = value == 1;
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Modify the macro definition script and ignore the subsequent property change notifications
    /// </summary>
    private void SetDefinitionScript(string script)
    {
        _settingScript = true;
        try
        {
            Definition.Script = script;
        }
        finally
        {
            _settingScript = false;
        }

        OnPropertyChanged(nameof(Script));
    }

    /// <summary>
    /// Reparse script
    /// </summary>
    /// <param name="rebuildSteps">Whether to rebuild the step view according to the parsing results when there is no error</param>
    private void Reparse(bool rebuildSteps)
    {
        Document = KeyMacroParser.Parse(Definition.Script, KeyMacroRunner.CreateParseOptions(Definition.TriggerMode, HotKey));
        if (rebuildSteps && !Document.HasError)
        {
            RebuildSteps();
        }
    }

    /// <summary>
    /// Rebuild the step view according to the analysis results and try to retain the selected position
    /// </summary>
    private void RebuildSteps()
    {
        var selectedIndex = SelectedStep == null ? -1 : Steps.IndexOf(SelectedStep);
        _rebuildingSteps = true;
        try
        {
            foreach (var step in Steps)
            {
                step.Changed -= OnStepChanged;
            }

            Steps.Clear();
            foreach (var step in Document.Steps)
            {
                var vm = KeyMacroStepViewModel.FromStep(step);
                vm.Changed += OnStepChanged;
                Steps.Add(vm);
            }

            RenumberSteps();
        }
        finally
        {
            _rebuildingSteps = false;
        }

        SelectedStep = selectedIndex >= 0 && selectedIndex < Steps.Count ? Steps[selectedIndex] : null;
    }

    /// <summary>
    /// Macro definition changes: the file is modified externally, or the trigger settings are modified on this page
    /// </summary>
    private void OnDefinitionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(KeyMacroDefinition.Name):
                EditingName = Definition.Name;
                OnPropertyChanged(nameof(Name));
                break;
            case nameof(KeyMacroDefinition.Enabled):
                OnPropertyChanged(nameof(Enabled));
                break;
            case nameof(KeyMacroDefinition.Script):
                if (!_settingScript)
                {
                    // File modified externally: parse and rebuild steps immediately
                    OnPropertyChanged(nameof(Script));
                    Reparse(true);
                }

                return;
            case nameof(KeyMacroDefinition.Hotkey):
            case nameof(KeyMacroDefinition.HotkeyType):
            case nameof(KeyMacroDefinition.TriggerMode):
                OnPropertyChanged(nameof(HotKey));
                OnPropertyChanged(nameof(HotKeyTypeName));
                OnPropertyChanged(nameof(LocalizedHotKeyTypeName));
                OnPropertyChanged(nameof(CanSwitchHotKeyType));
                OnPropertyChanged(nameof(IsOnceMode));
                OnPropertyChanged(nameof(IsHoldMode));
                OnPropertyChanged(nameof(IsToggleMode));
                OnPropertyChanged(nameof(ModeDescription));
                OnPropertyChanged(nameof(ModeName));
                OnPropertyChanged(nameof(ListHotkeyText));
                // Checks for own shortcuts and loop waits depend on these settings
                Reparse(false);
                break;
        }

        UpdateStatus();
    }

    #endregion

    #region 步骤编辑

    /// <summary>
    /// Insert a new step after the selected step, or append to the end if not selected
    /// </summary>
    [RelayCommand]
    private void AddStep(KeyMacroCommandKind kind)
    {
        if (!IsStepEditable)
        {
            return;
        }

        var step = KeyMacroStepViewModel.Create(kind);
        var index = SelectedStep == null ? Steps.Count : Steps.IndexOf(SelectedStep) + 1;
        InsertStep(index, step);
    }

    /// <summary>
    /// Copy the step and insert it after it
    /// </summary>
    [RelayCommand]
    private void DuplicateStep(KeyMacroStepViewModel? step)
    {
        step ??= SelectedStep;
        if (!IsStepEditable || step == null)
        {
            return;
        }

        InsertStep(Steps.IndexOf(step) + 1, step.Clone());
    }

    /// <summary>
    /// Delete steps and select adjacent steps
    /// </summary>
    [RelayCommand]
    private void DeleteStep(KeyMacroStepViewModel? step)
    {
        step ??= SelectedStep;
        if (!IsStepEditable || step == null)
        {
            return;
        }

        var index = Steps.IndexOf(step);
        if (index < 0)
        {
            return;
        }

        step.Changed -= OnStepChanged;
        Steps.RemoveAt(index);
        SelectedStep = Steps.Count == 0 ? null : Steps[Math.Min(index, Steps.Count - 1)];
    }

    /// <summary>
    /// Move up steps
    /// </summary>
    [RelayCommand]
    private void MoveStepUp(KeyMacroStepViewModel? step)
    {
        MoveStep(step, -1);
    }

    /// <summary>
    /// Move down steps
    /// </summary>
    [RelayCommand]
    private void MoveStepDown(KeyMacroStepViewModel? step)
    {
        MoveStep(step, 1);
    }

    /// <summary>
    /// Undo the last step edit
    /// </summary>
    [RelayCommand]
    private void Undo()
    {
        RestoreHistory(_undo, _redo);
    }

    /// <summary>
    /// Redo
    /// </summary>
    [RelayCommand]
    private void Redo()
    {
        RestoreHistory(_redo, _undo);
    }

    /// <summary>
    /// Insert step and select
    /// </summary>
    private void InsertStep(int index, KeyMacroStepViewModel step)
    {
        step.Changed += OnStepChanged;
        Steps.Insert(Math.Clamp(index, 0, Steps.Count), step);
        SelectedStep = step;
    }

    /// <summary>
    /// Move steps by offset
    /// </summary>
    private void MoveStep(KeyMacroStepViewModel? step, int offset)
    {
        step ??= SelectedStep;
        if (!IsStepEditable || step == null)
        {
            return;
        }

        var index = Steps.IndexOf(step);
        var target = index + offset;
        if (index < 0 || target < 0 || target >= Steps.Count)
        {
            return;
        }

        Steps.Move(index, target);
        SelectedStep = step;
    }

    /// <summary>
    /// Restore scripts from one history stack and push the current script into another stack
    /// </summary>
    private void RestoreHistory(List<string> from, List<string> to)
    {
        if (from.Count == 0)
        {
            return;
        }

        var script = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add(Definition.Script);
        _lastUndoRecord = DateTime.MinValue;
        SetDefinitionScript(script);
        Reparse(true);
    }

    /// <summary>
    /// Content changes of a certain step
    /// </summary>
    private void OnStepChanged(object? sender, EventArgs e)
    {
        OnStepsEdited();
    }

    /// <summary>
    /// Step addition, deletion and sorting (including drag sorting)
    /// </summary>
    private void OnStepsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        OnPropertyChanged(nameof(ShowEmptyStepsHint));
        if (_rebuildingSteps)
        {
            return;
        }

        // New objects generated by drag sorting (when copying) must also be subscribed
        foreach (var added in e.NewItems?.OfType<KeyMacroStepViewModel>() ?? [])
        {
            added.Changed -= OnStepChanged;
            added.Changed += OnStepChanged;
        }

        OnStepsEdited();
    }

    /// <summary>
    /// The step is edited: the undo is recorded, and the script is scheduled to be written back after the operation is completed.
    /// </summary>
    private void OnStepsEdited()
    {
        if (_rebuildingSteps)
        {
            return;
        }

        // The writeback has not yet been executed, and the script at this time is the content before editing.
        var now = DateTime.UtcNow;
        if (now - _lastUndoRecord > UndoMergeWindow)
        {
            _undo.Add(Definition.Script);
            if (_undo.Count > MaxUndoSteps)
            {
                _undo.RemoveAt(0);
            }

            _redo.Clear();
        }

        _lastUndoRecord = now;
        if (_writePending)
        {
            return;
        }

        _writePending = true;
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(WriteStepsToScript));
    }

    /// <summary>
    /// Write the steps back to the script and parse them immediately (do not rebuild the steps, retain the interface state)
    /// </summary>
    private void WriteStepsToScript()
    {
        _writePending = false;
        RenumberSteps();
        var script = KeyMacroScriptWriter.Write(Steps.Select(s => s.ToStep()));
        if (script != Definition.Script)
        {
            SetDefinitionScript(script);
        }

        Reparse(false);
    }

    /// <summary>
    /// Update step number
    /// </summary>
    private void RenumberSteps()
    {
        for (var i = 0; i < Steps.Count; i++)
        {
            Steps[i].Index = i + 1;
        }
    }

    #endregion

    #region 脚本视图

    /// <summary>
    /// "Insert key" After capturing the key, insert keypress (key name) at the cursor
    /// </summary>
    partial void OnInsertKeyNameChanged(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return;
        }

        RequestInsert($"keypress({value})");
        InsertKeyName = string.Empty;
    }

    /// <summary>
    /// Syntax cheat: Insert example at cursor
    /// </summary>
    [RelayCommand]
    private void InsertExample(KeyMacroCommandInfo? info)
    {
        if (info != null)
        {
            RequestInsert(info.Example);
        }
    }

    /// <summary>
    /// Jump to the location of the diagnostics and switch to script view
    /// </summary>
    [RelayCommand]
    private void JumpToDiagnostic(KeyMacroDiagnostic? diagnostic)
    {
        if (diagnostic == null || diagnostic.Line <= 0)
        {
            return;
        }

        SelectedTabIndex = 1;
        EditorRequest = new KeyMacroEditorRequest(++_requestId, KeyMacroEditorRequestKind.Jump, Line: diagnostic.Line,
            Column: diagnostic.Column, Length: diagnostic.Length);
    }

    /// <summary>
    /// View diagnosis: jump to the first error when there is an error, switch to script view to view the problem list when there is only a reminder
    /// </summary>
    [RelayCommand]
    private void ShowDiagnostics()
    {
        var firstError = Document.Diagnostics.FirstOrDefault(d => d.IsError);
        if (firstError is { Line: > 0 })
        {
            JumpToDiagnostic(firstError);
            return;
        }

        SelectedTabIndex = 1;
    }

    /// <summary>
    /// Requests the editor to insert text at the cursor
    /// </summary>
    private void RequestInsert(string text)
    {
        EditorRequest = new KeyMacroEditorRequest(++_requestId, KeyMacroEditorRequestKind.Insert, text);
    }

    #endregion

    /// <inheritdoc />
    public void Dispose()
    {
        _parseTimer.Stop();
        Definition.PropertyChanged -= OnDefinitionPropertyChanged;
        Steps.CollectionChanged -= OnStepsCollectionChanged;
        foreach (var step in Steps)
        {
            step.Changed -= OnStepChanged;
        }
    }
}
