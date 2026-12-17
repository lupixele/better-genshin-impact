using CommunityToolkit.Mvvm.ComponentModel;
using System;

namespace BetterGenshinImpact.GameTask.SkillCd;

/// <summary>
/// Skill CD prompt configuration
/// </summary>
[Serializable]
public partial class SkillCdConfig : ObservableObject
{
    /// <summary>
    /// Whether to enable
    /// </summary>
    [ObservableProperty]
    private bool _enabled = false;

    /// <summary>
    /// Specific role CD modification configuration list
    /// </summary>
    [ObservableProperty]
    private System.Collections.Generic.List<SkillCdRule> _customCdList = new();

    /// <summary>
    /// Triggered when using combat skills (E key)
    /// </summary>
    [ObservableProperty]
    private bool _triggerOnSkillUse = false;

    /// <summary>
    /// Hide When Cooldown Is 0
    /// </summary>
    [ObservableProperty]
    private bool _hideWhenZero = false;
    
    /// <summary>
    /// Horizontal offset of the timer center relative to the avatar center (1080P pixels), drag and drop to adjust in mask editing mode, see <see cref="SkillCdOverlayLayout"/> for the range
    /// </summary>
    [ObservableProperty]
    private double _offsetX = SkillCdOverlayLayout.DefaultOffsetX;

    partial void OnOffsetXChanged(double value)
    {
        var clamped = SkillCdOverlayLayout.ClampOffsetX(value);
        if (!clamped.Equals(value))
        {
            OffsetX = clamped;
        }
    }

    /// <summary>
    /// Vertical offset of the timer center relative to the avatar center (1080P pixels), drag and adjust in mask editing mode
    /// </summary>
    [ObservableProperty]
    private double _offsetY = SkillCdOverlayLayout.DefaultOffsetY;

    partial void OnOffsetYChanged(double value)
    {
        var clamped = SkillCdOverlayLayout.ClampOffsetY(value);
        if (!clamped.Equals(value))
        {
            OffsetY = clamped;
        }
    }

    /// <summary>
    /// Timer scaling
    /// </summary>
    [ObservableProperty]
    private double _scale = 1.0;

    partial void OnScaleChanged(double value)
    {
        var clamped = SkillCdOverlayLayout.ClampScale(value);
        if (!clamped.Equals(value))
        {
            Scale = clamped;
        }
    }

    /// <summary>
    /// Timer position restored to default
    /// </summary>
    public void ResetLayout()
    {
        OffsetX = SkillCdOverlayLayout.DefaultOffsetX;
        OffsetY = SkillCdOverlayLayout.DefaultOffsetY;
    }
}

/// <summary>
/// Character CD modification rules
/// </summary>
public partial class SkillCdRule : ObservableObject
{
    [ObservableProperty]
    private string _roleName;

    [ObservableProperty]
    private string _cdValueText;

    [System.Text.Json.Serialization.JsonIgnore]
    [Newtonsoft.Json.JsonIgnore]
    public double? CdValue
    {
        get
        {
            if (string.IsNullOrWhiteSpace(CdValueText))
                return null;

            if (double.TryParse(
                    CdValueText,
                    System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var v))
            {
                return v;
            }

            return null;
        }
    }
}

