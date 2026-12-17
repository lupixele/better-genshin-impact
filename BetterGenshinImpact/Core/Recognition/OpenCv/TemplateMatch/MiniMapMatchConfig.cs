namespace BetterGenshinImpact.Core.Recognition.OpenCv.TemplateMatch;

public static class MiniMapMatchConfig
{
    /// <summary>
    /// Original minimap size
    /// </summary>
    public const int OriginalSize = 156;

    /// <summary>
    /// Map size when coarse matching
    /// </summary>
    public const int RoughSize = 52;

    /// <summary>
    /// Map size for exact match
    /// </summary>
    public const int ExactSize = 260;

    public const int RoughZoom = 5;
    public const int ExactZoom = 1;
    public const int RoughSearchRadius = 50;
    public const int ExactSearchRadius = 20;
    public static readonly float[] ConfidenceThresholds = { 0.99f, 0.97f, 0.95f };
    
}