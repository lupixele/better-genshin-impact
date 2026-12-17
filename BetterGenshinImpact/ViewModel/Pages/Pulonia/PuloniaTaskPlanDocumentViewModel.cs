using System;
using BetterGenshinImpact.Core.Script.Repositories;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>
/// Represents a scheduled in-memory editing session that centrally manages tree wrapping, undo, parameter previews, and save checkpoints.
/// </summary>
public partial class PuloniaTaskPlanDocumentViewModel : ObservableObject
{
    /// <summary>
    /// The maximum number of structural change snapshots retained in a single editing session.
    /// </summary>
    private const int MaxUndoCount = 30;

    /// <summary>
    /// In-process clipboard used for cross-schedule copying.
    /// </summary>
    private readonly PuloniaTaskClipboardService _clipboard;

    /// <summary>
    /// A read-only copy of the currently available settings, refreshed uniformly by the editing session.
    /// </summary>
    private IReadOnlyList<PuloniaSettingsProfile> _profiles;

    /// <summary>Executor capability definition for default parameter preview consistent with runtime. </summary>
    private IReadOnlyList<PuloniaTaskDefinition> _definitions = [];

    /// <summary>
    /// The current editable persistence plan model.
    /// </summary>
    private PuloniaTaskPlan _plan;

    /// <summary>
    /// The most recent pre-change snapshot, with the last item undone first.
    /// </summary>
    private readonly List<string> _undoSnapshots = [];

    /// <summary>
    /// The ID of the most recent mergeable edit; consecutive edits with the same ID (such as entering the same setting verbatim) retain only one undo snapshot.
    /// </summary>
    private string? _lastUndoMergeKey;

    /// <summary>
    /// A snapshot of the content after the last successful read or save; new plan is null.
    /// </summary>
    private string? _savedSnapshot;

    /// <summary>
    /// Collapsed node ID; belongs to the editor interface state and does not write plans, enter undo, or run snapshots.
    /// </summary>
    private readonly HashSet<string> _collapsedNodeIds = new(StringComparer.Ordinal);

    /// <summary>The number of resources to be updated in the current plan (including plan references), updated by the page check results, and the prompt status is not persisted. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResourceUpdates), nameof(ResourceUpdateSummary))]
    private int _resourceUpdateCount;

    /// <summary>The number of resource reading errors in the current plan (including plan references) to avoid identifying missing resources as new versions. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResourceUpdates), nameof(ResourceUpdateSummary))]
    private int _resourceErrorCount;

    /// <summary>Whether the plan card has resources that can be updated; if other resource checks fail, the available items will not be hidden. </summary>
    public bool HasResourceUpdates => ResourceUpdateCount > 0;

    /// <summary> Resource check summary and batch update button description of the plan card. </summary>
    public string ResourceUpdateSummary => ResourceUpdateCount > 0 && ResourceErrorCount > 0
        ? $"Updated {ResourceUpdateCount} resources for this plan; {ResourceErrorCount} additional checks failed"
        : ResourceUpdateCount > 0 ? $"Update {ResourceUpdateCount} task resources for this plan"
        : ResourceErrorCount > 0 ? $"{ResourceErrorCount} resource check failed, please view details"
        : "The task resource is already the current version of the local warehouse";

    /// <summary>Enumerate nodes in stable tree order for resource checking and card batch confirmation. </summary>
    public IEnumerable<PuloniaTaskNodeViewModel> EnumerateNodes() => Flatten(RootNode);

    /// <summary>
    /// Update all designated resources in this plan with one undoable edit.
    /// No automatic rollback when saving fails: the new reference remains in the draft and a LastSaveError is displayed, and the user can undo this update or try saving again later.
    /// </summary>
    public void ApplyConfirmedResourceVersions(IReadOnlyDictionary<string, string> versions,
        IReadOnlyDictionary<string, ScriptResourceReference?>? references = null)
    {
        // When the node is deleted, the path or source is changed (the check results will be cleared), the entire batch will be rejected and the same plan will not be partially updated.
        var nodes = EnumerateNodes().Where(node => versions.ContainsKey(node.Id)).ToArray();
        if (nodes.Length != versions.Count || nodes.Any(node => !node.CanUpdateResourceVersion
            || node.ResourceCheckError is not null || node.CurrentResourceVersion != versions[node.Id]))
            throw new InvalidOperationException("The resource check result has changed, please check again and confirm.");
        if (nodes.Length == 0)
            return;
        // The model will be updated together after all verifications pass, and task parameters, switches, directory references and original execution history will be retained.
        ApplyMutation(() =>
        {
            foreach (var node in nodes)
            {
                if (node.Model.Source?.Kind == "directory")
                {
                    node.Model.Source.Version = versions[node.Id];
                    if (references?.TryGetValue(node.Id, out var reference) == true) node.Model.Source.Resource = reference;
                }
                else
                {
                    node.Model.ResourceVersion = versions[node.Id];
                    if (references?.TryGetValue(node.Id, out var reference) == true) node.Model.Resource = reference;
                }
            }
        }, SelectedNode);
        foreach (var node in nodes)
            node.NotifyResourceVersionChanged();
    }

    /// <summary>
    /// The currently selected node in the tree.
    /// </summary>
    [ObservableProperty]
    private PuloniaTaskNodeViewModel? _selectedNode;

    /// <summary>
    /// Whether the current plan contains changes that have not been successfully saved.
    /// </summary>
    [ObservableProperty]
    private bool _isDirty;

    /// <summary>
    /// Information about the latest save failure; cleared after successful save.
    /// </summary>
    [ObservableProperty]
    private string? _lastSaveError;

    /// <summary>
    /// The internal root node of the plan; the interface only displays its child nodes, and the blank area command uses this node as the insertion target.
    /// </summary>
    public PuloniaTaskNodeViewModel RootNode { get; private set; } = null!;

    /// <summary>
    /// Notify page refresh cross-document command status when document content, selection, or save state changes.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Notification page schedule auto-save when scheduled persistent content changes; pure selection changes will not trigger.
    /// </summary>
    public event EventHandler? ContentChanged;

    /// <summary>
    /// After the node is expanded or collapsed, the editing session is notified to save the interface state; the plan content is not changed.
    /// </summary>
    internal event EventHandler? ViewStateChanged;

    /// <summary>
    /// After the settings plan list is refreshed, the opened settings window will be notified to re-read the plan options and valid values.
    /// </summary>
    internal event EventHandler? ProfilesChanged;

    /// <summary>Currently available settings (sorted by name). </summary>
    internal IReadOnlyList<PuloniaSettingsProfile> Profiles => _profiles;

    /// <summary>
    /// This plan has an independent save gate to ensure that revisions of the same plan are always written in order; they are not released after deletion, and queued saves are exited through <see cref="IsDeleted"/>.
    /// </summary>
    internal SemaphoreSlim SaveGate { get; } = new(1, 1);

    /// <summary>
    /// The current editing model is only used by the saving service.
    /// </summary>
    internal PuloniaTaskPlan Plan => _plan;

    /// <summary>Planned menu ownership; does not participate in execution tree construction or running strategies. </summary>
    public PuloniaTaskPlanPurpose Purpose => _plan.Purpose;

    /// <summary>
    /// The plan was deleted successfully; asynchronous edit operations that have not yet ended cannot write it back to disk.
    /// </summary>
    internal bool IsDeleted { get; set; }

    /// <summary>
    /// Plan Stability ID.
    /// </summary>
    public string Id => _plan.Id;

    /// <summary>
    /// Current file revision number.
    /// </summary>
    public long Revision => _plan.Revision;

    /// <summary>
    /// Plan name; a revocation record is formed when out-of-focus submission is made.
    /// </summary>
    public string Name
    {
        get => _plan.Name;
        set
        {
            if (_plan.Name == value)
                return;
            var previousName = _plan.Name;
            var renameRoot = _plan.RootTask.Name == previousName;
            ApplyMutation(() =>
            {
                _plan.Name = value;
                // The default root node follows the plan name; after the user individually changes the root node name, it is no longer forced to be overwritten.
                if (renameRoot)
                    _plan.RootTask.Name = value;
            }, SelectedNode);
            OnPropertyChanged();
            if (renameRoot)
                RootNode.NotifyNameChanged();
        }
    }

    /// <summary>
    /// Plan description; a revocation record is formed when out-of-focus submission is made.
    /// </summary>
    public string? Description
    {
        get => _plan.Description;
        set
        {
            if (_plan.Description == value)
                return;
            ApplyMutation(() => _plan.Description = value, SelectedNode);
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Whether the last structure or configuration edit can currently be undone.
    /// </summary>
    public bool CanUndo => _undoSnapshots.Count > 0;

    /// <summary>
    /// Creates a loaded or new plan editing session.
    /// </summary>
    /// <param name="plan">Planning model. </param>
    /// <param name="profiles">Available setup options. </param>
    /// <param name="clipboard">Cross-plan clipboard. </param>
    /// <param name="isNew">Whether it is a new plan that has not been saved yet. </param>
    /// <param name="collapsedNodeIds">Collapsed nodes recorded by the editor; expand all when empty. </param>
    public PuloniaTaskPlanDocumentViewModel(PuloniaTaskPlan plan, IReadOnlyList<PuloniaSettingsProfile> profiles,
        PuloniaTaskClipboardService clipboard, bool isNew, IEnumerable<string>? collapsedNodeIds = null)
    {
        _plan = plan;
        _profiles = profiles;
        _clipboard = clipboard;
        _savedSnapshot = isNew ? null : SerializeForHistory(plan);
        if (collapsedNodeIds is not null)
            _collapsedNodeIds.UnionWith(collapsedNodeIds);
        RebuildTree(plan.RootTask.Id);
        IsDirty = isNew;
    }

    /// <summary>
    /// Specifies whether the node is expanded in the task tree; unrecorded nodes are expanded by default.
    /// </summary>
    /// <param name="nodeId">Node ID. </param>
    internal bool IsNodeExpanded(string nodeId) => !_collapsedNodeIds.Contains(nodeId);

    /// <summary>
    /// Record node expansion or collapse; only change the interface status, do not mark the plan as modified.
    /// </summary>
    /// <param name="nodeId">Node ID. </param>
    /// <param name="isExpanded"> Whether to expand. </param>
    internal void SetNodeExpanded(string nodeId, bool isExpanded)
    {
        var changed = isExpanded ? _collapsedNodeIds.Remove(nodeId) : _collapsedNodeIds.Add(nodeId);
        if (changed)
            ViewStateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Get the ID of the collapsed node that still exists in the current tree; old records of deleted nodes are discarded.
    /// </summary>
    internal IReadOnlyCollection<string> GetCollapsedNodeIds()
        => EnumerateNodes().Select(node => node.Id).Where(_collapsedNodeIds.Contains).Distinct(StringComparer.Ordinal).ToArray();

    /// <summary>
    /// Take a snapshot and perform an atomic memory edit before making a change.
    /// </summary>
    /// <param name="mutation">The edit to be performed. </param>
    /// <param name="selection">The selected node after editing; retain the current selection when empty. </param>
    /// <param name="undoMergeKey">The identifier that can be merged and edited; if it is the same as the last edit, no new undo snapshot will be added. If it is empty, it means independent editing. </param>
    internal void ApplyMutation(Action mutation, PuloniaTaskNodeViewModel? selection, string? undoMergeKey = null)
    {
        ArgumentNullException.ThrowIfNull(mutation);
        if (undoMergeKey is null || undoMergeKey != _lastUndoMergeKey || _undoSnapshots.Count == 0)
            RecordUndoSnapshot();
        _lastUndoMergeKey = undoMergeKey;
        mutation();
        LastSaveError = null;
        UpdateDirtyState();
        if (selection is not null)
            SelectedNode = selection;
        RefreshConfigurationSummaries();
        Changed?.Invoke(this, EventArgs.Empty);
        ContentChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Insert a subtree into the target parent node and treat it as an undoable edit.
    /// </summary>
    internal PuloniaTaskNodeViewModel InsertNode(PuloniaTask task, PuloniaTaskNodeViewModel parent, int index)
    {
        var wrapper = new PuloniaTaskNodeViewModel(this, task, parent);
        var targetIndex = Math.Clamp(index, 0, parent.Children.Count);
        ApplyMutation(() =>
        {
            parent.Model.Children.Insert(targetIndex, task);
            parent.Children.Insert(targetIndex, wrapper);
            parent.NotifyCanAcceptChildrenChanged();
        }, wrapper);
        return wrapper;
    }

    /// <summary>
    /// Move existing nodes, keep the node ID and all parameters unchanged, and prohibit the formation of tree loops.
    /// </summary>
    /// <param name="node">The node being moved. </param>
    /// <param name="targetParent">Target parent node. </param>
    /// <param name="targetIndex">The insertion position in the target parent node (index before move). </param>
    /// <param name="undoMergeKey">Undo the merged logo; subsequent edits with the same logo (such as retaining the settings before the move) are combined with this move to be canceled in one step. </param>
    /// <returns>Whether the movement actually occurred. </returns>
    internal bool MoveNode(PuloniaTaskNodeViewModel node, PuloniaTaskNodeViewModel targetParent, int targetIndex,
        string? undoMergeKey = null)
    {
        var sourceParent = node.Parent;
        if (sourceParent is null || ReferenceEquals(node, targetParent) || node.ContainsDescendant(targetParent))
            return false;
        if (!targetParent.CanAcceptChildren && !ReferenceEquals(sourceParent, targetParent))
            return false;

        var sourceIndex = sourceParent.Children.IndexOf(node);
        if (sourceIndex < 0)
            return false;
        var adjustedIndex = Math.Clamp(targetIndex, 0, targetParent.Children.Count);
        if (ReferenceEquals(sourceParent, targetParent) && sourceIndex < adjustedIndex)
            adjustedIndex--;
        if (ReferenceEquals(sourceParent, targetParent) && sourceIndex == adjustedIndex)
            return false;

        ApplyMutation(() =>
        {
            sourceParent.Children.RemoveAt(sourceIndex);
            sourceParent.Model.Children.RemoveAt(sourceIndex);
            adjustedIndex = Math.Clamp(adjustedIndex, 0, targetParent.Children.Count);
            targetParent.Children.Insert(adjustedIndex, node);
            targetParent.Model.Children.Insert(adjustedIndex, node.Model);
            node.SetParent(targetParent);
            sourceParent.NotifyCanAcceptChildrenChanged();
            targetParent.NotifyCanAcceptChildrenChanged();
        }, node, undoMergeKey);
        return true;
    }

    /// <summary>
    /// When a non-root node is deleted, the complete plan before deletion can be restored through undo.
    /// </summary>
    internal void RemoveNode(PuloniaTaskNodeViewModel node)
    {
        var parent = node.Parent;
        if (parent is null)
            return;
        var index = parent.Children.IndexOf(node);
        if (index < 0)
            return;
        ApplyMutation(() =>
        {
            parent.Children.RemoveAt(index);
            parent.Model.Children.RemoveAt(index);
            parent.NotifyCanAcceptChildrenChanged();
        }, parent);
    }

    /// <summary>
    /// Saves the subtree, the valid parameters of each leaf at the time of copying, and the valid shared settings of the subtree's outer layer to the cross-plan clipboard.
    /// </summary>
    internal void CopyNode(PuloniaTaskNodeViewModel node)
    {
        _clipboard.Set(Name, node.Model, CaptureEffectiveLeafParameters(node), CaptureOuterSettings(node.Parent));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Explicitly enable all descendants of the specified node, and do not write the temporary shutdown status of the parent group to the children.
    /// </summary>
    internal void EnableAllChildren(PuloniaTaskNodeViewModel node)
    {
        if (!node.Children.SelectMany(Flatten).Any(item => !item.IsEnabled))
            return;
        ApplyMutation(() =>
        {
            foreach (var child in node.Children.SelectMany(Flatten))
                child.Model.IsEnabled = true;
            node.NotifyEffectiveEnabledChangedRecursively();
        }, node);
    }

    /// <summary>
    /// Collect the valid parameters at the time of copying the leaf nodes in the specified subtree.
    /// </summary>
    internal IReadOnlyDictionary<string, JObject> CaptureEffectiveLeafParameters(PuloniaTaskNodeViewModel subtree)
    {
        var result = new Dictionary<string, JObject>(StringComparer.Ordinal);
        foreach (var node in Flatten(subtree))
        {
            if (node.IsLeaf)
                result[node.Id] = ResolveEffectiveParameters(node.Model, GetAncestorModels(node.Parent), out _);
        }
        return result;
    }

    /// <summary>
    /// Compare the effective parameters of each leaf after the copy position is changed to determine whether it is necessary to prompt for inheritance differences.
    /// </summary>
    internal bool HasPasteInheritanceDifference(PuloniaTask sourceSubtree, PuloniaTask pastedSubtree,
        IReadOnlyDictionary<string, JObject> sourceEffectiveParameters, PuloniaTaskNodeViewModel targetParent)
    {
        var outerAncestors = GetAncestorModels(targetParent);
        return HasDifference(sourceSubtree, pastedSubtree, outerAncestors);

        bool HasDifference(PuloniaTask source, PuloniaTask pasted, IReadOnlyList<PuloniaTask> ancestors)
        {
            if (IsLeaf(pasted))
            {
                var targetEffective = ResolveEffectiveParameters(pasted, ancestors, out _);
                return !sourceEffectiveParameters.TryGetValue(source.Id, out var sourceEffective)
                       || !JToken.DeepEquals(sourceEffective, targetEffective);
            }

            var nestedAncestors = ancestors.Concat([pasted]).ToArray();
            for (var i = 0; i < Math.Min(source.Children.Count, pasted.Children.Count); i++)
            {
                if (HasDifference(source.Children[i], pasted.Children[i], nestedAncestors))
                    return true;
            }
            return source.Children.Count != pasted.Children.Count;
        }
    }

    /// <summary>
    /// Preserve the effective settings at the time of copying: the settings inside the subtree are copied with the node, and you only need to make the effective settings outside the subtree consistent with the time of copying.
    /// Write the setting items that are different from the outer layer of the copy source to the root node of the pasted subtree; the items set by the root node itself or its scheme are originally provided internally and are not written.
    /// The leaf root node only writes the setting items used by its capabilities.
    /// </summary>
    /// <param name="pastedSubtree">The subtree to be inserted (new ID copy). </param>
    /// <param name="sourceOuterSettings">Copy the valid sharing settings for the outer layer of the source subtree. </param>
    /// <param name="targetParent">The parent node of the pasted location. </param>
    internal void PreserveCopiedSettings(PuloniaTask pastedSubtree, JObject sourceOuterSettings, PuloniaTaskNodeViewModel targetParent)
    {
        var targetOuter = CaptureOuterSettings(targetParent);
        var profile = pastedSubtree.ProfileId is { } profileId ? FindProfile(profileId) : null;
        var allowed = IsLeaf(pastedSubtree) ? GetDefinition(pastedSubtree)?.SettingBindings.Keys.ToHashSet(StringComparer.Ordinal) : null;
        foreach (var (key, sourceValue) in sourceOuterSettings)
        {
            if (sourceValue is null || JToken.DeepEquals(sourceValue, targetOuter[key])
                || pastedSubtree.Settings.ContainsKey(key) || profile?.Settings.ContainsKey(key) == true
                || allowed is not null && !allowed.Contains(key))
                continue;
            pastedSubtree.Settings[key] = sourceValue.DeepClone();
        }
    }

    /// <summary>
    /// Accepts disk revisions returned by autosave and retains new edits and existing undo history made during the save.
    /// </summary>
    internal void AcceptAutoSaved(PuloniaTaskPlan savedPlan)
    {
        // Only the current model's revision number is advanced; new edits made while waiting cannot be overwritten with an earlier saved copy.
        _plan.Revision = savedPlan.Revision;
        _savedSnapshot = SerializeForHistory(savedPlan);
        LastSaveError = null;
        UpdateDirtyState();
        OnPropertyChanged(nameof(Revision));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Replaces the current draft with the on-disk version; only called by reload operations explicitly confirmed by the user.
    /// </summary>
    internal void ReplaceFromDisk(PuloniaTaskPlan plan)
    {
        _plan = plan;
        _savedSnapshot = SerializeForHistory(plan);
        _undoSnapshots.Clear();
        _lastUndoMergeKey = null;
        LastSaveError = null;
        RebuildTree(plan.RootTask.Id);
        UpdateDirtyState();
        OnPropertyChanged(nameof(Revision));
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Description));
        UndoCommand.NotifyCanExecuteChanged();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Updates available settings schemes and instantly refreshes tree markers, summaries, and open settings windows.
    /// </summary>
    internal void SetProfiles(IReadOnlyList<PuloniaSettingsProfile> profiles)
    {
        _profiles = profiles;
        RefreshConfigurationSummaries();
        foreach (var node in EnumerateNodes())
            node.NotifySharedSettingsChanged();
        ProfilesChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Update capability definitions and refresh effective settings. Default values ​​are not written to the persistent draft. </summary>
    internal void SetDefinitions(IReadOnlyList<PuloniaTaskDefinition> definitions)
    {
        _definitions = definitions;
        RefreshConfigurationSummaries();
    }

    /// <summary>Select capabilities by resource first, general type second, and share the same search rules with running builds. </summary>
    private PuloniaTaskDefinition? GetDefinition(PuloniaTask task) => PuloniaParameterResolver.FindDefinition(_definitions, task);

    /// <summary>
    /// Sets saving failure information without discarding the current memory draft.
    /// </summary>
    internal void SetSaveError(string message)
    {
        LastSaveError = message;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Restore the snapshot before the latest change. Undo only affects the configuration draft.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo()
    {
        if (_undoSnapshots.Count == 0)
            return;
        var selectedId = SelectedNode?.Id;
        var snapshot = _undoSnapshots[^1];
        _undoSnapshots.RemoveAt(_undoSnapshots.Count - 1);
        // The next edit after an undo must re-record the snapshot and cannot be merged into the already undone edit.
        _lastUndoMergeKey = null;
        var currentRevision = _plan.Revision;
        _plan = DeserializeHistory(snapshot);
        // Undo restores the content rather than the disk version; the latest revision is used to avoid automatic saves being mistakenly overwritten by older versions.
        _plan.Revision = currentRevision;
        LastSaveError = null;
        RebuildTree(selectedId);
        UpdateDirtyState();
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(Revision));
        UndoCommand.NotifyCanExecuteChanged();
        Changed?.Invoke(this, EventArgs.Empty);
        ContentChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// When the tree selected item changes, the page refresh command status is notified; the editor status such as advanced settings is calculated on demand by the open window.
    /// </summary>
    partial void OnSelectedNodeChanged(PuloniaTaskNodeViewModel? value)
    {
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Rebuild the tree wrapper and try to restore the original selected nodes.
    /// </summary>
    private void RebuildTree(string? selectedId)
    {
        RootNode = new PuloniaTaskNodeViewModel(this, _plan.RootTask, null);
        OnPropertyChanged(nameof(RootNode));
        SelectedNode = Flatten(RootNode).FirstOrDefault(node => node.Id == selectedId) ?? RootNode;
    }

    /// <summary>
    /// Add pre-change snapshots when the history stack is not repeated, and limit session memory usage.
    /// </summary>
    private void RecordUndoSnapshot()
    {
        var snapshot = SerializeForHistory(_plan);
        if (_undoSnapshots.Count == 0 || _undoSnapshots[^1] != snapshot)
            _undoSnapshots.Add(snapshot);
        if (_undoSnapshots.Count > MaxUndoCount)
            _undoSnapshots.RemoveAt(0);
        UndoCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Update dirty state based on current content and saved checkpoints.
    /// </summary>
    private void UpdateDirtyState()
    {
        IsDirty = _savedSnapshot is null || SerializeForHistory(_plan) != _savedSnapshot;
    }


    /// <summary>
    /// Calculate the effective parameters of leaf nodes and the final source of each top-level field (interface display text).
    /// </summary>
    private JObject ResolveEffectiveParameters(PuloniaTask task, IReadOnlyList<PuloniaTask> ancestors,
        out Dictionary<string, string> sources)
    {
        var resolution = ResolveParameters(task, ancestors);
        sources = resolution.Sources.ToDictionary(item => item.Key, item => item.Value switch
        {
            PuloniaParameterLayer.Default => "Capability default value",
            PuloniaParameterLayer.Settings => "Sharing settings",
            PuloniaParameterLayer.Node => "This task",
            _ => "This call covers"
        }, StringComparer.Ordinal);
        return resolution.Parameters;
    }

    /// <summary>
    /// Shared with run preparation <see cref="PuloniaParameterResolver"/> Parses valid parameters; skips this layer without throwing an exception when the plan is missing.
    /// Cued by the missing list in the results. The editing interface does not know the call coverage of this run, and this layer does not participate in the preview.
    /// </summary>
    /// <param name="task">The specific task to preview. </param>
    /// <param name="ancestors">Model chain from root to parent node. </param>
    private PuloniaParameterResolution ResolveParameters(PuloniaTask task, IReadOnlyList<PuloniaTask> ancestors)
        => PuloniaParameterResolver.Resolve(task, GetDefinition(task), CreateChain([.. ancestors, task]));

    /// <summary>
    /// Convert the outside-in node model into a settings chain and associate the currently loaded scheme by ID; schemes not found in the preview are considered missing.
    /// </summary>
    private IReadOnlyList<PuloniaSettingLevel> CreateChain(IEnumerable<PuloniaTask> models)
        => models.Select(model => new PuloniaSettingLevel(model, model.Id,
            model.ProfileId is { } profileId ? FindProfile(profileId) : null)).ToArray();

    /// <summary>Find loaded setup plans by ID. </summary>
    internal PuloniaSettingsProfile? FindProfile(string profileId)
        => _profiles.FirstOrDefault(profile => profile.Id == profileId);

    /// <summary>
    /// Get the valid shared settings below a location (without any subtree internal settings): set item ID to value.
    /// </summary>
    /// <param name="parent">The nearest node in the outer layer; only the directory default value when empty. </param>
    internal JObject CaptureOuterSettings(PuloniaTaskNodeViewModel? parent)
    {
        var resolution = PuloniaParameterResolver.ResolveSettings(CreateChain(GetAncestorModels(parent)));
        return new JObject(resolution.Values.Select(item => new JProperty(item.Key, item.Value)));
    }

    /// <summary>
    /// Gets the model chain from the root node to the specified parent node.
    /// </summary>
    private static IReadOnlyList<PuloniaTask> GetAncestorModels(PuloniaTaskNodeViewModel? parent)
    {
        var ancestors = new List<PuloniaTask>();
        for (var current = parent; current is not null; current = current.Parent)
            ancestors.Add(current.Model);
        ancestors.Reverse();
        return ancestors;
    }

    /// <summary>
    /// Determine whether the model node is a specific capability node.
    /// </summary>
    private static bool IsLeaf(PuloniaTask task) => task.TaskType != "group";

    /// <summary>
    /// Depth-first enumeration of a node and all of its descendants.
    /// </summary>
    private static IEnumerable<PuloniaTaskNodeViewModel> Flatten(PuloniaTaskNodeViewModel node)
    {
        yield return node;
        foreach (var child in node.Children)
        foreach (var descendant in Flatten(child))
            yield return descendant;
    }

    /// <summary>
    /// Serialized editing history; the history allows temporarily invalid drafts, and strict verification is still carried out when officially saved.
    /// </summary>
    private static string SerializeForHistory(PuloniaTaskPlan plan)
        => JsonConvert.SerializeObject(plan, Formatting.None);

    /// <summary>
    /// Restoring plans from edit history does not bypass subsequent formal save verification.
    /// </summary>
    private static PuloniaTaskPlan DeserializeHistory(string json)
        => JsonConvert.DeserializeObject<PuloniaTaskPlan>(json, new JsonSerializerSettings
        {
            DateParseHandling = DateParseHandling.None,
            MissingMemberHandling = MissingMemberHandling.Error,
            MaxDepth = 256
        }) ?? throw new JsonSerializationException("Undo snapshot is empty.");
}
