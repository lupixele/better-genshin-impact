using BetterGenshinImpact.Core.Mask;
using BetterGenshinImpact.GameTask.AutoFishing;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Model.Area.Converter;
using CsTrees;
using CsTrees.Composites;
using Microsoft.Extensions.Time.Testing;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.AutoFishingTests
{
    public partial class BehavioursTests
    {
        [Fact]
        /// <summary>
        /// Even if a false positive is encountered when the rod bite is detected at the moment of throwing the rod, CheckRaiseHook can reject this situation and return failure.
        /// </summary>
        public async Task CheckRaiseHook_BreakThrough_When_ThrowRod_ShouldFail()
        {
            //
            Mat mat = new Mat(@$"..\..\..\Assets\AutoFishing\20250314164703100_FishBite_Succeeded_FP.png");

            FakeInputChannel input = new FakeInputChannel();
            IMaskWindowDrawingBoard drawingBoard = NullMaskWindowDrawingBoard.Instance;
            var imageRegion1 = new GameCaptureRegion(mat, 0, 0, new DesktopRegion(), converter: new ScaleConverter(1d), drawingBoard);

            CsTrees.Blackboard.Blackboard blackboard = new CsTrees.Blackboard.Blackboard();

            FakeTimeProvider timeProvider = new FakeTimeProvider();
            FakeLogger logger = new FakeLogger();

            //

            var sut = new AutoFishingBuilder()
                .WithBlackboard(blackboard)
                    .Sequence("用例", false)
                        .LeafWithBlackboard(bb => new ScreenshotQueue("用例", [imageRegion1], bb!))
                        .Parallel("下杆中", new ParallelPolicy.SuccessOnOne())
                            .CheckThrowRod("检查抛竿结果", logger, timeProvider)    // Todo is followed by a downswing detection method with high recall rate.
                            .CheckFishBite("自动提竿", logger, OcrService)
                            .FishBiteTimeout("下杆超时检查", 15, logger, input, timeProvider)
                        .End()
                    .End()
                .End()
                .Build();

            await sut.TickOnce();
            Status actual = sut.Status;

            //
            Assert.Equal(Status.Success, actual);    // At this time, the middle state of the downswing is completed instantly and the pull bar is entered.

            //
            mat = new Mat(@$"..\..\..\Assets\AutoFishing\20250306111749714_CheckThrowRod_Succeeded.png");   // A picture of a normal downswing
            var imageRegion2 = new GameCaptureRegion(mat, 0, 0, new DesktopRegion(), converter: new ScaleConverter(1d), drawingBoard);

            blackboard = new CsTrees.Blackboard.Blackboard();

            sut = new AutoFishingBuilder()
                .WithBlackboard(blackboard)
                    .Sequence("用例", false)
                        .LeafWithBlackboard(bb => new ScreenshotQueue("用例", [imageRegion1, imageRegion2, imageRegion2], bb!))
                        .Parallel("拉条中", new ParallelPolicy.SuccessOnOne())
                            .CheckRaiseHook("检查提竿结果", logger, timeProvider)
                            .Sequence("拉条序列", true)
                                .GetFishBoxArea("等待拉条出现", logger, false, timeProvider)
                                .Fishing("钓鱼拉条", logger, false, input, timeProvider)
                            .End()
                        .End()
                    .End()
                .End()
                .Build();

            //
            await sut.TickOnce();
            actual = sut.Status;

            //
            Assert.Equal(Status.Running, actual);

            //
            timeProvider.Advance(TimeSpan.FromSeconds(1));  // The float falls into the water after 1 second

            //
            await sut.TickOnce();
            actual = sut.Status;

            //
            Assert.Equal(Status.Running, actual);

            //
            timeProvider.Advance(TimeSpan.FromSeconds(2));

            //
            await sut.TickOnce();
            actual = sut.Status;

            //
            Assert.Equal(Status.Failure, actual);
        }
    }
}
