using System.Linq;
using BetterGenshinImpact.Pulonia.Services;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>Shared setting marks on the task tree and one-stop list: the number of coverage and attached plans of this node. </summary>
public partial class PuloniaTaskNodeViewModel
{
    /// <summary>The number of shared setting items covered by this node itself. </summary>
    public int SharedSettingCount => _model.Settings.Count;

    /// <summary>Whether this node has its own shared settings override. </summary>
    public bool HasSharedSettings => _model.Settings.Count > 0;

    /// <summary>Whether the setting plan of this node is down. </summary>
    public bool HasProfile => _model.ProfileId is not null;

    /// <summary>The linked plan no longer exists; the run preparation will refuse to submit. </summary>
    public bool IsProfileMissing => _model.ProfileId is { } id && _document.FindProfile(id) is null;

    /// <summary>Proposal label text; prompt when missing. </summary>
    public string ProfileLabel => _model.ProfileId is not { } id
        ? string.Empty
        : _document.FindProfile(id)?.Name ?? "Missing solution";

    /// <summary>
    /// The plan text on the plan card (taken from the plan root node): the name of the attached plan, a prompt for a missing plan or an unused plan.
    /// </summary>
    public string ProfileDisplayText => _model.ProfileId is not { } id
        ? "No setup scheme used"
        : _document.FindProfile(id) is { } profile ? "plan:" + profile.Name : "⚠ The setting plan no longer exists";

    /// <summary>Whether to display any sharing setting flags. </summary>
    public bool HasSharedSettingsBadge => HasSharedSettings || HasProfile;

    /// <summary>
    /// Whether this node provides shared settings entry: Group, plan root and reference are always provided; leaves are only provided when they have the ability to use shared settings.
    /// </summary>
    public bool UsesSharedSettings => !IsLeaf || _document.GetSharedSettingUsage(this).Keys is { Count: > 0 };

    /// <summary>Shared setting summary: The number of linked plans and items modified by this node; non-leaf supplementary downward propagation instructions. </summary>
    public string SharedSettingsSummary
    {
        get
        {
            var parts = new System.Collections.Generic.List<string>();
            if (_model.ProfileId is { } id)
                parts.Add(_document.FindProfile(id) is { } profile ? $"Plan「{profile.Name}」" : "⚠ The setting plan no longer exists");
            parts.Add(_model.Settings.Count == 0 ? "This node has not been modified, and all settings from the upper layer are used." : $"This node has modified {_model.Settings.Count} items");
            return string.Join(" · ", parts) + (IsLeaf ? "" : ";Modifications will be propagated to all following tasks");
        }
    }

    /// <summary>Hover description: The setting name and value covered by the scheme and this node. </summary>
    public string SharedSettingsToolTip
    {
        get
        {
            var lines = new System.Collections.Generic.List<string>();
            if (_model.ProfileId is { } id)
                lines.Add(_document.FindProfile(id) is { } profile
                    ? $"Setting scheme: {profile.Name} ({profile.Settings.Count} item)"
                    : $"Setting scheme {id} no longer exists, please select again before running.");
            if (_model.Settings.Count > 0)
            {
                lines.Add($"This node covers {_model.Settings.Count} shared settings:");
                lines.AddRange(_model.Settings.Properties().Take(12).Select(property =>
                    "· " + (PuloniaSettingCatalog.TryGet(property.Name, out var definition) ? definition.DisplayName : property.Name)
                         + "：" + PuloniaSharedSettingText.Format(property.Name, property.Value)));
                if (_model.Settings.Count > 12)
                    lines.Add($"…and {_model.Settings.Count - 12} items");
            }
            return string.Join("\n", lines);
        }
    }

    /// <summary>Refresh mark after sharing settings or scheme changes. </summary>
    internal void NotifySharedSettingsChanged()
    {
        OnPropertyChanged(nameof(SharedSettingCount));
        OnPropertyChanged(nameof(HasSharedSettings));
        OnPropertyChanged(nameof(HasProfile));
        OnPropertyChanged(nameof(IsProfileMissing));
        OnPropertyChanged(nameof(ProfileLabel));
        OnPropertyChanged(nameof(ProfileDisplayText));
        OnPropertyChanged(nameof(HasSharedSettingsBadge));
        OnPropertyChanged(nameof(SharedSettingsToolTip));
        OnPropertyChanged(nameof(SharedSettingsSummary));
    }
}
