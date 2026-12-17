using System;
using System.Collections.Generic;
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
/// Shared settings editor: Category navigation, search and filtering on the left, valid values, sources and recovery inheritance displayed item by item on the right; modifications are immediately written to the editing object.
/// The same editor is used for task tree nodes (showing inheritance, alternatives) and settings drafts (not showing inheritance).
/// </summary>
public partial class PuloniaSharedSettingsEditorViewModel : ObservableObject, IDisposable
{
    /// <summary>Edit object. </summary>
    private readonly PuloniaSharedSettingsTarget _target;

    /// <summary>Edit session; when empty, plan selection and saving are not provided. </summary>
    private readonly PuloniaPlanEditingSession? _session;

    /// <summary>Window entry; when empty, route CD and plan management windows will not be provided. </summary>
    private readonly IPuloniaTaskSettingsDialogs? _dialogs;

    /// <summary>All lines, in directory order. </summary>
    private readonly List<PuloniaSharedSettingRowViewModel> _rows = [];

    /// <summary>The valid value obtained from the latest refresh, used to determine display and activation conditions. </summary>
    private IReadOnlyDictionary<string, PuloniaSharedSettingEffectiveValue> _effective =
        new Dictionary<string, PuloniaSharedSettingEffectiveValue>();

    /// <summary> is being refreshed, and the plan drop-down changes during the period will not be written back. </summary>
    private bool _isRefreshing;

    /// <summary>Edit object for the host window to read title and other information. </summary>
    public PuloniaSharedSettingsTarget Target => _target;

    /// <summary>Title. </summary>
    public string Title => _target.Title;

    /// Description under the <summary> title. </summary>
    public string Description => _target.Description;

    /// <summary>Whether to display the inheritance source and "same as inherited value" prompts. </summary>
    public bool ShowsInheritance => _target.ShowsInheritance;

    /// <summary>Whether to provide plan selection. </summary>
    public bool CanSelectProfile => _target.SupportsProfile && _session is not null;

    /// <summary>The editing object still exists and can be modified. </summary>
    public bool IsEditable => _target.IsAvailable;

    /// <summary>Left category. </summary>
    public ObservableCollection<PuloniaSharedSettingCategoryViewModel> Categories { get; } = [];

    /// <summary>Current category. </summary>
    [ObservableProperty] private PuloniaSharedSettingCategoryViewModel? _selectedCategory;

    /// <summary>Search for text; when not empty, displays hits across categories. </summary>
    [ObservableProperty] private string _searchText = string.Empty;

    /// <summary>Only items covered by the edit object are displayed. </summary>
    [ObservableProperty] private bool _showOnlyOverridden;

    /// <summary>Show advanced setting items; overridden advanced items are always displayed. </summary>
    [ObservableProperty] private bool _showAdvanced;

    /// The row currently displayed on the right side of <summary>. </summary>
    public ObservableCollection<PuloniaSharedSettingRowViewModel> VisibleRows { get; } = [];

    /// <summary>Title on the right. </summary>
    [ObservableProperty] private string _listHeader = string.Empty;

    /// <summary>Explanation under the title on the right (affects the number of tasks or unused prompts). </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasListHint))]
    private string? _listHint;

    /// <summary>Whether to display the description on the right. </summary>
    public bool HasListHint => !string.IsNullOrEmpty(ListHint);

    /// <summary>There are no rows to display. </summary>
    [ObservableProperty] private bool _isEmpty;

    /// <summary>Instructions when there are no rows to display. </summary>
    [ObservableProperty] private string _emptyText = string.Empty;

    /// <summary>Coverage statistics at the bottom. </summary>
    [ObservableProperty] private string _footerText = string.Empty;

    /// <summary>The last operation result or error. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    private string? _message;

    /// <summary>Whether to display the operation results. </summary>
    public bool HasMessage => !string.IsNullOrEmpty(Message);

    /// <summary>Options available. </summary>
    public ObservableCollection<PuloniaSettingsProfileOptionViewModel> ProfileOptions { get; } = [];

    /// <summary>Current plan. </summary>
    [ObservableProperty] private PuloniaSettingsProfileOptionViewModel? _selectedProfileOption;

    /// <summary>Program missing and other prompts. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProfileWarning))]
    private string? _profileWarning;

    /// <summary>Whether to display the solution prompt. </summary>
    public bool HasProfileWarning => !string.IsNullOrEmpty(ProfileWarning);

    /// <summary>"See only modified" filtered text. </summary>
    public string OnlyOverriddenLabel => ShowsInheritance ? "Only view modifications of this node" : "See only settings";

    /// <summary>The text of the batch restore button. </summary>
    public string ResetAllText => ShowsInheritance ? "Restore all inheritance" : "Clear plan";

    /// <summary>Currently the editable plan is suspended. </summary>
    public bool CanEditProfile => SelectedProfileOption?.Id is { } id && _session?.Profiles.Any(item => item.Id == id) == true;

    /// <summary>
    /// Build editor; node mode requires a session to select and save scenarios, display route CD status, and window entry for route CD and scenario management.
    /// </summary>
    public PuloniaSharedSettingsEditorViewModel(PuloniaSharedSettingsTarget target,
        PuloniaPlanEditingSession? session = null, IPuloniaTaskSettingsDialogs? dialogs = null)
    {
        _target = target;
        _session = session;
        _dialogs = dialogs;

        // 1. Create rows and categories; leaves only display the settings used by their capabilities
        var allowed = target.AllowedKeys;
        foreach (var category in PuloniaSettingCatalog.Categories.OrderBy(item => item.Order))
        {
            var rows = PuloniaSettingCatalog.Definitions
                .Where(definition => definition.Category == category.Id && (allowed is null || allowed.Contains(definition.Key)))
                .OrderBy(definition => definition.Order)
                .Select(definition => new PuloniaSharedSettingRowViewModel(this, definition, category.DisplayName))
                .ToList();
            if (rows.Count == 0)
                continue;
            _rows.AddRange(rows);
            Categories.Add(new PuloniaSharedSettingCategoryViewModel(category, rows));
        }

        // 2. After reading the current value, the first covered category is selected by default, followed by the first category used by the task.
        Refresh();
        _selectedCategory = Categories.FirstOrDefault(item => item.HasOverrides)
                            ?? Categories.FirstOrDefault(item => !item.IsUnused)
                            ?? Categories.FirstOrDefault();
        UpdateVisibleRows();
        _target.Changed += OnTargetChanged;
    }

    /// The input of row <summary> is written to the editing object; when it fails, it prompts and restores to the value in the model. </summary>
    internal void Commit(PuloniaSharedSettingRowViewModel row, JToken value)
    {
        if (!IsEditable)
            return;
        try
        {
            _target.Set(row.Key, value);
            Message = null;
        }
        catch (Exception ex) when (ex is PuloniaTaskValidationException or InvalidOperationException or ArgumentException)
        {
            Message = $"'{row.DisplayName}' is not valid: {ex.Message}";
            Refresh();
        }
    }

    /// <summary>Restore inheritance of an item. </summary>
    internal void Reset(PuloniaSharedSettingRowViewModel row)
    {
        if (!IsEditable)
            return;
        try { _target.Reset(row.Key); }
        catch (InvalidOperationException ex) { Message = ex.Message; }
    }

    /// <summary>Open the route CD form; after confirmation, write this item as a whole, and select to remove the overwrite when restoring inheritance. Leaf nodes also display the account status and can clear records. </summary>
    internal void EditRouteCooldown(PuloniaSharedSettingRowViewModel row)
    {
        if (_dialogs is null || !IsEditable)
            return;
        try
        {
            PuloniaRouteCooldownViewModel draft;
            var isLeaf = false;
            if (_target is PuloniaNodeSharedSettingsTarget node)
            {
                draft = node.Document.CreateRouteCooldownDraft(node.Node);
                isLeaf = node.Node.IsLeaf;
                // Leaf in task plan: Display CD status, clear entry and cross-plan rule differences by plan selected account
                _session?.AttachCooldownStatus(draft, node.Node);
            }
            else
            {
                draft = new PuloniaRouteCooldownViewModel();
                draft.Load(row.LoadedValue, row.SourceText);
            }
            var original = draft.BuildValue();
            if (_dialogs.EditRouteCooldown(draft, isLeaf) is not { } result)
                return;
            if (result.RestoreInheritance)
                _target.Reset(row.Key);
            else if (!JToken.DeepEquals(original, draft.BuildValue()))
                _target.Set(row.Key, draft.BuildValue());
        }
        catch (Exception ex) when (ex is PuloniaTaskValidationException or FormatException or ArgumentException or OverflowException
                                       or InvalidOperationException)
        {
            Message = "Route CD not in effect:" + ex.Message;
        }
    }

    /// <summary>Restore inheritance of all setting items. </summary>
    [RelayCommand]
    private void ResetAll()
    {
        if (!IsEditable)
            return;
        try
        {
            _target.ResetAll();
            Message = ShowsInheritance ? "All inheritance has been restored and can be revoked." : "All settings in the plan have been cleared.";
        }
        catch (InvalidOperationException ex) { Message = ex.Message; }
    }

    /// <summary>Remove overrides with the same inherited value. </summary>
    [RelayCommand]
    private void RemoveRedundant()
    {
        if (_target is not PuloniaNodeSharedSettingsTarget node || !IsEditable)
            return;
        try
        {
            var count = node.RemoveRedundant();
            Message = count == 0 ? "There is no equivalent override for inherited values." : $"{count} overrides with the same inherited value have been removed and can be undone.";
        }
        catch (InvalidOperationException ex) { Message = ex.Message; }
    }

    /// <summary>Clear the search text. </summary>
    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    /// <summary>
    /// Save the settings of this node as a new scheme; bring the contents of the original scheme with you, and the effective values ​​will not change after you choose to use them instead.
    /// </summary>
    [RelayCommand]
    private async Task SaveAsProfileAsync()
    {
        if (_target is not PuloniaNodeSharedSettingsTarget node || _session is null || !IsEditable)
            return;
        var current = node.ProfileId is { } currentId ? _session.Profiles.FirstOrDefault(item => item.Id == currentId) : null;
        var settings = (JObject?)current?.Settings.DeepClone() ?? new JObject();
        foreach (var property in node.OwnSettings.Properties())
            settings[property.Name] = property.Value.DeepClone();
        if (settings.Count == 0)
        {
            Message = "This node has not set any items and has no content to save.";
            return;
        }
        var name = PromptDialog.Prompt("Please enter a plan name; the plan can be used on any node in any plan.", "Save as setup plan",
            node.Node.IsRoot ? node.Document.Name : node.Node.Name).Trim();
        if (string.IsNullOrWhiteSpace(name))
            return;
        try
        {
            var saved = await _session.SaveProfileAsync(new PuloniaSettingsProfile { Name = name, Settings = settings });
            var replace = await ThemedMessageBox.QuestionAsync(
                $"The plan '{saved.Name}' ({saved.Settings.Count} items) has been saved. \n\n Let this node switch to this solution and remove the {node.OwnSettings.Count} overrides on this node? Valid values ​​remain unchanged and can be revoked.",
                "Save as setup plan");
            if (replace == MessageBoxResult.Yes)
                node.Document.UseProfileInsteadOfSettings(node.Node, saved.Id);
            Message = $"The plan '{saved.Name}' has been saved.";
        }
        catch (Exception ex) when (ex is PuloniaTaskValidationException or InvalidOperationException or System.IO.IOException)
        {
            Message = "Failed to save scheme:" + ex.Message;
        }
    }

    /// <summary>Open solution management and locate the current solution. </summary>
    [RelayCommand]
    private void EditProfile() => OpenProfileManager(SelectedProfileOption?.Id);

    /// <summary>Open solution management. </summary>
    [RelayCommand]
    private void ManageProfiles() => OpenProfileManager(null);

    /// <summary>Open the solution management window; close and re-read. </summary>
    private void OpenProfileManager(string? profileId)
    {
        if (_session is null || _dialogs is null)
            return;
        _dialogs.ManageProfiles(_session, profileId);
        Refresh();
    }

    /// <summary>The node is written immediately when the scheme drop-down box changes; the assignment during the refresh period is not written back. </summary>
    partial void OnSelectedProfileOptionChanged(PuloniaSettingsProfileOptionViewModel? value)
    {
        OnPropertyChanged(nameof(CanEditProfile));
        if (_isRefreshing || _target is not PuloniaNodeSharedSettingsTarget node || !IsEditable)
            return;
        try { node.SelectProfile(value?.Id); }
        catch (InvalidOperationException ex) { Message = ex.Message; }
    }

    /// <summary>Update the right side after switching categories. </summary>
    partial void OnSelectedCategoryChanged(PuloniaSharedSettingCategoryViewModel? value) => UpdateVisibleRows();

    /// <summary>Update the right side after the search text changes. </summary>
    partial void OnSearchTextChanged(string value) => UpdateVisibleRows();

    /// <summary>Update the right side after filtering changes. </summary>
    partial void OnShowOnlyOverriddenChanged(bool value) => UpdateVisibleRows();

    /// <summary>Update the right side after filtering changes. </summary>
    partial void OnShowAdvancedChanged(bool value) => UpdateVisibleRows();

    /// <summary>Edit object is re-read after external changes. </summary>
    private void OnTargetChanged(object? sender, EventArgs e) => Refresh();

    /// <summary>
    /// Reread all valid values, sources, activation conditions, prompts and statistics, and then update the visible rows on the right.
    /// </summary>
    private void Refresh()
    {
        _isRefreshing = true;
        try
        {
            OnPropertyChanged(nameof(Title));
            OnPropertyChanged(nameof(IsEditable));
            if (!IsEditable)
                Message = "This node has been deleted or revoked, and the settings can no longer be modified.";

            // 1. Row: value, source, whether to overwrite, whether it is the same as the inherited value, and enabling conditions
            _effective = _target.GetEffective();
            var inherited = _target.GetInherited();
            var own = _target.OwnSettings;
            foreach (var row in _rows)
            {
                var effective = _effective[row.Key];
                var overridden = own.ContainsKey(row.Key);
                row.Load(effective.Value, effective.Source, effective.Kind, overridden,
                    overridden && inherited.TryGetValue(row.Key, out var inheritedValue) && JToken.DeepEquals(own[row.Key], inheritedValue),
                    ShowsInheritance ? _target.GetHistoryText(row.Key) : string.Empty);
                var enabled = PuloniaSettingCatalog.Evaluate(row.Definition.EnabledWhen, ValueOf);
                row.IsEditable = IsEditable && enabled;
                row.DisabledReason = enabled ? null : row.Definition.DisabledReason;
            }
            ApplyWarnings();

            // 2. Category: number of coverage and number of tasks affected; categories that are not used by tasks under the group are grayed out
            var usage = _target.CategoryUsage;
            foreach (var category in Categories)
            {
                category.OverrideCount = category.Rows.Count(row => row.IsOverridden);
                category.UsageText = usage?.GetValueOrDefault(category.Category.Id);
                category.IsUnused = usage is not null && !usage.ContainsKey(category.Category.Id);
            }
            FooterText = ShowsInheritance
                ? own.Count == 0 ? "This node is not covered, and all settings from the upper layer are used." : $"This node covers {own.Count} items."
                : own.Count == 0 ? "There are no items set in the scheme yet." : $"The scenario contains {own.Count} settings.";

            // 3. Plan options
            if (CanSelectProfile && _target is PuloniaNodeSharedSettingsTarget node)
                RefreshProfileOptions(node);
        }
        finally
        {
            _isRefreshing = false;
        }
        UpdateVisibleRows();
    }

    /// <summary>Rebuild scheme option; add a warning item when the scheme referenced by the node does not exist, and do not automatically clear the selection. </summary>
    private void RefreshProfileOptions(PuloniaNodeSharedSettingsTarget node)
    {
        var options = new List<PuloniaSettingsProfileOptionViewModel> { new(null, "Not using a scheme") };
        options.AddRange(_session!.Profiles.Select(profile => new PuloniaSettingsProfileOptionViewModel(profile.Id,
            $"{profile.Name}({profile.Settings.Count} items)")));
        ProfileWarning = null;
        if (node.ProfileId is { } id && options.All(option => option.Id != id))
        {
            options.Add(new PuloniaSettingsProfileOptionViewModel(id, "⚠ The plan no longer exists:" + id));
            ProfileWarning = "The configuration scheme used by this node no longer exists. Please select it again before running; this selection will not be cleared automatically.";
        }
        if (!ProfileOptions.Select(option => option).SequenceEqual(options))
        {
            ProfileOptions.Clear();
            foreach (var option in options)
                ProfileOptions.Add(option);
        }
        SelectedProfileOption = ProfileOptions.FirstOrDefault(option => option.Id == node.ProfileId) ?? ProfileOptions[0];
        OnPropertyChanged(nameof(CanEditProfile));
    }

    /// <summary>
    /// A cross-constraint prompt indicating how it will be corrected at runtime; does not block input.
    /// </summary>
    private void ApplyWarnings()
    {
        foreach (var row in _rows)
            row.Warning = null;
        var distance = ValueOf("hurry.distance")?.Value<double?>();
        if (distance is not null)
        {
            if (Find("hurry.approach_stop_distance") is { } approach && approach.LoadedValue.Value<double?>() > distance)
                approach.Warning = $"If the distance is greater than the rush enable distance, press {distance} meter during operation.";
            if (Find("hurry.mwk_jump_fly_distance") is { } jump && jump.LoadedValue.Value<double?>() <= distance)
                jump.Warning = $"It needs to be greater than the driving distance, and it will be automatically adjusted during operation.{distance + 1}rice.";
        }
        if (ValueOf("fight_end.rotate_find_enemy_enabled")?.Value<bool>() == true
            && ValueOf("fight_end.skip_check_when_enemy_visible")?.Value<bool>() == true)
        {
            const string text = "It is mutually exclusive with another item. When turned on at the same time, the running method is 'skip the end check when the enemy is visible'.";
            if (Find("fight_end.rotate_find_enemy_enabled") is { } rotate) rotate.Warning = text;
            if (Find("fight_end.skip_check_when_enemy_visible") is { } skip) skip.Warning = text;
        }

        PuloniaSharedSettingRowViewModel? Find(string key) => _rows.FirstOrDefault(row => row.Key == key);
    }

    /// <summary>
    /// Calculate the visible rows on the right: cross categories when searching, otherwise only look at the current category; filter by display conditions, advanced and "see only coverage".
    /// The collection content will not be rebuilt when it has not changed to avoid interrupting the input control.
    /// </summary>
    private void UpdateVisibleRows()
    {
        var search = SearchText.Trim();
        var searching = search.Length > 0;
        var candidates = searching ? (IEnumerable<PuloniaSharedSettingRowViewModel>)_rows : SelectedCategory?.Rows ?? [];
        var visible = candidates.Where(row => IsRowVisible(row, searching, search)).ToList();

        foreach (var category in Categories)
            category.MatchCount = searching ? category.Rows.Count(row => IsRowVisible(row, true, search)) : 0;
        if (!VisibleRows.SequenceEqual(visible))
        {
            VisibleRows.Clear();
            foreach (var row in visible)
                VisibleRows.Add(row);
        }

        ListHeader = searching ? $"Search for '{search}'" : SelectedCategory?.DisplayName ?? string.Empty;
        ListHint = searching ? null
            : SelectedCategory is { IsUnused: true } ? "There are currently no tasks using these settings under this group; once set, they will take effect for tasks added in the future."
            : SelectedCategory?.UsageText;
        IsEmpty = visible.Count == 0;
        EmptyText = searching ? "No matching setting."
            : ShowOnlyOverridden ? (ShowsInheritance ? "There are no items modified by this node in this category." : "There are no items set in this category.")
            : "The setting items in this category are all in 'Show Advanced Settings' or do not need to be set under current conditions.";
    }

    /// <summary> Determine whether a row is displayed; overwritten items are always displayed for easy viewing and recovery. </summary>
    private bool IsRowVisible(PuloniaSharedSettingRowViewModel row, bool searching, string search)
    {
        if (ShowOnlyOverridden && !row.IsOverridden)
            return false;
        if (searching && !(row.DisplayName.Contains(search, StringComparison.OrdinalIgnoreCase)
                           || row.Description.Contains(search, StringComparison.OrdinalIgnoreCase)
                           || row.Key.Contains(search, StringComparison.OrdinalIgnoreCase)))
            return false;
        if (row.IsOverridden)
            return true;
        if (row.IsAdvanced && !ShowAdvanced && !searching)
            return false;
        return PuloniaSettingCatalog.Evaluate(row.Definition.VisibleWhen, ValueOf);
    }

    /// <summary>Get the current effective value of the setting item. </summary>
    private JToken? ValueOf(string key) => _effective.TryGetValue(key, out var item) ? item.Value : null;

    /// <summary>Release the edit object event and release the edit object. </summary>
    public void Dispose()
    {
        _target.Changed -= OnTargetChanged;
        _target.Dispose();
    }
}
