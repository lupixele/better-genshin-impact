using BetterGenshinImpact.GameTask.Model;
using BetterGenshinImpact.GameTask.Runtime;
using Vanara.PInvoke;

namespace BetterGenshinImpact.UnitTest.GameTaskTests;

/// <summary>
/// Verify that the resolution derived data can be synchronized in place when the game screen area changes
/// </summary>
public class SystemInfoTests
{
    /// <summary>
    /// Switching from 1920x1200 to 1920x1080 should refresh all resolution derived data while retaining the DPI snapshot when bound
    /// </summary>
    [Fact]
    public void CaptureAreaRect_WhenResolutionChanges_ShouldRefreshDerivedData()
    {
        var systemInfo = new SystemInfo(CreateViewport(1920, 1200, 1.25f));

        systemInfo.CaptureAreaRect = new RECT(100, 200, 2020, 1280);

        Assert.Equal(100, systemInfo.CaptureAreaRect.X);
        Assert.Equal(200, systemInfo.CaptureAreaRect.Y);
        Assert.Equal(1920, systemInfo.CaptureAreaRect.Width);
        Assert.Equal(1080, systemInfo.CaptureAreaRect.Height);
        Assert.Equal(1920, systemInfo.GameScreenSize.Width);
        Assert.Equal(1080, systemInfo.GameScreenSize.Height);
        Assert.Equal(1d, systemInfo.ScaleTo1080PRatio, 10);
        Assert.Equal(1d, systemInfo.ZoomOutMax1080PRatio, 10);
        Assert.Equal(1d, systemInfo.AssetScale, 10);
        Assert.Equal(100, systemInfo.ScaleMax1080PCaptureRect.X);
        Assert.Equal(200, systemInfo.ScaleMax1080PCaptureRect.Y);
        Assert.Equal(1920, systemInfo.ScaleMax1080PCaptureRect.Width);
        Assert.Equal(1080, systemInfo.ScaleMax1080PCaptureRect.Height);
        Assert.Equal(1.25f, systemInfo.DpiScale);
    }

    /// <summary>
    /// After updating to different resolutions, the existing material scaling and proportional normalization algorithms should be used.
    /// </summary>
    /// <param name="width">Updated capture width</param>
    /// <param name="height">Updated capture height</param>
    /// <param name="expectedScaleTo1080P">Expected scaling to 1080P ratio</param>
    /// <param name="expectedAssetScale">Expected material scaling ratio</param>
    /// <param name="expectedNormalizedWidth">Expected normalized width</param>
    /// <param name="expectedNormalizedHeight">Expected normalized height</param>
    [Theory]
    [InlineData(1280, 720, 2d / 3d, 2d / 3d, 1280, 720)]
    [InlineData(2560, 1600, 4d / 3d, 1d, 1920, 1200)]
    public void CaptureAreaRect_WhenSizeChanges_ShouldKeepExistingScaleRules(
        int width,
        int height,
        double expectedScaleTo1080P,
        double expectedAssetScale,
        int expectedNormalizedWidth,
        int expectedNormalizedHeight)
    {
        var systemInfo = new SystemInfo(CreateViewport(1920, 1080));

        systemInfo.CaptureAreaRect = new RECT(0, 0, width, height);

        Assert.Equal(expectedScaleTo1080P, systemInfo.ScaleTo1080PRatio, 10);
        Assert.Equal(expectedAssetScale, systemInfo.AssetScale, 10);
        Assert.Equal(expectedAssetScale, systemInfo.ZoomOutMax1080PRatio, 10);
        Assert.Equal(expectedNormalizedWidth, systemInfo.ScaleMax1080PCaptureRect.Width);
        Assert.Equal(expectedNormalizedHeight, systemInfo.ScaleMax1080PCaptureRect.Height);
    }

    /// <summary>
    /// Create a game screen area for testing according to the specified width and height
    /// </summary>
    /// <param name="width">Screen width</param>
    /// <param name="height">Screen height</param>
    /// <param name="dpiScale"> DPI scaling when bound </param>
    /// <returns>Testing game screen area</returns>
    private static GameViewport CreateViewport(int width, int height, float dpiScale = 1f)
    {
        return new GameViewport(new RECT(0, 0, width, height), dpiScale);
    }
}
