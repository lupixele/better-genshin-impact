using System.Globalization;
using BetterGenshinImpact.GameTask.I18n;
using BetterGenshinImpact.GameTask.Common.Resin;
using BetterGenshinImpact.GameTask.Model.Area;
using Microsoft.Extensions.Logging.Abstractions;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.ResinTests;

/// <summary>Only construct the OCR area to verify the matching of the winning row, without clicking or initializing the game running environment. </summary>
public sealed class ResinRewardPromptTests
{
    /// <summary>Other resins can still be used when replenishing the original display; the split name and consumption can still be identified by row. </summary>
    [Fact]
    public void Offered_ExcludesReplenishRowAndKeepsOtherKinds()
    {
        Region[] rows = [Text(100, 100, "浓缩"), Text(160, 100, "树脂"), Text(800, 100, "使用"),
            Text(100, 200, "原粹树脂20"), Text(800, 200, "补充"),
            Text(100, 300, "须臾树脂"), Text(800, 300, "使用"),
            Text(100, 400, "脆弱树脂"), Text(800, 400, "使用")];
        var offered = ResinRewardPrompt.DetectOffered(rows, 500, new CultureInfo("zh-Hans"), GameText);
        Assert.Equal(new[] { ResinKind.Condensed, ResinKind.Transient, ResinKind.Fragile }, ResinKinds.InOrder.Where(offered.Contains));
        Assert.True(ResinRewardPrompt.HasShortageHint(rows, new CultureInfo("zh-Hans"), GameText));
    }

    /// <summary>The button must be on the right and intersect with the name row. Other rows or text on the left cannot be used as available buttons. </summary>
    [Fact]
    public void Offered_RequiresRightHandButtonOnSameRow()
    {
        Region[] rows = [Text(100, 100, "原粹树脂40"), Text(800, 200, "使用"), Text(200, 100, "使用")];
        Assert.Empty(ResinRewardPrompt.DetectOffered(rows, 500, CultureInfo.InvariantCulture, GameText));
        Assert.False(ResinRewardPrompt.IsHeightOverlap(rows[0], rows[1]));
        Assert.True(ResinRewardPrompt.IsHeightOverlap(rows[0], rows[2]));
    }

    /// <summary> Match names and buttons using the corresponding game text by game language; en-US searches by parent region en. </summary>
    [Fact]
    public void Offered_UsesGameTextForTranslatedNamesAndButtons()
    {
        Region[] rows = [Text(100, 100, "Original Resin 40"), Text(800, 100, "Use")];
        Assert.Equal(new[] { ResinKind.Original }, ResinRewardPrompt.DetectOffered(rows, 500, new CultureInfo("en-US"), GameText));
    }

    /// <summary>The original point identification and default value maintain the old logic, and the actual number of non-original points is accounted for by the selector. </summary>
    [Theory]
    [InlineData("原粹树脂20", ResinKind.Original, 20)]
    [InlineData("原粹树脂40", ResinKind.Original, 40)]
    [InlineData("原粹树脂 200/200", ResinKind.Original, 20)]
    [InlineData("浓缩树脂", ResinKind.Condensed, 0)]
    public void OriginalSpent_ReadsCostOrFallsBack(string text, ResinKind kind, int expected)
        => Assert.Equal(expected, ResinRewardPrompt.GetResinNum(Text(0, 0, text), kind, NullLogger.Instance, "测试"));

    /// <summary>Create an OCR area separate from the screenshot tree. </summary>
    private static Region Text(int x, int y, string text) => new(x, y, 80, 20) { Text = text };

    /// <summary>Use the game text table in the test output directory and do not rely on service containers and configurations. </summary>
    private static readonly GameTextService GameText = new(Path.Combine(AppContext.BaseDirectory, "GameTask", "I18n"));
}
