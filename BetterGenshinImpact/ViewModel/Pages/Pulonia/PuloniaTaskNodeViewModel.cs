using System;
using System.Collections.ObjectModel;
using BetterGenshinImpact.Pulonia.Executors;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>
/// Wraps an editable task node responsible for tree display properties and node-level editing commands.
/// </summary>
public partial class PuloniaTaskNodeViewModel : ObservableObject
{
    /// <summary>
    /// The edit document to which the node belongs.
    /// </summary>
    private readonly PuloniaTaskPlanDocumentViewModel _document;

    /// <summary>
    /// The current package's persistence model.
    /// </summary>
    private readonly PuloniaTask _model;

    /// <summary>
    /// The parent node; the root node is null.
    /// </summary>
    private PuloniaTaskNodeViewModel? _parent;

    /// <summary>
    /// The children node wraps the collection in the same order as the model Children.
    /// </summary>
    public ObservableCollection<PuloniaTaskNodeViewModel> Children { get; } = [];

    /// <summary>
    /// The persistent node model is only open to the same editing module.
    /// </summary>
    internal PuloniaTask Model => _model;

    /// <summary>
    /// The edit document to which the node belongs.
    /// </summary>
    internal PuloniaTaskPlanDocumentViewModel Document => _document;

    /// <summary>
    /// The parent node; the root node is null.
    /// </summary>
    public PuloniaTaskNodeViewModel? Parent => _parent;

    /// <summary>
    /// Stable node ID.
    /// </summary>
    public string Id => _model.Id;

    /// <summary>
    /// Persistence task type.
    /// </summary>
    public string TaskType => _model.TaskType;

    /// <summary>
    /// User-visible task type name.
    /// </summary>
    public string TypeDisplayName => _model.Source?.Kind switch
    {
        "plan" => "Plan reference",
        "directory" => "directory reference",
        _ => _model.TaskType switch
        {
            "group" => "Group",
            "pathing" => "Map Tracking",
            "javascript" => "JS Script",
            "keymouse" => "Recording Playback",
            "shell" => "Shell",
            "csharp" => "In-process C#",
            _ when PuloniaSoloTaskExecutor.IsSoloTaskType(_model.TaskType) => "Independent Tasks",
            _ => _model.TaskType
        }
    };

    /// <summary>
    /// The icon corresponding to the type before the task tree name makes it easy to quickly distinguish between groups, references and various types of tasks; the classification is consistent with <see cref="TypeDisplayName"/>.
    /// </summary>
    public SymbolRegular TypeIcon => _model.Source?.Kind switch
    {
        "plan" => SymbolRegular.Link24,
        "directory" => SymbolRegular.FolderLink24,
        _ => _model.TaskType switch
        {
            "group" => SymbolRegular.Folder24,
            "pathing" => SymbolRegular.Map24,
            "javascript" => SymbolRegular.Code24,
            "keymouse" => SymbolRegular.Record24,
            "shell" => SymbolRegular.WindowConsole20,
            "csharp" => SymbolRegular.CodeBlock24,
            _ when PuloniaSoloTaskExecutor.IsSoloTaskType(_model.TaskType) => SymbolRegular.Apps24,
            _ => SymbolRegular.TaskListLtr24
        }
    };

    /// <summary>
    /// Whether the current node can be updated from native content and pinned to task usage version.
    /// </summary>
    public bool CanUpdateResourceVersion => _model.TaskType is "pathing" or "javascript" or "keymouse"
                                            || _model is { TaskType: "group", Source.Kind: "directory" };

    /// <summary>The most recently read disk resource version is only used for update prompts and does not automatically write back the plan. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResourceUpdate), nameof(HasResourceNotice), nameof(ResourceUpdateText), nameof(ResourceUpdateToolTip))]
    private string? _currentResourceVersion;

    /// <summary>The most recently checked source commit, recorded separately from the resource fingerprint in case only dependencies change during an update. </summary>
    public string? CurrentRepositoryRevision { get; set; }

    /// <summary>The task currently uses the version number declared in the resource body, which is only used for interface display. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResourceUpdateText), nameof(ResourceUpdateToolTip), nameof(ResourceVersionText))]
    private string? _approvedDeclaredVersion;

    /// <summary>The version number declared in the current resource body of the local warehouse, which is only used for interface display. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResourceUpdateText), nameof(ResourceUpdateToolTip))]
    private string? _currentDeclaredVersion;

    /// <summary>Resource reading error; failed reading cannot be regarded as a new version for users to update. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResourceNotice), nameof(ResourceUpdateText), nameof(ResourceUpdateToolTip))]
    private string? _resourceCheckError;

    /// <summary>The number of resource updates in the planned reference. The reference node also needs to have visible update prompts. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResourceUpdate), nameof(HasResourceNotice))]
    private int _referencedResourceUpdateCount;

    /// <summary>The resource version is different or has not been fixed yet, waiting for the user to update the task resource. </summary>
    public bool HasResourceUpdate => ReferencedResourceUpdateCount > 0 || (CanUpdateResourceVersion && CurrentResourceVersion is not null
        && CurrentResourceVersion != (_model.Source?.Kind == "directory" ? _model.Source.Version : _model.ResourceVersion));

    /// <summary> Whether to display resource update or read error tags after the tree name. </summary>
    public bool HasResourceNotice => HasResourceUpdate || ResourceCheckError is not null;

    /// <summary>The status text of the small label does not use color as the only prompt. </summary>
    public string ResourceUpdateText => ResourceCheckError is not null
        ? ResourceCheckError.StartsWith("Removed from source:", StringComparison.Ordinal) ? "Removed from source"
        : _model.Resource is not null || _model.Source?.Resource is not null ? "Check failed" : "Resource unavailable"
        : ReferencedResourceUpdateCount > 0 ? $"{ReferencedResourceUpdateCount} items have been updated"
        : HasDeclaredVersionChange ? $"There is an update {FormatDeclaredVersion(ApprovedDeclaredVersion)} → {FormatDeclaredVersion(CurrentDeclaredVersion)}"
        : "There is an update";

    /// The specific reason for the <summary> tag, file updates must be confirmed by the user before affecting new operations. </summary>
    public string ResourceUpdateToolTip => ResourceCheckError
        ?? (ReferencedResourceUpdateCount > 0
            ? $"There are {ReferencedResourceUpdateCount} task resources in the reference plan that can be updated."
            : HasDeclaredVersionChange
                ? $"The task uses version {ApprovedDeclaredVersion}, and the local warehouse version {CurrentDeclaredVersion}. You can right-click to update this task resource, or update the entire plan on the plan card."
                : "The content of the local warehouse is different from the version used by the task; you can right-click to update this task resource, or update the entire plan on the plan card.");

    /// <summary>The declared version only displays arrows when there are values ​​at both ends and the text is different, and does not participate in update judgment. </summary>
    private bool HasDeclaredVersionChange => HasResourceUpdate
        && !string.IsNullOrWhiteSpace(ApprovedDeclaredVersion)
        && !string.IsNullOrWhiteSpace(CurrentDeclaredVersion)
        && !string.Equals(ApprovedDeclaredVersion, CurrentDeclaredVersion, StringComparison.Ordinal);

    /// <summary>Limit the repository declaration version to the length that fits the task tree tag, and the full value is still displayed on hover. </summary>
    private static string FormatDeclaredVersion(string? version)
        => version is { Length: > 14 } ? version[..13] + "…" : version ?? string.Empty;

    /// <summary>
    /// Summary of currently pinned resource versions.
    /// </summary>
    public string ResourceVersionText
    {
        get
        {
            var version = _model.Source?.Kind == "directory"
                ? _model.Source.Version
                : _model.ResourceVersion;
            if (!string.IsNullOrWhiteSpace(ApprovedDeclaredVersion)) return ApprovedDeclaredVersion;
            return string.IsNullOrWhiteSpace(version) ? "Not fixed" : "pinned";
        }
    }

    /// <summary>
    /// Node name; treated as an undoable edit when out of focus is submitted.
    /// </summary>
    public string Name
    {
        get => _model.Name;
        set
        {
            if (_model.Name == value)
                return;
            _document.ApplyMutation(() => _model.Name = value, this);
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Node resource positioning; allowing temporary invalidation and unified verification when saving.
    /// </summary>
    public string? Path
    {
        get => _model.Resource?.ScopeKey ?? _model.Path;
        set
        {
            if (_model.Resource is not null || _model.Path == value)
                return;
            // After the path is modified, the check results of the old path are no longer valid, and the page needs to be rechecked.
            CurrentResourceVersion = null;
            ApprovedDeclaredVersion = null;
            CurrentDeclaredVersion = null;
            ResourceCheckError = null;
            _document.ApplyMutation(() => _model.Path = value, this);
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// After the resource path is changed, clear the check results of the old path and wait for the page to be rechecked.
    /// </summary>
    internal void ResetResourceCheck()
    {
        CurrentResourceVersion = null;
        ApprovedDeclaredVersion = null;
        CurrentDeclaredVersion = null;
        ResourceCheckError = null;
    }

    /// <summary>
    /// After the document is submitted to modify the configuration pop-up window at one time, the bindings of the name, path, execution times, and enabled status are refreshed.
    /// </summary>
    internal void NotifySettingsApplied()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Path));
        OnPropertyChanged(nameof(RepeatCount));
        OnPropertyChanged(nameof(RepeatBadgeText));
        OnPropertyChanged(nameof(HasRepeatBadge));
        NotifyEffectiveEnabledChangedRecursively();
    }

    /// <summary>
    /// The notification sidebar and command status are re-read after the resource version is updated.
    /// </summary>
    internal void NotifyResourceVersionChanged()
    {
        OnPropertyChanged(nameof(ResourceVersionText));
        OnPropertyChanged(nameof(CanUpdateResourceVersion));
        OnPropertyChanged(nameof(HasResourceUpdate));
        OnPropertyChanged(nameof(HasResourceNotice));
        OnPropertyChanged(nameof(ResourceUpdateText));
        OnPropertyChanged(nameof(ResourceUpdateToolTip));
    }

    /// <summary>
    /// The node itself is enabled; modifying the parent group will not overwrite the saved selections of the child nodes.
    /// </summary>
    public bool IsEnabled
    {
        get => _model.IsEnabled;
        set
        {
            if (_model.IsEnabled == value)
                return;
            _document.ApplyMutation(() => _model.IsEnabled = value, this);
            OnPropertyChanged();
            NotifyEffectiveEnabledChangedRecursively();
        }
    }

    /// <summary>
    /// The actual enabled status of all parent nodes is also considered.
    /// </summary>
    public bool IsEffectivelyEnabled => _model.IsEnabled && (_parent?.IsEffectivelyEnabled ?? true);

    /// <summary>
    /// Whether the node is paused due to parent shutdown, without changing its own selection.
    /// </summary>
    public bool IsDisabledByParent => _model.IsEnabled && !(_parent?.IsEffectivelyEnabled ?? true);

    /// <summary>
    /// Tree view expanded state; saved in the editor interface state, does not write plans, and does not enter undo or run snapshots.
    /// </summary>
    public bool IsExpanded
    {
        get => _document.IsNodeExpanded(Id);
        set
        {
            if (IsExpanded == value)
                return;
            _document.SetNodeExpanded(Id, value);
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Whether it is a plan root node that cannot be deleted or dragged.
    /// </summary>
    public bool IsRoot => _parent is null;

    /// <summary>
    /// Whether the current node is a visible group that allows configured execution times.
    /// </summary>
    public bool CanConfigureRepeat => _model.TaskType == "group" && !IsRoot;

    /// <summary>
    /// Group the number of times the subtask list is completely executed; one execution does not write redundant persistence fields.
    /// </summary>
    public int RepeatCount
    {
        get => _model.RepeatCount ?? 1;
        set
        {
            var constrainedValue = System.Math.Clamp(value, 1, PuloniaTaskValidator.MaxTreeNodes);
            int? storedValue = constrainedValue == 1 ? null : constrainedValue;
            if (_model.RepeatCount == storedValue)
                return;
            _document.ApplyMutation(() => _model.RepeatCount = storedValue, this);
            OnPropertyChanged();
            OnPropertyChanged(nameof(RepeatBadgeText));
            OnPropertyChanged(nameof(HasRepeatBadge));
        }
    }

    /// <summary>
    /// When the group is executed multiple times, the number of times mark displayed after the task tree name, such as "×3"; when the group is executed only once, it is empty.
    /// </summary>
    public string? RepeatBadgeText => CanConfigureRepeat && RepeatCount > 1 ? $"×{RepeatCount}" : null;

    /// <summary>
    /// Whether to display the group execution count mark.
    /// </summary>
    public bool HasRepeatBadge => RepeatBadgeText is not null;

    /// <summary>
    /// Whether it is a specific capability node.
    /// </summary>
    public bool IsLeaf => _model.TaskType != "group";

    /// <summary>
    /// Whether it is possible to receive new child nodes directly.
    /// </summary>
    public bool CanAcceptChildren => _model.TaskType == "group" && _model.Source is null;

    /// <summary>
    /// Whether the current node contains direct or indirect child nodes that can be enabled in batches.
    /// </summary>
    public bool HasChildren => Children.Count > 0;

    /// <summary>
    /// Create a node wrapper and recursively wrap existing child nodes.
    /// </summary>
    internal PuloniaTaskNodeViewModel(PuloniaTaskPlanDocumentViewModel document, PuloniaTask model,
        PuloniaTaskNodeViewModel? parent)
    {
        _document = document;
        _model = model;
        _parent = parent;
        foreach (var child in model.Children)
            Children.Add(new PuloniaTaskNodeViewModel(document, child, this));
    }

    /// <summary>
    /// Update the parent node, only called when moving and restoring the tree structure.
    /// </summary>
    internal void SetParent(PuloniaTaskNodeViewModel? parent)
    {
        _parent = parent;
        OnPropertyChanged(nameof(Parent));
        OnPropertyChanged(nameof(IsRoot));
        OnPropertyChanged(nameof(CanConfigureRepeat));
        OnPropertyChanged(nameof(RepeatBadgeText));
        OnPropertyChanged(nameof(HasRepeatBadge));
        NotifyEffectiveEnabledChangedRecursively();
    }

    /// <summary>
    /// Notifies the current node and all descendants to recalculate the enabled state after inheritance.
    /// </summary>
    internal void NotifyEffectiveEnabledChangedRecursively()
    {
        OnPropertyChanged(nameof(IsEnabled));
        OnPropertyChanged(nameof(IsEffectivelyEnabled));
        OnPropertyChanged(nameof(IsDisabledByParent));
        foreach (var child in Children)
            child.NotifyEffectiveEnabledChangedRecursively();
    }

    /// <summary>
    /// Notify the interface to recalculate whether the current node can still receive child nodes.
    /// </summary>
    internal void NotifyCanAcceptChildrenChanged()
    {
        OnPropertyChanged(nameof(CanAcceptChildren));
        OnPropertyChanged(nameof(HasChildren));
    }

    /// <summary>
    /// Refresh the node display and container capabilities determined by the source type after the reference source changes.
    /// </summary>
    internal void NotifySourceChanged()
    {
        // After the source type or directory positioning is changed, the version and reference count of the old source will no longer be displayed.
        CurrentResourceVersion = null;
        ApprovedDeclaredVersion = null;
        CurrentDeclaredVersion = null;
        ResourceCheckError = null;
        ReferencedResourceUpdateCount = 0;
        NotifyResourceVersionChanged();
        OnPropertyChanged(nameof(TypeDisplayName));
        OnPropertyChanged(nameof(TypeIcon));
        OnPropertyChanged(nameof(CanAcceptChildren));
    }

    /// <summary>
    /// The notification interface refreshes the root node name modified by the planned rename synchronization.
    /// </summary>
    internal void NotifyNameChanged()
    {
        OnPropertyChanged(nameof(Name));
    }

    /// <summary>
    /// Determine whether the specified node is located in the descendants of the current node, used to prevent drag loops.
    /// </summary>
    internal bool ContainsDescendant(PuloniaTaskNodeViewModel candidate)
    {
        for (var current = candidate.Parent; current is not null; current = current.Parent)
        {
            if (ReferenceEquals(current, this))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Copies the current subtree to the in-process clipboard.
    /// </summary>
    [RelayCommand]
    private void Copy() => _document.CopyNode(this);

    /// <summary>
    /// Delete the current node; the root node will not be deleted.
    /// </summary>
    [RelayCommand]
    private void Delete() => _document.RemoveNode(this);

    /// <summary>
    /// Makes the current node the parameter editor selection.
    /// </summary>
    [RelayCommand]
    private void Select() => _document.SelectedNode = this;

    /// <summary>
    /// Explicitly enables all descendants of the current group, independent of the parent group's own toggle.
    /// </summary>
    [RelayCommand]
    private void EnableAllChildren() => _document.EnableAllChildren(this);
}
