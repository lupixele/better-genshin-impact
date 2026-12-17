using BetterGenshinImpact.Core.Mask;
using BetterGenshinImpact.GameTask.AutoFishing;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Model.Area.Converter;
using CsTrees;
using CsTrees.Composites;
using Microsoft.Extensions.Time.Testing;
using OpenCvSharp;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.AutoFishingTests
{
    public partial class BehavioursTests
    {
        [Theory]
        [InlineData(@"20250306111752053_FishBite_Succeeded.png")]
        [InlineData(@"20250306111752769_GetFishBoxArea_Succeeded.png")]
        [InlineData(@"20250314164703100_FishBite_Succeeded_FP.png")]   // false positive
        /// <summary>
        /// Test fish biting the hook, the result is successful
        /// </summary>
        public async Task FishBite_ShouldSuccess(string screenshot1080p)
        {
            //
            Mat mat = new Mat(@$"..\..\..\Assets\AutoFishing\{screenshot1080p}");
            var imageRegion = new GameCaptureRegion(mat, 0, 0, new DesktopRegion(), converter: new ScaleConverter(1d), drawingBoard: NullMaskWindowDrawingBoard.Instance);

            CsTrees.Blackboard.Blackboard blackboard = new CsTrees.Blackboard.Blackboard();

            //
            var sut = new AutoFishingBuilder()
                .WithBlackboard(blackboard)
                    .Sequence("用例", false)
                        .LeafWithBlackboard(bb => new ScreenshotQueue("用例", [imageRegion], bb!))
                        .CheckFishBite("-", new FakeLogger(), OcrService)
                    .End()
                .End()
                .Build();
            Status actual = await sut.TickOnce();

            //
            Assert.Equal(Status.Success, actual);
        }

        [Theory]
        [InlineData(@"20250306111749714_CheckThrowRod_Succeeded.png", @"20250306111752053_FishBite_Succeeded.png")]
        /// <summary>
        /// The test of fish biting the hook timed out. When the rod was lifted after the timeout, the fish bit the hook, and the overall success was successful.
        /// By lifting the rod over time first, but continuing to check the hook for a certain period of time, we can ensure that the hook can be processed by subsequent pulls.
        /// </summary>
        public async Task FishBite_Tree_Timeout_ShouldSuccess(string screenshot1080pCheckThrowRod, string screenshot1080pFishBite)
        {
            //
            Mat mat1 = new Mat(@$"..\..\..\Assets\AutoFishing\{screenshot1080pCheckThrowRod}");
            var imageRegion1 = new GameCaptureRegion(mat1, 0, 0, new DesktopRegion(), converter: new ScaleConverter(1d), drawingBoard: NullMaskWindowDrawingBoard.Instance);
            Mat mat2 = new Mat(@$"..\..\..\Assets\AutoFishing\{screenshot1080pFishBite}");
            var imageRegion2 = new GameCaptureRegion(mat2, 0, 0, new DesktopRegion(), converter: new ScaleConverter(1d), drawingBoard: NullMaskWindowDrawingBoard.Instance);

            CsTrees.Blackboard.Blackboard blackboard = new CsTrees.Blackboard.Blackboard();

            FakeTimeProvider fakeTimeProvider = new FakeTimeProvider();
            FakeLogger logger = new FakeLogger();
            FakeInputChannel input = new FakeInputChannel();

            //
            FishBiteTimeout fishBiteTimeoutBehaviour = new FishBiteTimeout("-", 15, logger, input, blackboard, fakeTimeProvider);
            var sut = new AutoFishingBuilder()
                .WithBlackboard(blackboard)
                    .Sequence("用例", false)
                        .LeafWithBlackboard(bb => new ScreenshotQueue("用例", [imageRegion1, imageRegion1, imageRegion2], bb!))
                        .Parallel("-", new ParallelPolicy.SuccessOnOne())
                            .CheckFishBite("-", logger, OcrService)
                            .Leaf(() => fishBiteTimeoutBehaviour)
                        .End()
                    .End()
                .End()
                .Build();
            Status actual = await sut.TickOnce();

            //
            Assert.Equal(Status.Running, actual);
            Assert.False(fishBiteTimeoutBehaviour.leftButtonClicked);

            //
            fakeTimeProvider.Advance(TimeSpan.FromSeconds(15));

            //
            actual = await sut.TickOnce();

            //
            Assert.Equal(Status.Running, actual);
            Assert.True(fishBiteTimeoutBehaviour.leftButtonClicked);

            //
            fakeTimeProvider.Advance(TimeSpan.FromSeconds(1));

            //
            actual = await sut.TickOnce();

            //
            Assert.Equal(Status.Success, actual);
            Assert.True(fishBiteTimeoutBehaviour.leftButtonClicked);
        }

        [Theory]
        [InlineData(@"202503230049406101_en.png", "en")]  // A screenshot of the bite hook with the button in the lower right corner removed
        /// <summary>
        /// Test foreign language fish bite hook, the result is success
        /// </summary>
        public async Task FishBite_English_ShouldSuccess(string screenshot1080p, string cultureName)
        {
            //
            Mat mat = new Mat(@$"..\..\..\Assets\AutoFishing\{screenshot1080p}");
            var imageRegion = new GameCaptureRegion(mat, 0, 0, new DesktopRegion(), converter: new ScaleConverter(1d), drawingBoard: NullMaskWindowDrawingBoard.Instance);

            CsTrees.Blackboard.Blackboard blackboard = new CsTrees.Blackboard.Blackboard();

            //
            var sut = new AutoFishingBuilder()
                .WithBlackboard(blackboard)
                    .Sequence("用例", false)
                        .LeafWithBlackboard(bb => new ScreenshotQueue("用例", [imageRegion], bb!))
                        .CheckFishBite("-", new FakeLogger(), OcrService, new System.Globalization.CultureInfo(cultureName))
                    .End()
                .End()
                .Build();
            Status actual = await sut.TickOnce();

            //
            Assert.Equal(Status.Success, actual);
        }
    }
}
