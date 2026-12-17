using System;
using System.IO;
using BetterGenshinImpact.Core.Plugins.Hosting;
using BetterGenshinImpact.Core.Recognition.Ncnn;
using BetterGenshinImpact.Core.Recognition.ONNX;
using Xunit;

namespace BetterGenshinImpact.UnitTest.CoreTests.RecognitionTests;

/// <summary>
///     Verification of ncnn model resource plug-in (id=ncnn_models):
///     1) The typed zip can be recognized as a compatible plug-in by the main program plug-in host (empty shell entry dll solution);
///     2) The category extraction and plug-in priority/fallback path parsing of NcnnModelPaths are correct.
///     When the plug-in package is not in the warehouse, the relevant use cases are skipped and regular tests are not blocked.
/// </summary>
[Collection("Sequential")]
public class NcnnModelPluginTests
{
    /// <summary>The plug-in package has a fixed output position in the workspace; it will be skipped if there is no CI/other machine. </summary>
    /// <remarks>Trace up 7 levels from the test bin directory (…/better-genshin-impact/Test/…/bin/x64/Debug/net10.0…) to the workspace root. </remarks>
    private static string PluginZip =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "..",
            "bettergi-plugins", "artifacts", "ncnn_models-1.0.0.zip"));

    [Fact]
    public void NcnnModelZip_IsRecognizedAsCompatiblePlugin()
    {
        var zip = PluginZip;
        if (!File.Exists(zip)) return; // Plugin package not built, skipped

        var package = PluginPackageReader.Read(zip);
        Assert.Null(package.CompatibilityError);
        Assert.Equal("ncnn_models", package.Manifest.Id);
        Assert.Equal("BetterGI.Plugin.NcnnModels.dll", package.Manifest.Entry);
        Assert.True(package.FileCount >= 19, $"插件文件数不足：{package.FileCount}");
        Assert.True(package.TotalBytes > 40L * 1024 * 1024, "插件模型文件体积异常偏小");
    }

    [Fact]
    public void YoloModelDirectory_MapsCategoryFromOnnxRelativePath()
    {
        // When the plug-in is not installed, fall back to the Ncnn subdirectory in the same directory as ONNX.
        var world = NcnnModelPaths.YoloModelDirectory(BgiOnnxModel.BgiWorld);
        var expectedFallback = Path.Combine(Path.GetDirectoryName(BgiOnnxModel.BgiWorld.ModalPath) ?? ".", "Ncnn");
        Assert.Equal(Path.GetFullPath(expectedFallback), Path.GetFullPath(world));

        var fish = NcnnModelPaths.YoloModelDirectory(BgiOnnxModel.BgiFish);
        var expectedFish = Path.Combine(Path.GetDirectoryName(BgiOnnxModel.BgiFish.ModalPath) ?? ".", "Ncnn");
        Assert.Equal(Path.GetFullPath(expectedFish), Path.GetFullPath(fish));
    }

    [Fact]
    public void OcrModelDirectory_IsAbsolutePath()
    {
        var dir = NcnnModelPaths.OcrModelDirectory;
        Assert.True(Path.IsPathRooted(dir), $"OCR 模型目录不是绝对路径：{dir}");
    }
}
