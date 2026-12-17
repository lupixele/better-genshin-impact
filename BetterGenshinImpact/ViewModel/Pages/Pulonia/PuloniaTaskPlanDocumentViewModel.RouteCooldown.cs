using System;
using System.IO;
using System.Linq;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.ViewModel.Windows.Pulonia;
using CommunityToolkit.Mvvm.ComponentModel;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>
/// Route CD summary for map tracking routes enabled in a subtree; directory references are not expanded and only routes still on CD in the completion record are counted.
/// </summary>
/// <param name="Total">The number of known routes (excluding files in directory references). </param>
/// <param name="Skipped">The number of routes that will be skipped due to CD this time (in CD or completed at one time). </param>
/// <param name="Unmatched">The number of routes not recognized by the refresh rule. </param>
/// <param name="EarliestNext">The earliest next execution time of the skipped route. </param>
/// <param name="HasDirectory"> contains directory references and the total is therefore incomplete. </param>
internal sealed record PuloniaCooldownSummary(int Total, int Skipped, int Unmatched, DateTimeOffset? EarliestNext, bool HasDirectory)
{
    /// <summary>Empty summary. </summary>
    public static PuloniaCooldownSummary Empty { get; } = new(0, 0, 0, null, false);

    /// <summary>Merge the summary of two subtrees. </summary>
    public static PuloniaCooldownSummary operator +(PuloniaCooldownSummary left, PuloniaCooldownSummary right)
        => new(left.Total + right.Total, left.Skipped + right.Skipped, left.Unmatched + right.Unmatched,
            left.EarliestNext is null ? right.EarliestNext
            : right.EarliestNext is null ? left.EarliestNext
            : left.EarliestNext < right.EarliestNext ? left.EarliestNext : right.EarliestNext,
            left.HasDirectory || right.HasDirectory);
}

/// <summary>
/// The position of a directory reference in the completion record: the route identity prefix and whether it contains subdirectories, and the set of valid route CD settings.
/// </summary>
/// The public prefix of the route identity under the <param name="RoutePrefix"> directory, ending with <c>/</c>. </param>
/// <param name="Recursive"> Whether to include files in subdirectories. </param>
/// <param name="Setting">Route CD settings in effect at directory reference group. </param>
internal sealed record PuloniaCooldownDirectory(string RoutePrefix, bool Recursive, JToken? Setting);

/// <summary>
/// Route CD is a shared setting of object values: draft reading and overall coverage reuse document undo and auto-save boundaries, the form window is opened by the settings page;
/// The leaf rules and directory reference locations required for task tree marking are also provided here. The same Resolve is used for rule parsing and run preparation.
/// </summary>
public partial class PuloniaTaskPlanDocumentViewModel
{
    /// <summary>Route CD summary at the top of the task tab, such as "Route CD: 3 out of 8 CDs not recognized"; empty when no map tracking route is planned. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCooldownSummary))]
    private string? _cooldownSummaryText;

    /// <summary>Hover description for summary. </summary>
    [ObservableProperty]
    private string? _cooldownSummaryToolTip;

    /// <summary>Whether to display the route CD summary. </summary>
    public bool HasCooldownSummary => !string.IsNullOrEmpty(CooldownSummaryText);

    /// <summary>A summary of the entire plan written by the editing session. </summary>
    /// <param name="text">Summary text; hidden when empty. </param>
    /// <param name="toolTip">Hover instructions. </param>
    internal void SetCooldownSummary(string? text, string? toolTip)
    {
        CooldownSummaryText = text;
        CooldownSummaryToolTip = toolTip;
    }

    /// <summary> Create an independent draft from the valid sharing settings at the node; the catalog reference group preview only interprets the rules of the group, and the normal grouping comes with the identification distribution of subordinate routes. </summary>
    internal PuloniaRouteCooldownViewModel CreateRouteCooldownDraft(PuloniaTaskNodeViewModel node)
    {
        var resolution = ResolveNodeSettings(node);
        var key = PuloniaSettingCatalog.RouteCooldownKey;
        var draft = new PuloniaRouteCooldownViewModel();
        draft.Load(resolution.Values[key], DescribeSettingSource(resolution.Sources[key], node));
        var isDirectory = node.Model.Source?.Kind == "directory";
        draft.SetResource(ResolveCooldownPath(node.Model, isDirectory),
            node.Model.Resource ?? node.Model.Source?.Resource, isDirectory);
        if (isDirectory)
            draft.SetDistribution("Directory references are expanded by fixed versions before running, and each file is identified separately by its own directory.");
        else if (!node.IsLeaf)
            draft.SetDistribution(DescribeCooldownDistribution(node));
        return draft;
    }

    /// Valid route CD setting value at node <summary>. </summary>
    internal JToken? GetEffectiveCooldownSetting(PuloniaTaskNodeViewModel node)
        => ResolveNodeSettings(node).Values.TryGetValue(PuloniaSettingCatalog.RouteCooldownKey, out var value) ? value : null;

    /// <summary>
    /// Map tracking leaves follow the rules of the currently valid settings; if it is not map tracking, the path contains variables, or the setting is invalid, it will be empty and no mark will be displayed on the interface.
    /// </summary>
    internal PuloniaRouteRefreshRule? ResolveCooldownRule(PuloniaTaskNodeViewModel node)
    {
        if (node.Model.TaskType != "pathing" || node.Model.Source is not null)
            return null;
        if (node.Model.Resource is null && ResolveCooldownPath(node.Model, false) is null)
            return null;
        try
        {
            return PuloniaRouteCooldown.Resolve(ResolveCooldownPath(node.Model, false), node.Model.Resource,
                new JObject { [PuloniaRouteCooldown.ParameterName] = GetEffectiveCooldownSetting(node)?.DeepClone() });
        }
        catch (Exception ex) when (ex is PuloniaTaskValidationException or ArgumentException or IOException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>The position of the map tracking directory reference in the completion record; empty if it is not a map tracking directory reference or the path cannot be resolved. </summary>
    internal PuloniaCooldownDirectory? GetCooldownDirectory(PuloniaTaskNodeViewModel node)
    {
        if (node.Model.Source is not { Kind: "directory", TaskType: "pathing" } source)
            return null;
        string identity;
        if (source.Resource is { } resource)
            identity = PuloniaRouteCooldown.GetFileIdentity(null, resource);
        else if (ResolveCooldownPath(node.Model, true) is { } path)
            identity = PuloniaRouteCooldown.GetFileIdentity(path, null);
        else
            return null;
        return new PuloniaCooldownDirectory(identity.TrimEnd('/') + "/",
            source.Recursive, GetEffectiveCooldownSetting(node));
    }

    /// <summary>
    /// The local path is parsed into an absolute path according to the rules of run preparation: the leaf is relative to the capability resource directory, and the directory refers to the relative program directory; when path variables are included, it is unpredictable and returns empty.
    /// </summary>
    private string? ResolveCooldownPath(PuloniaTask task, bool isDirectory)
    {
        var path = isDirectory ? task.Source?.Path : task.Path;
        if (string.IsNullOrWhiteSpace(path) || path.Contains('{') || path.Contains('}'))
            return null;
        try
        {
            var baseDirectory = isDirectory ? null : GetDefinition(task)?.ResourceBaseDirectory;
            return Path.GetFullPath(path, Path.GetFullPath(baseDirectory ?? AppContext.BaseDirectory));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>The map tracking routes enabled under the general group are distributed according to the recognition results, and up to 6 categories are listed. </summary>
    private string DescribeCooldownDistribution(PuloniaTaskNodeViewModel group)
    {
        var rules = Flatten(group).Where(item => !ReferenceEquals(item, group) && item.IsEffectivelyEnabled)
            .Select(ResolveCooldownRule).OfType<PuloniaRouteRefreshRule>().ToArray();
        if (rules.Length == 0)
            return "There are no map tracking routes added directly under this grouping; routes in catalog references and plan references are identified separately.";
        var groups = rules.GroupBy(rule => rule.MaterialName ?? "Not recognized")
            .OrderByDescending(item => item.Count()).ToArray();
        var text = string.Join("、", groups.Take(6).Select(item => $"{item.Key} {item.Count()}"));
        return $"subordinate{rules.Length}routes:{text}{(groups.Length > 6 ? "wait" : "")}。";
    }
}
