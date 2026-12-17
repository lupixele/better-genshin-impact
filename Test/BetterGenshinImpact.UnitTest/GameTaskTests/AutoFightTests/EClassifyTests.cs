using BetterGenshinImpact.Core.Recognition.ONNX;
using BetterGenshinImpact.GameTask.AutoFight.Model;
using Compunet.YoloSharp;
using Compunet.YoloSharp.Data;
using OpenCvSharp;
using Xunit.Abstractions;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.AutoFightTests;

/// <summary>
/// e_classify_sim model category name regression test.
/// Purpose: Run through the model inference link and assert that each segment of the category name (prefix/role English name/number/status) produced by the model is consistent with the measured sample.
/// Prevent <see cref="Avatar.IsESkillReadyByClassify"/> dependent category name format from changing silently.
/// </summary>
public class EClassifyTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _output = output;

#pragma warning disable CS8618 // Non-nullable fields must contain non-null values ​​when exiting the constructor. Consider adding the "required" modifier or declaring it nullable.
    private static BgiYoloPredictor predictor;
#pragma warning restore CS8618

    private static BgiYoloPredictor Predictor => LazyInitializer.EnsureInitialized(ref predictor,
        () => new BgiOnnxSessionFactory(new FakeLogger<BgiOnnxFactory>(), ResolvedInferenceRuntime.Cpu())
            .CreateYoloPredictor(BgiOnnxModel.BgiEClassify));

    /// <summary>
    /// Verify that each segment of the category name output by the e_classify_sim model is consistent with the expected value (format: "Prefix Role English Name Number Status").
    /// </summary>
    /// <param name="screenshot1080P">1920x1080 The path of the battle screenshot relative to the Assets directory, for example <c>AutoFight\E\ready.png</c></param>
    /// <param name="expectedPrefix">Expected category name paragraph 1: Prefix (measured "S") </param>
    /// <param name="expectedNameEn">Expected category name paragraph 2: Character’s English name (actual test: "Arlecchino") </param>
    /// <param name="expectedCode">Expected category name paragraph 3: Number (actual measurement "01") </param>
    /// <param name="expectedStatus">Expected category name paragraph 4: Status (measured "nocd" / "cd") </param>
    [Theory]
    [InlineData(@"AutoFight\联机满编\别人进我世界_2人.png", "S", "Arlecchino", "01", "nocd")]
    [InlineData(@"AutoFight\联机满编\别人进我世界_3人.png", "S", "Arlecchino", "01", "nocd")]
    [InlineData(@"AutoFight\联机满编\别人进我世界_4人.png", "S", "Arlecchino", "01", "nocd")]
    [InlineData(@"AutoFight\联机满编\别人进我世界_4人_2.png", "S", "Arlecchino", "01", "cd")]
    public void ClassifyResult_ShouldMatchExpectedSegments(string screenshot1080P, string expectedPrefix, string expectedNameEn, string expectedCode, string expectedStatus)
    {
        var path = @$"..\..\..\Assets\{screenshot1080P}";
        if (!File.Exists(path))
        {
            _output.WriteLine($"截图不存在，跳过：{path}");
            return;
        }

        var mat = new Mat(path);
        Assert.True(mat.Width == 1920 && mat.Height == 1080,
            $"截图必须是 1920x1080，实际：{mat.Width}x{mat.Height}");

        var systemInfo = new FakeSystemInfo(new Vanara.PInvoke.RECT(0, 0, mat.Width, mat.Height), 1);
        // Desktop -> Game capture area -> 1080P area
        var gameCaptureRegion = systemInfo.DesktopRectArea.Derive(mat, systemInfo.CaptureAreaRect.X, systemInfo.CaptureAreaRect.Y);
        var imageRegion = gameCaptureRegion.DeriveTo1080P();

        using var eRa = imageRegion.DeriveCrop(GameTask.AutoFight.Assets.AutoFightAssets.Get(imageRegion).ERectForClassify);
        var result = Predictor.Predictor.Classify(eRa.CacheImage);
        var top = result.GetTopClass();

        _output.WriteLine($"截图: {screenshot1080P}");
        _output.WriteLine($"top class: {top.Name.Name}, confidence: {top.Confidence:F4}");
        // The ToString of result already contains all category distributions (refer to the usage of CombatScenes.ClassifyAvatarName)
        _output.WriteLine($"full result: {result}");

        Assert.True(top.Confidence > 0f, "top class 置信度应当 > 0");

        // Category name format: "<前缀> <角色英文名> <编号> <状态>", measured sample "S Arlecchino 01 nocd" / "S Arlecchino 01 cd"
        var parts = top.Name.Name.Split(' ');
        Assert.True(parts.Length == 4, $"类别名应为 4 段，实际：{top.Name.Name}");
        Assert.Equal(expectedPrefix, parts[0]);
        Assert.Equal(expectedNameEn, parts[1], ignoreCase: true);
        Assert.Equal(expectedCode, parts[2]);
        Assert.Equal(expectedStatus, parts[3], ignoreCase: true);
    }
}
