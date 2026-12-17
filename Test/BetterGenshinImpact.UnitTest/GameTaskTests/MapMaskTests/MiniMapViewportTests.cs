using System.Runtime.InteropServices;
using BetterGenshinImpact.GameTask.AutoPathing;
using BetterGenshinImpact.GameTask.Common.Map.Maps;
using BetterGenshinImpact.GameTask.Common.Map.Maps.Base;
using BetterGenshinImpact.GameTask.MapMask;
using BetterGenshinImpact.GameTask.Model.Area;
using OpenCvSharp;
using Xunit.Abstractions;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.MapMaskTests;

/// <summary>Return to the positioning and mask range of the real minimap to prevent the correct positioning of high-scale layer maps from being incorrectly scaled by the fixed viewport. </summary>
public sealed class MiniMapViewportTests(ITestOutputHelper output)
{
    /// <summary>Xinjijie City Scale=3: Independent terrain registration results in a center of approximately (24356.2, 4730.1) and a complete minimap width of approximately 235.5. </summary>
    [Theory]
    [InlineData("minimap-city")]
    [InlineData("minimap-city-4k")]
    public void Match_RealScreenshot_ProjectsNativeViewportAtSelectedLayerScale(string name)
    {
        using var color = MapMaskTestImages.Load(name);
        using var image = new GameCaptureRegion(color.Clone(), 0, 0).DeriveTo1080P();
        var navigation = new NavigationInstance();
        var map = (SceneBaseMapByTemplateMatch)MapManager.GetMap(MapTypes.Teyvat, "TemplateMatch");
        // Cold start and subsequent frames with existing positions all go through the production navigation entrance, without presetting candidate layers or known coordinates.
        for (var frame = 0; frame < 2; frame++)
        {
            var center = navigation.GetPositionStable(image, MapTypes.Teyvat.ToString(), "TemplateMatch", out var result);
            output.WriteLine($"{name} frame={frame}: center={center}, layer={map.PrevSuccessResult.Layer?.LayerId}, confidence={map.PrevSuccessResult.Confidence:F6}");
            Assert.InRange(center.X, 24351, 24361);
            Assert.InRange(center.Y, 4725, 4735);
            Assert.Equal("LayeredMap_29_-1", map.PrevSuccessResult.Layer?.LayerId);
            Assert.NotNull(result);
            Assert.Equal(3f, result.LayerScale);
            Assert.Equal(center, result.ImagePosition);
            var viewport = MapMaskTrigger.CreateMiniMapViewport(result, map);
            Assert.InRange(viewport.Width, 234, 237);
            Assert.Equal(viewport.Width, viewport.Height);
            Assert.Equal(center.X, viewport.X + viewport.Width / 2, 3);
            Assert.Equal(center.Y, viewport.Y + viewport.Height / 2, 3);
        }
    }

    /// <summary>The failed frame after success cannot use the previous layer ratio; the coordinates and meta-information must also be replaced when retrying the entire image. </summary>
    [Fact]
    public void Match_FailedFrame_DoesNotReturnPreviousLayerInfo()
    {
        using var color = MapMaskTestImages.Load("minimap-city");
        using var image = new GameCaptureRegion(color.Clone(), 0, 0).DeriveTo1080P();
        var navigation = new NavigationInstance();
        var center = navigation.GetPositionStable(image, "Teyvat", "TemplateMatch", out var successResult);
        Assert.NotEqual(default, center);
        Assert.NotNull(successResult);
        Assert.Equal(3f, successResult.LayerScale);

        // Noise frames with fixed seeds trigger local failures and full-graph retries, and the previous success status is still retained inside the matcher.
        using var unmatchedImage = new ImageRegion(new Mat(1080, 1920, MatType.CV_8UC3), 0, 0);
        var pixels = new byte[1080 * 1920 * 3];
        new Random(20261115).NextBytes(pixels);
        Marshal.Copy(pixels, 0, unmatchedImage.SrcMat.Data, pixels.Length);
        var failedPosition = navigation.GetPositionStable(unmatchedImage, "Teyvat", "TemplateMatch", out var failedResult);
        Assert.Equal(default, failedPosition);
        Assert.Null(failedResult);
    }
}
