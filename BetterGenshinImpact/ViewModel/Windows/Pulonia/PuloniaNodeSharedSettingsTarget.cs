using System;
using System.Collections.Generic;
using System.Linq;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.ViewModel.Pages.Pulonia;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.Windows.Pulonia;

/// <summary>
/// Taking the task tree node as the editing object: display the setting chain inheritance, modify the shared settings written to the node itself, and cancel and automatically save the document.
/// </summary>
public sealed class PuloniaNodeSharedSettingsTarget : PuloniaSharedSettingsTarget
{
    /// <summary>Node ID; undoing will rebuild the tree package and retrieve the current package by ID. </summary>
    private readonly string _nodeId;

    /// The document to which the <summary> node belongs. </summary>
    public PuloniaTaskPlanDocumentViewModel Document { get; }

    /// <summary>Current node wrapper. </summary>
    public PuloniaTaskNodeViewModel Node { get; private set; }

    /// The <summary> node is still in the document. </summary>
    private bool _isAvailable = true;

    /// <summary>Create an editing object with the specified node and subscribe to document content and plan changes. </summary>
    public PuloniaNodeSharedSettingsTarget(PuloniaTaskNodeViewModel node)
    {
        Node = node;
        _nodeId = node.Id;
        Document = node.Document;
        Document.ContentChanged += OnDocumentChanged;
        Document.ProfilesChanged += OnDocumentChanged;
    }

    /// <inheritdoc />
    public override string Title => "Sharing settings ·" + (Document.IsPlanRoot(Node) ? $"Plan「{Document.Name}」"
        : Node.IsLeaf ? $"Mission「{Node.Name}」"
        : Node.Model.Source?.Kind == "plan" ? $"Quote「{Node.Name}」"
        : $"Group「{Node.Name}」");

    /// <inheritdoc />
    public override string Description => Document.IsPlanRoot(Node)
        ? "Plan-level settings will be propagated to all tasks in this plan; modified items on groups and tasks take precedence."
        : Node.IsLeaf
            ? "Only takes effect for this task; unmodified items inherit the upper-level settings."
            : Node.Model.Source?.Kind == "plan"
                ? "The settings here replace the plan-level settings of the referenced plan; settings on groups and tasks within the referenced plan still take precedence."
                : "The settings here will be passed to all tasks under this group; items modified on subgroups and tasks take precedence.";

    /// <inheritdoc />
    public override bool ShowsInheritance => true;

    /// <inheritdoc />
    public override bool SupportsProfile => true;

    /// <inheritdoc />
    public override bool IsAvailable => _isAvailable;

    /// <inheritdoc />
    public override IReadOnlySet<string>? AllowedKeys => Node.IsLeaf
        ? Document.GetSharedSettingUsage(Node).Keys ?? new HashSet<string>(StringComparer.Ordinal)
        : null;

    /// <inheritdoc />
    public override IReadOnlyDictionary<string, string>? CategoryUsage
    {
        get
        {
            if (Node.IsLeaf)
                return null;
            var usage = Document.GetSharedSettingUsage(Node);
            return usage.CategoryCounts.ToDictionary(item => item.Key, item =>
            {
                var total = item.Value.Values.Sum();
                var detail = string.Join("、", item.Value.OrderByDescending(pair => pair.Value)
                    .Select(pair => $"{pair.Key} {pair.Value}"));
                return $"Impacts {total} tasks ({detail})";
            }, StringComparer.Ordinal);
        }
    }

    /// <inheritdoc />
    public override JObject OwnSettings => Node.Model.Settings;

    /// <summary>The ID of the solution currently attached to the node. </summary>
    public string? ProfileId => Node.Model.ProfileId;

    /// <inheritdoc />
    public override IReadOnlyDictionary<string, PuloniaSharedSettingEffectiveValue> GetEffective()
    {
        var resolution = Document.ResolveNodeSettings(Node);
        return resolution.Values.ToDictionary(item => item.Key, item =>
        {
            var source = resolution.Sources[item.Key];
            return new PuloniaSharedSettingEffectiveValue(item.Value, Document.DescribeSettingSource(source, Node), ToKind(source));
        }, StringComparer.Ordinal);
    }

    /// <summary>Classify the setting chain source as the source type of the interface: the modification of this node itself is marked separately, and the modification of other nodes is regarded as inherited. </summary>
    private PuloniaSharedSettingSourceKind ToKind(PuloniaSettingSource source) => source.Kind switch
    {
        PuloniaSettingSourceKind.Default => PuloniaSharedSettingSourceKind.Default,
        PuloniaSettingSourceKind.Profile => PuloniaSharedSettingSourceKind.Profile,
        _ => source.Level?.Node.Id == Node.Id ? PuloniaSharedSettingSourceKind.Own : PuloniaSharedSettingSourceKind.Inherited
    };

    /// <inheritdoc />
    public override IReadOnlyDictionary<string, JToken> GetInherited()
        => Document.ResolveInheritedSettings(Node).Values;

    /// <inheritdoc />
    public override string GetHistoryText(string key)
        => string.Join("\n", Document.GetSettingHistory(Node, key).Select(entry =>
            (entry.IsEffective ? "▶ " : "　 ") + entry.Location + "：" + PuloniaSharedSettingText.Format(key, entry.Value)));

    /// <inheritdoc />
    public override void Set(string key, JToken value) => Document.SetSetting(Node, key, value);

    /// <inheritdoc />
    public override void Reset(string key) => Document.ResetSetting(Node, key);

    /// <inheritdoc />
    public override void ResetAll() => Document.ResetAllSettings(Node);

    /// <summary>Removes overrides with the same inherited value and returns the number removed. </summary>
    public int RemoveRedundant() => Document.RemoveRedundantSettings(Node);

    /// <summary> is the node selection plan; empty means not to use it. </summary>
    public void SelectProfile(string? profileId) => Document.SelectProfile(Node, profileId);

    /// <summary>Retrieve the node package by ID after the document is changed; the node becomes unavailable when it is deleted. </summary>
    private void OnDocumentChanged(object? sender, EventArgs e)
    {
        if (!Document.EnumerateNodes().Contains(Node))
        {
            if (Document.EnumerateNodes().FirstOrDefault(item => item.Id == _nodeId) is { } current)
                Node = current;
            else
                _isAvailable = false;
        }
        RaiseChanged();
    }

    /// <inheritdoc />
    public override void Dispose()
    {
        Document.ContentChanged -= OnDocumentChanged;
        Document.ProfilesChanged -= OnDocumentChanged;
    }
}
