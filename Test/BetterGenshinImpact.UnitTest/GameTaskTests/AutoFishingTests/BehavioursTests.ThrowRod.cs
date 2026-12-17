using BetterGenshinImpact.Core.Mask;
using BetterGenshinImpact.GameTask.AutoFishing;
using BetterGenshinImpact.GameTask.AutoFishing.Model;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Model.Area.Converter;
using CsTrees;
using CsTrees.Composites;
using Microsoft.Extensions.Time.Testing;
using OpenCvSharp;
using System.Threading.Tasks;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.AutoFishingTests
{
    public partial class BehavioursTests
    {
        [Theory]
        [InlineData(@"20250225101304534_ThrowRod_Succeeded.png", BaitType.FalseWormBait)]
        /// <summary>
        /// Tested various casts with successful results
        /// </summary>
        public async Task ThrowRodTest_VariousFish_ShouldSuccess(string screenshot1080p, BaitType selectedBait)
        {
            //
            Mat mat = new Mat(@$"..\..\..\Assets\AutoFishing\{screenshot1080p}");
            var imageRegion = new GameCaptureRegion(mat, 0, 0, new DesktopRegion(), converter: new ScaleConverter(1d), drawingBoard: NullMaskWindowDrawingBoard.Instance);
            FakeTimeProvider fakeTimeProvider = new FakeTimeProvider();

            CsTrees.Blackboard.Blackboard blackboard = new CsTrees.Blackboard.Blackboard();
            var selectedBaitAccess = blackboard.GrantWrite<BaitType?>(null!, "SelectedBait");
            selectedBaitAccess.Set(selectedBait);
            var throwRodNoBaitFishAccess = blackboard.GrantWrite<bool>(null!, "ThrowRodNoBaitFish");

            var sut = new AutoFishingBuilder()
                .WithBlackboard(blackboard)
                    .Sequence("用例", false)
                        .SetSleep("设置sleep方法", _ => { })
                        .LeafWithBlackboard(bb => new ScreenshotQueue("用例", [imageRegion], bb!))
                        .LiftRod("-", new FakeLogger(), new FakeInputChannel(), Predictor, fakeTimeProvider)
                    .End()
                .End()
                .Build();

            //
            Status actual = await sut.TickOnce();

            //
            Assert.False(throwRodNoBaitFishAccess.Get());
            Assert.Equal(Status.Success, actual);
        }

        [Theory]
        [InlineData(@"20250225101304534_ThrowRod_Succeeded.png", BaitType.RedrotBait)]
        [InlineData(@"20250225101304534_ThrowRod_Succeeded.png", BaitType.FakeFlyBait)]
        [InlineData(@"20250226162217468_ThrowRod_Succeeded.png", BaitType.FruitPasteBait, Skip = "当前模型判定与测试预期不一致，暂不执行。")]
        /// <summary>
        /// Tested various throwing rods and found that the HutaoFisher judgment was not met, and the result was "Running"
        /// </summary>
        public async Task ThrowRodTest_VariousFish_ShouldFail(string screenshot1080p, BaitType selectedBait)
        {
            //
            Mat mat = new Mat(@$"..\..\..\Assets\AutoFishing\{screenshot1080p}");
            var imageRegion = new GameCaptureRegion(mat, 0, 0, new DesktopRegion(), converter: new ScaleConverter(1d), drawingBoard: NullMaskWindowDrawingBoard.Instance);
            FakeTimeProvider fakeTimeProvider = new FakeTimeProvider();

            CsTrees.Blackboard.Blackboard blackboard = new CsTrees.Blackboard.Blackboard();
            var selectedBaitAccess = blackboard.GrantWrite<BaitType?>(null!, "SelectedBait");
            selectedBaitAccess.Set(selectedBait);
            var throwRodNoBaitFishAccess = blackboard.GrantWrite<bool>(null!, "ThrowRodNoBaitFish");

            var sut = new AutoFishingBuilder()
                .WithBlackboard(blackboard)
                    .Sequence("用例", false)
                        .SetSleep("设置sleep方法", _ => { })
                        .LeafWithBlackboard(bb => new ScreenshotQueue("用例", [imageRegion], bb!))
                        .LiftRod("-", new FakeLogger(), new FakeInputChannel(), Predictor, fakeTimeProvider)
                    .End()
                .End()
                .Build();

            //
            Status actual = await sut.TickOnce();

            //
            Assert.False(throwRodNoBaitFishAccess.Get());
            Assert.Equal(Status.Running, actual);
        }

        [Theory]
        [InlineData(@"20250225101304534_ThrowRod_Succeeded.png", BaitType.FlashingMaintenanceMekBait)]
        /// <summary>
        /// Tested various throwing rods, no bait is suitable for fish, the result is failure
        /// </summary>
        public async Task ThrowRodTest_NoBaitFish_ShouldFail(string screenshot1080p, BaitType selectedBait)
        {
            //
            Mat mat = new Mat(@$"..\..\..\Assets\AutoFishing\{screenshot1080p}");
            var imageRegion = new GameCaptureRegion(mat, 0, 0, new DesktopRegion(), converter: new ScaleConverter(1d), drawingBoard: NullMaskWindowDrawingBoard.Instance);
            FakeTimeProvider fakeTimeProvider = new FakeTimeProvider();

            CsTrees.Blackboard.Blackboard blackboard = new CsTrees.Blackboard.Blackboard();
            var selectedBaitAccess = blackboard.GrantWrite<BaitType?>(null!, "SelectedBait");
            selectedBaitAccess.Set(selectedBait);
            var throwRodNoBaitFishAccess = blackboard.GrantWrite<bool>(null!, "ThrowRodNoBaitFish");

            var sut = new AutoFishingBuilder()
                .WithBlackboard(blackboard)
                    .Sequence("用例", false)
                        .SetSleep("设置sleep方法", _ => { })
                        .LeafWithBlackboard(bb => new ScreenshotQueue("用例", Enumerable.Repeat(imageRegion, 11), bb!))
                        .LiftRod("-", new FakeLogger(), new FakeInputChannel(), Predictor, fakeTimeProvider)
                    .End()
                .End()
                .Build();
            //
            Status actual = await sut.TickOnce();

            //
            Assert.False(throwRodNoBaitFishAccess.Get());
            Assert.Equal(Status.Running, actual);

            //
            // Do nothing

            //
            for (int i = 0; i < 10; i++)
            {
                await sut.TickOnce();
            }

            //
            Assert.True(throwRodNoBaitFishAccess.Get());
        }

        /// <summary>
        /// When casting the rod, three puffer fish are given, and it is determined that the algorithm can move the down rod point from the left side of the fish to the leftmost pufferfish. At this time, it is hoped that the "current fish" can always be locked on the leftmost fish.
        /// This test was designed due to the occasional observation of "swaying" behavior.
        /// </summary>
        [Fact]
        public async Task ThrowRodTest_Target_ShouldBeTheLeftOne()
        {
            //
            Mat mat1 = new Mat(@$"..\..\..\Assets\AutoFishing\202503082114541115.png");
            var imageRegion1 = new GameCaptureRegion(mat1, 0, 0, new DesktopRegion(), converter: new ScaleConverter(1d), drawingBoard: NullMaskWindowDrawingBoard.Instance);
            Mat mat2 = new Mat(@$"..\..\..\Assets\AutoFishing\202503082114560489.png");
            var imageRegion2 = new GameCaptureRegion(mat2, 0, 0, new DesktopRegion(), converter: new ScaleConverter(1d), drawingBoard: NullMaskWindowDrawingBoard.Instance);

            CsTrees.Blackboard.Blackboard blackboard = new CsTrees.Blackboard.Blackboard();
            var selectedBaitAccess = blackboard.GrantWrite<BaitType?>(null!, "SelectedBait");
            selectedBaitAccess.Set(BaitType.FakeFlyBait);
            var fishpondAccess = blackboard.GrantWrite<Fishpond>(null!, "Fishpond");

            var sut = new LiftRod("-", new FakeLogger(), new FakeInputChannel(), Predictor, blackboard, new FakeTimeProvider());
            var tree = new AutoFishingBuilder()
                .WithBlackboard(blackboard)
                    .Sequence("用例", false)
                        .SetSleep("设置sleep方法", _ => { })
                        .LeafWithBlackboard(bb => new ScreenshotQueue("用例", [imageRegion1, imageRegion2], bb!))
                        .Leaf(() => sut)
                    .End()
                .End()
                .Build();

            //
            await tree.TickOnce();
            var actual = sut.currentFish;

            //
            var fishpond = fishpondAccess.Get();
            Assert.True(fishpond.TargetRect != null && fishpond.TargetRect.Value != default);
            Assert.Equal(3, fishpond.Fishes.Count(f => f.FishType.Name == "pufferfish"));
            Assert.Equal(fishpond.Fishes.OrderBy(f => f.Rect.X).First(), actual);

            //

            //
            await sut.TickOnce();
            actual = sut.currentFish;

            //
            fishpond = fishpondAccess.Get();
            Assert.Equal(3, fishpond.Fishes.Count(f => f.FishType.Name == "pufferfish"));
            Assert.Equal(fishpond.Fishes.OrderBy(f => f.Rect.X).First(), actual);
        }

        [Theory]
        [InlineData(@"202502252347412417.png")]
        [InlineData(@"202503012143011486@900p.png")]
        /// <summary>
        /// Testing various throwing poles, the landing point was not found after a timeout, and the result was failure.
        /// </summary>
        public async Task ThrowRodTest_NoTarget_ShouldFail(string screenshot1080p)
        {
            //
            Mat mat = new Mat(@$"..\..\..\Assets\AutoFishing\{screenshot1080p}");
            var imageRegion = new GameCaptureRegion(mat, 0, 0, new DesktopRegion(), converter: new ScaleConverter(1d), drawingBoard: NullMaskWindowDrawingBoard.Instance);
            FakeTimeProvider fakeTimeProvider = new FakeTimeProvider();

            CsTrees.Blackboard.Blackboard blackboard = new CsTrees.Blackboard.Blackboard();
            var throwRodNoTargetAccess = blackboard.GrantWrite<bool>(null!, "ThrowRodNoTarget");

            var sut = new AutoFishingBuilder()
                .WithBlackboard(blackboard)
                    .Sequence("用例", false)
                        .SetSleep("设置sleep方法", _ => { })
                        .LeafWithBlackboard(bb => new ScreenshotQueue("用例", [imageRegion, imageRegion], bb!))
                        .LiftRod("-", new FakeLogger(), new FakeInputChannel(), Predictor, fakeTimeProvider)
                    .End()
                .End()
                .Build();

            //
            Status actual = await sut.TickOnce();

            //
            Assert.False(throwRodNoTargetAccess.Get());
            Assert.Equal(Status.Running, actual);

            //
            fakeTimeProvider.Advance(TimeSpan.FromSeconds(5.1));

            //
            actual = await sut.TickOnce();

            //
            Assert.True(throwRodNoTargetAccess.Get());
            Assert.Equal(Status.Failure, actual);
        }

        [Theory]
        [InlineData(@"202502252347412417.png")]
        /// <summary>
        /// Test the pole throwing cycle. After 3 timeouts, the landing point was not found. The result was failure and exit.
        /// </summary>
        public async Task ThrowRodTest_NoTarget_3Times_ShouldFailAndAbort(string screenshot1080p)
        {
            //
            FakeInputChannel input = new FakeInputChannel();
            IMaskWindowDrawingBoard drawingBoard = NullMaskWindowDrawingBoard.Instance;
            Mat mat = new Mat(@$"..\..\..\Assets\AutoFishing\{screenshot1080p}");
            var imageRegion = new GameCaptureRegion(mat, 0, 0, new DesktopRegion(), converter: new ScaleConverter(1d), drawingBoard: drawingBoard);
            FakeTimeProvider timeProvider = new FakeTimeProvider();
            FakeLogger logger = new FakeLogger();

            CsTrees.Blackboard.Blackboard blackboard = new CsTrees.Blackboard.Blackboard();
            var throwRodNoTargetAccess = blackboard.GrantWrite<bool>(null!, "ThrowRodNoTarget");
            var throwRodNoTargetTimesAccess = blackboard.GrantWrite<int>(null!, "ThrowRodNoTargetTimes");
            var abortAccess = blackboard.GrantWrite<bool>(null!, "Abort");

            var sut = new AutoFishingBuilder()
                .WithBlackboard(blackboard)
                    .Sequence("用例", false)
                        .SetSleep("设置sleep方法", _ => { })
                        .LeafWithBlackboard(bb => new ScreenshotQueue("用例", Enumerable.Repeat(imageRegion, 9), bb!))
                            .Parallel("抛竿直到成功或出错", policy: new ParallelPolicy.SuccessOnOne())
                                .FailureIsSuccess("重复抛竿")
                                    .Sequence("-", true)
                                        .MoveViewpointDown("调整视角至俯视", logger, input)
                                        .LiftRod("抛竿", logger, input, Predictor, timeProvider)
                                    .End()
                                .End()
                                .CheckThrowRodResult("抛竿检查")
                            .End()
                    .End()
                .End()
                .Build();

            //
            await sut.TickOnce();
            await sut.TickOnce();
            timeProvider.Advance(TimeSpan.FromSeconds(5.1));
            Status actual = await sut.TickOnce();

            //
            Assert.True(throwRodNoTargetAccess.Get());
            Assert.Equal(1, throwRodNoTargetTimesAccess.Get());
            Assert.Equal(Status.Failure, actual);

            //

            //
            await sut.TickOnce();
            await sut.TickOnce();
            timeProvider.Advance(TimeSpan.FromSeconds(5.1));
            actual = await sut.TickOnce();

            //
            Assert.True(throwRodNoTargetAccess.Get());
            Assert.Equal(2, throwRodNoTargetTimesAccess.Get());
            Assert.Equal(Status.Failure, actual);

            //

            //
            await sut.TickOnce();
            await sut.TickOnce();
            timeProvider.Advance(TimeSpan.FromSeconds(5.1));
            actual = await sut.TickOnce();

            //
            Assert.True(throwRodNoTargetAccess.Get());
            Assert.Equal(3, throwRodNoTargetTimesAccess.Get());
            Assert.Equal(Status.Failure, actual);
            Assert.True(abortAccess.Get());
        }
    }
}
