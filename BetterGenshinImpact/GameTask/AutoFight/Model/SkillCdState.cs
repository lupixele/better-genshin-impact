namespace BetterGenshinImpact.GameTask.AutoFight.Model;

/// <summary>
/// E elemental combat skill cooldown status
/// </summary>
public enum SkillCdState
{
    /// <summary>Ready: Never used, or the cooling record has expired / the conservative estimate window has passed </summary>
    Ready,
    /// <summary>Cooling: OCR to a valid CD after the last use and has not expired, or the manual configuration CD has not been completed </summary>
    Cooldown,
    /// <summary>Unknown: From the OCR perspective, it means that the cooling record has expired (used but not read to the CD); from the comprehensive perspective, it means that it is within the window of a conservative estimate based on the complete CD </summary>
    Unknown
}
