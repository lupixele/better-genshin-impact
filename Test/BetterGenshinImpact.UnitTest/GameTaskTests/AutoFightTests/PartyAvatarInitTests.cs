using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition.ONNX;
using BetterGenshinImpact.GameTask.AutoFight;
using BetterGenshinImpact.GameTask.AutoFight.Model;
using BetterGenshinImpact.GameTask.Model;
using Microsoft.Extensions.Configuration;
using OpenCvSharp;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.AutoFightTests;

/// <summary>
/// Character number, character avatar recognition test
/// </summary>
public class PartyAvatarInitTests
{
#pragma warning disable CS8618 // Non-nullable fields must contain non-null values ​​when exiting the constructor. Consider adding the "required" modifier or declaring it nullable.
    private static BgiYoloPredictor predictor;
#pragma warning restore CS8618 // Non-nullable fields must contain non-null values ​​when exiting the constructor. Consider adding the "required" modifier or declaring it nullable.
    private static BgiYoloPredictor Predictor
    {
        get
        {
            return LazyInitializer.EnsureInitialized(ref predictor,
                () => new BgiOnnxSessionFactory(new FakeLogger<BgiOnnxFactory>(), ResolvedInferenceRuntime.Cpu())
                    .CreateYoloPredictor(BgiOnnxModel.BgiAvatarSide));
        }
    }
    /// <summary>
    /// Test character avatar recognition in ordinary multiplayer games
    /// </summary>
    [Theory]
    [InlineData(@"AutoFight\联机满编\别人进我世界_2人.png", new[] { "阿蕾奇诺", "钟离" })]
    [InlineData(@"AutoFight\联机满编\别人进我世界_3人.png", new[] { "阿蕾奇诺", "钟离" })]
    [InlineData(@"AutoFight\联机满编\别人进我世界_4人.png", new[] { "阿蕾奇诺" })]
    [InlineData(@"AutoFight\联机满编\别人进我世界_4人_2.png", new[] { "阿蕾奇诺" })]
    [InlineData(@"AutoFight\联机满编\我进别人世界_2人.png", new[] { "阿蕾奇诺", "钟离" })]
    [InlineData(@"AutoFight\联机满编\我进别人世界_3人.png", new[] { "阿蕾奇诺" })]
    [InlineData(@"AutoFight\联机满编\我进别人世界_4人.png", new[] { "阿蕾奇诺" })]
    // The following 5 tests have no data in Assets
    //[InlineData(@"AutoFight\Identifiable Abnormal Scenes\Single Team.png", new[] { "茜特菈莉" })]
    //[InlineData(@"AutoFight\Identifiable Abnormal Scene\Three-person Team.png", new[] { "雷电将军", "温迪", "枫原万叶" })]
    //[InlineData(@"AutoFight\can identify abnormal scenes\small triangle can be identified_playing position 2 cannot be identified.png", new[] { "丝柯克", "爱可菲", "夜兰", "芙宁娜" })]
    //[InlineData(@"AutoFight\can identify abnormal scenes\small triangle can be identified_playing position 4 cannot be identified.png", new[] { "丝柯克", "爱可菲", "夜兰", "芙宁娜" })]
    //[InlineData(@"AutoFight\Identifiable Abnormal Scenes\Grass Dew.png", new[] { "纳西妲", "空", "芙宁娜", "菈乌玛" })]
    public void RecognisePartyAvatar_New_AvatarShouldBeRight(string screenshot1080P, string[]? expectedNames = null)
    {
        //
        Mat mat = new Mat(@$"..\..\..\Assets\{screenshot1080P}");
        FakeSystemInfo systemInfo = new FakeSystemInfo(new Vanara.PInvoke.RECT(0, 0, mat.Width, mat.Height), 1);
        // Desktop -> Game capture area -> 1080P area
        var gameCaptureRegion = systemInfo.DesktopRectArea.Derive(mat, systemInfo.CaptureAreaRect.X, systemInfo.CaptureAreaRect.Y);
        var imageRegion = gameCaptureRegion.DeriveTo1080P();

        AutoFightConfig autoFightConfig = new AutoFightConfig();

        FakeLogger logger = new FakeLogger();

        //
        // Not connected to the running environment of the real game, the screen information is taken from the screenshot size
        var runtime = TestGameRuntime.Create(systemInfo);
        var combatScenes = new CombatScenes(runtime, new AllConfig(), Predictor, GameTask.AutoFight.Assets.AutoFightAssets.Get(imageRegion), logger).InitializeTeam(imageRegion, autoFightConfig);

        //
        Assert.True(combatScenes.CheckTeamInitialized());
        if (expectedNames != null)
        {
            Assert.Equal(expectedNames.Length, combatScenes.AvatarCount);
            for (var i = 0; i < expectedNames.Length; i++)
            {
                Assert.Equal(expectedNames[i], combatScenes.GetAvatars()[i].Name);
            }
        }
    }

    /// <summary>
    /// Test character avatar recognition in ordinary multiplayer games
    /// </summary>
    // [Theory]
    // [InlineData(@"AutoFight\Online Full Edition\Others Enter My World_2 People.png", new[] { "阿蕾奇诺", "钟离" })]
    // public void WhatAvatarIsActive_New_AvatarShouldBeRight(string screenshot1080P)
    // {
    //     //
    //     Mat mat = new Mat(@$"..\..\..\Assets\{screenshot1080P}");
    //     var systemInfo = new FakeSystemInfo(new Vanara.PInvoke.RECT(0, 0, mat.Width, mat.Height), 1);
    //     var runtime = TestGameRuntime.Create(systemInfo);
    //     // Desktop -> Game capture area -> 1080P area
    //     var gameCaptureRegion = systemInfo.DesktopRectArea.Derive(mat, systemInfo.CaptureAreaRect.X, systemInfo.CaptureAreaRect.Y);
    //     var imageRegion = gameCaptureRegion.DeriveTo1080P();
    //
    //
    //     //
    //     var combatScenes = new CombatScenes(runtime, new AllConfig()).InitializeTeam(imageRegion);
    //
    //     //
    //     Assert.True(combatScenes.CheckTeamInitialized());
    //
    // }
}
