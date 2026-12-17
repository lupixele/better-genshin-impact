using BetterGenshinImpact.Core.Recognition.OpenCv;
using OpenCvSharp;

namespace BetterGenshinImpact.UnitTest.CoreTests.RecognitionTests;

public class RectClampTests
{
    [Theory]
    [InlineData(10, 10, 50, 50, 200, 200, 10, 10, 50, 50)]   // completely within range
    [InlineData(-10, 20, 100, 50, 200, 200, 0, 20, 90, 50)]   // Left out of bounds
    [InlineData(20, -15, 50, 100, 200, 200, 20, 0, 50, 85)]   // Above is out of bounds
    [InlineData(150, 10, 100, 50, 200, 200, 150, 10, 50, 50)] // Right out of bounds
    [InlineData(10, 150, 50, 100, 200, 200, 10, 150, 50, 50)] // Below is out of bounds
    [InlineData(-10, -20, 300, 400, 100, 100, 0, 0, 100, 100)] // Crossing the border on all sides
    [InlineData(-100, 10, 50, 50, 200, 200, 0, 10, 0, 50)]    // Completely outside (left), width 0
    [InlineData(0, 0, 10, 10, 0, 0, 0, 0, 0, 0)]              // Zero size image
    public void ClampTo_IntOverload_ReturnsExpected(
        int x, int y, int w, int h,
        int maxW, int maxH,
        int ex, int ey, int ew, int eh)
    {
        var rect = new Rect(x, y, w, h);
        var result = rect.ClampTo(maxW, maxH);
        Assert.Equal(new Rect(ex, ey, ew, eh), result);
    }

    [Fact]
    public void ClampTo_MatOverload_MatchesIntOverload()
    {
        var rect = new Rect(-10, -5, 100, 80);
        using var mat = new Mat(200, 200, MatType.CV_8UC3);

        var result = rect.ClampTo(mat);

        Assert.Equal(rect.ClampTo(mat.Cols, mat.Rows), result);
        Assert.Equal(new Rect(0, 0, 90, 75), result);
    }
}
