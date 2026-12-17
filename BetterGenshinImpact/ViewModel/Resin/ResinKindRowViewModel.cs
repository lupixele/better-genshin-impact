using BetterGenshinImpact.GameTask.Common.Resin;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Resin;

/// <summary>Fix a row of resin in the order of use; hidden switches and times are retained separately. </summary>
public partial class ResinKindRowViewModel : ObservableObject
{
    /// <summary>Resin corresponding to our bank. </summary>
    public ResinKind Kind { get; }
    /// <summary>Full name of resin. </summary>
    public string DisplayName => ResinUsageText.DisplayName(Kind);
    /// <summary>Whether it is allowed to be used this time. </summary>
    [ObservableProperty] private bool _isAllowed;
    /// <summary>The designated number of times to receive prizes by resin. </summary>
    [ObservableProperty] private int _count;
    /// <summary> Line description or reason for unavailability. </summary>
    [ObservableProperty] private string _description = string.Empty;
    /// <summary>Whether the current control allows editing. </summary>
    [ObservableProperty] private bool _isEditable;
    /// <summary>Whether to display the switch. </summary>
    [ObservableProperty] private bool _showToggle;
    /// <summary> Whether to display the times box. </summary>
    [ObservableProperty] private bool _showCount;
    /// <summary>Read screen name, switch with switch or times box. </summary>
    [ObservableProperty] private string _automationName = string.Empty;

    /// <summary> Create a row from the current settings, initialize the fields directly, and do not send edit events. </summary>
    public ResinKindRowViewModel(ResinKind kind, bool isAllowed, int count)
    {
        Kind = kind;
        _isAllowed = isAllowed;
        _count = count;
    }

    /// <summary>Only updates the display status and does not modify the switch and times to avoid losing value when switching modes. </summary>
    internal void UpdatePresentation(ResinUsageMode mode, ResinUsageCapability capability)
    {
        ShowCount = mode == ResinUsageMode.PerType;
        ShowToggle = !ShowCount;
        IsEditable = capability.IsSupported(Kind) && (ShowCount || capability.LockedKind != Kind);
        Description = ResinUsageText.KindDescription(Kind, mode, capability);
        AutomationName = DisplayName + (ShowCount ? "Number of times receiving prizes" : "Use switch");
    }
}
