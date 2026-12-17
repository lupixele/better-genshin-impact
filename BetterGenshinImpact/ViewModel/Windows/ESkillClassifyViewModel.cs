using BetterGenshinImpact.GameTask.AutoFight.Model;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Windows;

/// <summary>
/// A snapshot of the results of E-skill classification recognition (pure data, does not rely on View)
/// The coordinates are all physical pixels (drawing domain) of the capture area, and the conversion from 1080p recognition domain to capture pixel domain is completed by the writer (Avatar).
/// Consumers can draw directly without any need for coordinate domain conversion.
/// </summary>
public class ESkillClassifyResult
{
    /// <summary>Recognized skill status</summary>
    public SkillCdState State { get; init; }

    /// <summary>The number segment ("01"/"02"...) output by the classifier, it is null</summary> when the confidence level is insufficient or the role does not match.
    public string? Code { get; init; }

    /// <summary>The Chinese name of the character to which the recognition result belongs. It is used for coloring by character elements on the display side. It may be null</summary>
    public string? AvatarName { get; init; }

    /// <summary>E Skill classification cropping box (capture pixel coordinates), which can be drawn for alignment detection </summary>
    public System.Windows.Rect ClassifyRect { get; init; }

    /// <summary>The drawing anchor point of the status text (above the classification box, capturing pixel coordinates) </summary>
    public System.Windows.Point TextPosition { get; init; }
}

/// <summary>
/// Data source for displaying E skill recognition results: AutoFight recognition process writes the latest classification results in the background thread.
/// Modules that need to be displayed (such as AutoComboRunTask) subscribe to INPC changes and are drawn by DrawContent (data and display are decoupled, GameTask does not directly rely on View)
/// </summary>
public partial class ESkillClassifyViewModel : ObservableObject
{
    /// <summary>Globally unique instance: data is written by the AutoFight recognition process, and the mask window is read-only </summary>
    public static ESkillClassifyViewModel Instance { get; } = new();

    /// <summary>The latest E skill classification result, null means no content (remove text on the display side) </summary>
    [ObservableProperty]
    private ESkillClassifyResult? _result;
}
