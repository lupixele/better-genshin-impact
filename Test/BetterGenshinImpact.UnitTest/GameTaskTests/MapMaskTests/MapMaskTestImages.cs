using OpenCvSharp;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.MapMaskTests;

/// <summary>Load the desensitized screenshot copied with the test. Missing samples must fail and cannot be silently regarded as a test success. </summary>
internal static class MapMaskTestImages
{
    /// <summary>Read the specified lossless WebP real screenshot. </summary>
    public static Mat Load(string name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "TestData", "MapMask", name + ".webp");
        Assert.True(File.Exists(path),
            $"缺少地图测试样本：{path}。请在仓库根目录执行 git submodule update --init -- Test/BetterGenshinImpact.UnitTest/Assets，然后重新编译测试项目。");
        var image = new Mat(path, ImreadModes.Color);
        Assert.False(image.Empty());
        return image;
    }
}
