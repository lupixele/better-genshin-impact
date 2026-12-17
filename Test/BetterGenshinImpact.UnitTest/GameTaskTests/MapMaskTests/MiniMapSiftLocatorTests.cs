using System.Diagnostics;
using System.Runtime.InteropServices;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.AutoPathing;
using BetterGenshinImpact.GameTask.Common.Map.Maps;
using BetterGenshinImpact.GameTask.Common.Map.Maps.Base;
using BetterGenshinImpact.GameTask.Common.Map.MiniMap;
using BetterGenshinImpact.GameTask.MapMask;
using BetterGenshinImpact.GameTask.Model.Area;
using OpenCvSharp;
using Xunit.Abstractions;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.MapMaskTests;

/// <summary>SIFT mode minimap positioning regression: area classification, hierarchical matching and failure handling. </summary>
public sealed class MiniMapSiftLocatorTests(ITestOutputHelper output)
{
    /// <summary>Hierarchical features and classification models have not been released with NuGet packages and will be skipped if missing. After the package is updated, these files will be copied to the output directory along with the main program. </summary>
    private bool HasResources()
    {
        string[] files =
        [
            @"Assets\Map\Teyvat\layers_sift\layers_sift.json",
            @"Assets\Model\Map\minimap_classify.onnx",
            @"Assets\Model\Map\minimap_routes.json"
        ];
        var missing = files.Where(file => !File.Exists(Global.Absolute(file))).ToList();
        missing.ForEach(file => output.WriteLine($"资源不存在，跳过：{file}"));
        return missing.Count == 0;
    }

    /// <summary>Xinjijie City can only be located by hierarchical matching. The ground truth is the same as the test for template matching: center about (24356.2, 4730.1), 3x field of view. </summary>
    [Theory]
    [InlineData("minimap-city")]
    [InlineData("minimap-city-4k")]
    public void Locate_CityScreenshot_MatchesLayerWithoutFullSearch(string name)
    {
        if (!HasResources())
        {
            return;
        }

        using var color = MapMaskTestImages.Load(name);
        using var image = new GameCaptureRegion(color.Clone(), 0, 0).DeriveTo1080P();
        var navigation = new NavigationInstance();
        var map = MapManager.GetMap(MapTypes.Teyvat, "SIFT");
        // The first frame goes to the area classification, and the subsequent frames go to the previous floor. Turn off full-graph matching and prove that the results come from classified partitions
        for (var frame = 0; frame < 3; frame++)
        {
            var watch = Stopwatch.StartNew();
            var center = navigation.GetPositionStable(image, "Teyvat", "SIFT", out var result, allowFullSearch: false);
            output.WriteLine($"{name} frame={frame}: {watch.ElapsedMilliseconds} ms, {result}");
            Assert.NotNull(result);
            Assert.InRange(center.X, 24351, 24361);
            Assert.InRange(center.Y, 4725, 4735);
            Assert.True(result.IsGroupLayer);
            Assert.Equal("29", result.LayerGroupId);
            Assert.Equal(MapTypes.Teyvat, result.MapType);
            Assert.InRange(MapMaskTrigger.CreateMiniMapViewport(result, map).Width, 232, 239);
        }
    }

    /// <summary>When only coordinates are provided and the floor is unknown, the adjacent blocks on the surface cannot be matched, and the layer covering the point should be used instead. </summary>
    [Fact]
    public void Locate_KnownPositionWithoutLayer_FindsCoveringLayer()
    {
        if (!HasResources())
        {
            return;
        }

        using var color = MapMaskTestImages.Load("minimap-city");
        using var image = new GameCaptureRegion(color.Clone(), 0, 0).DeriveTo1080P();
        var navigation = new NavigationInstance();
        navigation.SetPrevPosition(24320, 4760);
        var position = navigation.GetPosition(image, "Teyvat", "SIFT");
        Assert.InRange(position.X, 24351, 24361);
        Assert.InRange(position.Y, 4725, 4735);
    }

    /// <summary>If the previous point belongs to another map, it cannot be used and should be repositioned, otherwise it will be matched near the wrong location. </summary>
    [Fact]
    public void Locate_AfterMapChanged_DiscardsPreviousPosition()
    {
        if (!HasResources())
        {
            return;
        }

        using var color = MapMaskTestImages.Load("minimap-city");
        using var image = new GameCaptureRegion(color.Clone(), 0, 0).DeriveTo1080P();
        var navigation = new NavigationInstance();
        Assert.NotEqual(default, navigation.GetPositionStable(image, "Teyvat", "SIFT"));
        // During the cache time, the coordinates of Teyvat cannot be returned as the coordinates of the ancient holy mountain, and New Jije City cannot match the ancient holy mountain.
        Assert.Equal(default, navigation.GetPositionStableByCache(image, "AncientSacredMountain", "SIFT", 60000));
    }

    /// <summary>The noise map cannot generate coordinates, and the failed frame after success cannot use the previous result. </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Locate_NoiseFrame_ReturnsNull(bool allowFullSearch)
    {
        if (!HasResources())
        {
            return;
        }

        using var color = MapMaskTestImages.Load("minimap-city");
        using var image = new GameCaptureRegion(color.Clone(), 0, 0).DeriveTo1080P();
        var navigation = new NavigationInstance();
        navigation.GetPositionStable(image, "Teyvat", "SIFT", out var successResult, allowFullSearch: false);
        Assert.NotNull(successResult);

        using var noise = new ImageRegion(new Mat(1080, 1920, MatType.CV_8UC3), 0, 0);
        var pixels = new byte[1080 * 1920 * 3];
        new Random(20261216).NextBytes(pixels);
        Marshal.Copy(pixels, 0, noise.SrcMat.Data, pixels.Length);
        var watch = Stopwatch.StartNew();
        var position = navigation.GetPositionStable(noise, "Teyvat", "SIFT", out var result, allowFullSearch);
        output.WriteLine($"allowFullSearch={allowFullSearch}: {watch.ElapsedMilliseconds} ms");
        Assert.Equal(default, position);
        Assert.Null(result);
    }

    /// <summary>The surface view cropped from the base map can be positioned without layered identification. An untiled map covering the outside of Teyvat. </summary>
    [Fact]
    public void Locate_IndependentMapView_MatchesBaseMap()
    {
        if (!HasResources())
        {
            return;
        }

        // 1x field of view: 1 pixel of the minimap corresponds to 260 / 156 1024-level background image pixels
        const int size = 353;
        using var baseMap = new Mat(Global.Absolute(@"Assets\Map\AncientSacredMountain\AncientSacredMountain_0_1024.png"), ImreadModes.Color);
        using var view = new Mat(baseMap, new Rect(2048 - size / 2, 2048 - size / 2, size, size));
        using var miniMap = view.Resize(new Size(212, 212), interpolation: InterpolationFlags.Area);
        var map = (SceneBaseMap)MapManager.GetMap(MapTypes.AncientSacredMountain, "SIFT");
        var result = map.LocateMiniMap(miniMap, null);
        output.WriteLine($"{result}");
        Assert.NotNull(result);
        Assert.InRange(result.ImagePosition.X, 2043, 2053);
        Assert.InRange(result.ImagePosition.Y, 2043, 2053);
        Assert.InRange(result.LayerScale!.Value, 0.95f, 1.05f);
        Assert.False(result.IsGroupLayer);
        Assert.Equal("AncientSacredMountain_0", result.LayerId);
    }

    /// <summary>The classification model is matched with mapping, and each floor used in mapping has loadable features. </summary>
    [Fact]
    public void Resources_ModelRoutesAndLayers_AreConsistent()
    {
        if (!HasResources())
        {
            return;
        }

        // Shared is null when the category names are inconsistent.
        var classifier = MiniMapRegionClassifier.Shared;
        Assert.NotNull(classifier);
        using var blank = new Mat(212, 212, MatType.CV_8UC3, Scalar.Black);
        var layerCount = 0;
        foreach (var mapType in Enum.GetValues<MapTypes>())
        {
            var map = (SceneBaseMap)MapManager.GetMap(mapType, "SIFT");
            foreach (var key in classifier.Classify(blank, mapType, int.MaxValue).SelectMany(region => region.GroupLayers))
            {
                var layer = Assert.Single(map.GroupLayers, layer => layer.LayerGroupId == key.LayerGroupId && layer.Floor == key.Floor);
                Assert.True(layer.EnsureFeatureLoaded());
                layerCount++;
            }
        }

        output.WriteLine($"分层楼层数：{layerCount}");
        Assert.Equal(334, layerCount);
    }
}
