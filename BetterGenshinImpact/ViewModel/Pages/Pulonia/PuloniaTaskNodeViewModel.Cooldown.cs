using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>The route CD mark at the end of the task tree line: calculated by the editing session based on the completion record of the selected account and the current rules, not persisted, and does not participate in execution judgment. </summary>
public partial class PuloniaTaskNodeViewModel
{
    /// <summary> Mark text, such as "CD in progress · 5 hours left", "5/20 CD in progress", "CD not recognized"; not displayed when empty. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCooldownBadge))]
    private string? _cooldownBadgeText;

    /// <summary> Mark whether to use prompt color (refresh rules are not recognized); other marks use neutral colors. </summary>
    [ObservableProperty]
    private bool _isCooldownBadgeCaution;

    /// <summary>Hover description: rule, last success and next execution time, or summary of groups. </summary>
    [ObservableProperty]
    private string? _cooldownToolTip;

    /// <summary>Whether to display the route CD mark. </summary>
    public bool HasCooldownBadge => !string.IsNullOrEmpty(CooldownBadgeText);

    /// <summary>Update the route CD mark; the notification will not be triggered when the content remains unchanged. </summary>
    /// <param name="text"> Mark text; hidden when empty. </param>
    /// <param name="caution">Whether to use prompt color. </param>
    /// <param name="toolTip">Hover instructions. </param>
    internal void SetCooldownBadge(string? text, bool caution, string? toolTip)
    {
        CooldownBadgeText = text;
        IsCooldownBadgeCaution = caution;
        CooldownToolTip = toolTip;
    }
}
