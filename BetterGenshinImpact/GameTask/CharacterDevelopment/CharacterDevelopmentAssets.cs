using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.GameTask.Model.Assets;

namespace BetterGenshinImpact.GameTask.CharacterDevelopment;

/// <summary>
/// Provide template recognition objects for character development tasks based on screenshot resolution.
/// </summary>
/// <remarks>The menu and filter templates are only matched in the lower left area of ​​the screen to avoid accidental hits caused by character drawings and text. </remarks>
internal sealed class CharacterDevelopmentAssets
{
    private const string TaskName = "CharacterDevelopment";
    private static readonly CaptureAssetsCache<CharacterDevelopmentAssets> Cache = new(static size => new CharacterDevelopmentAssets(size));

    public RecognitionObject MenuRo { get; }
    public RecognitionObject FilterRo { get; }

    private CharacterDevelopmentAssets(CaptureSize captureSize)
    {
        MenuRo = RecognitionAssets.Get(TaskName, "Menu", captureSize.Width, captureSize.Height);
        FilterRo = RecognitionAssets.Get(TaskName, "Filter", captureSize.Width, captureSize.Height);
    }

    public static CharacterDevelopmentAssets Get(int captureWidth, int captureHeight)
    {
        return Cache.Get(captureWidth, captureHeight);
    }
}
