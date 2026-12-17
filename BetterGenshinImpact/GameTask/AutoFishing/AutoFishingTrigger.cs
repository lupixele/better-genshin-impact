using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.Core.Simulator;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using CsTrees;
using CsTrees.Blackboard;
using CsTrees.Composites;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Point = OpenCvSharp.Point;

namespace BetterGenshinImpact.GameTask.AutoFishing
{
    public class AutoFishingTrigger : ITaskTrigger
    {
        private readonly ILogger<AutoFishingTrigger> _logger = App.GetLogger<AutoFishingTrigger>();
        private IInputChannel input => InputHub.Foreground;

        public string Name => "automatic fishing";
        public bool IsEnabledByConfig => _config.AutoFishingConfig.Enabled;
        public int Priority => 15;

        /// <summary>
        /// The running environment bound to this screenshot session, only use it for screenshots and waiting of the behavior tree
        /// </summary>
        private readonly GameRuntime _runtime;

        /// <summary>
        /// Configuration root, passed in by the creator
        /// </summary>
        private readonly AllConfig _config;

        /// <summary>
        /// Create semi-automatic phishing triggers
        /// </summary>
        /// <param name="runtime">The running environment bound to this screenshot session</param>
        /// <param name="config">Configure root </param>
        public AutoFishingTrigger(GameRuntime runtime, AllConfig config)
        {
            _runtime = runtime;
            _config = config;
        }

        /// <summary>
        /// Fishing requires exclusive mode
        /// There should be no other tasks being performed while fishing
        /// Enable exclusive mode when the trigger detects fishing
        /// </summary>
        public bool IsExclusive { get; set; }

        private CsTrees.Blackboard.Blackboard blackboard = null!;

        /// <summary>
        /// Spicy strips (wrong). Rebuild with current configuration each time it is enabled
        /// </summary>
        private Behaviour BehaviourTreeLaTiao { get; set; } = null!;

        /// <summary>
        /// When enabled, the behavior tree is built based on the current configuration. Changes to the phishing configuration will take effect the next time it is enabled.
        /// </summary>
        public void OnEnabled(object? options)
        {
            IsExclusive = false;
            _prevExecute = DateTime.MinValue;
            BuildBehaviourTree();
        }

        public void OnDisabled()
        {
            IsExclusive = false;
        }

        private void BuildBehaviourTree()
        {
            AutoFishingTaskParam autoFishingTaskParam =
                AutoFishingTaskParam.BuildFromConfig(_config.AutoFishingConfig);
            IOcrService ocrService = OcrFactory.Paddle;

            this.blackboard = new CsTrees.Blackboard.Blackboard();

            BehaviourTreeLaTiao = new AutoFishingBuilder()
                .WithBlackboard(blackboard)
                    .Sequence("Start fishing when the exit fishing button appears", memory: false)
                        .TakeScreenshot("screenshot", _runtime, _logger)
                        .Parallel("root", policy: new ParallelPolicy.SuccessOnOne())
                            .LeafWithBlackboard(bb => new CheckFishingUserInterfaceBehaviour("Check whether you are in the phishing interface", this, bb!))
                            .FailureIsSuccess("pull bar loop")
                                .Sequence("pimp", memory: true)
                                    .CheckFishBite("Automatic pole lifting", _logger, ocrService, cultureInfo: autoFishingTaskParam.GameCultureInfo)
                                    .RaiseHook("lift pole", _logger, input)
                                    .GetFishBoxArea("Wait for the pull bar to appear", _logger, false)
                                    .Fishing("fishing rod", _logger, false, input)
                                .End()
                            .End()
                        .End()
                    .End()
                .End()
                .Build();
        }

        private DateTime _prevExecute = DateTime.MinValue;

        public void OnCapture(CaptureContent content)
        {
            if ((DateTime.Now - _prevExecute).TotalMilliseconds <= 67)
            {
                return;
            }

            _prevExecute = DateTime.Now;

            // Enter exclusive judgment
            if (!IsExclusive)
            {
                // Enter exclusive mode judgment
                CheckFishingUserInterface(content.CaptureRectArea, this);
            }
            else
            {
                BehaviourTreeLaTiao.TickOnce();
            }
        }

        // /// <summary>
        // /// Arrange one of our "Start Automatic Fishing" buttons above the "Start Fishing" button
        // /// Click the button to enter exclusive mode
        // /// </summary>
        // /// <param name="content"></param>
        // /// <returns></returns>
        // [Obsolete]
        // private void DisplayButtonOnStartFishPageForExclusive(CaptureContent content)
        // {
        //     VisionContext.Instance().DrawContent.RemoveRect("StartFishingButton");
        //     var info = TaskContext.Instance().SystemInfo;
        //     var srcMat = content.CaptureRectArea.SrcMat;
        //     var rightBottomMat = CropHelper.CutRightBottom(srcMat, srcMat.Width / 2, srcMat.Height / 2);
        //     var list = CommonRecognition.FindGameButton(rightBottomMat);
        //     if (list.Count > 0)
        //     {
        //         foreach (var rect in list)
        //         {
        //             var ro = new RecognitionObject()
        //             {
        //                 Name = "StartFishingText",
        //                 RecognitionType = RecognitionTypes.OcrMatch,
        //                 RegionOfInterest = new Rect(srcMat.Width / 2, srcMat.Height / 2, srcMat.Width - srcMat.Width / 2,
        //                     srcMat.Height - srcMat.Height / 2),
        //                 AllContainMatchText = new List<string>
        //                 {
        //                     "Start", "Fishing"
        //                 },
        //                 DrawOnWindow = false
        //             };
        //             var ocrRaRes = content.CaptureRectArea.Find(ro);
        //             if (ocrRaRes.IsEmpty())
        //             {
        //                 WeakReferenceMessenger.Default.Send(new PropertyChangedMessage<object>(this, "RemoveButton", new object(), "Start automatic fishing"));
        //             }
        //             else
        //             {
        //                 VisionContext.Instance().DrawContent.PutRect("StartFishingButton", rect.ToWindowsRectangleOffset(srcMat.Width / 2, srcMat.Height / 2).ToRectDrawable());
        //
        //                 var btnPosition = new Rect(rect.X + srcMat.Width / 2, rect.Y + srcMat.Height / 2 - rect.Height - 10, rect.Width, rect.Height);
        //                 var maskButton = new MaskButton("Start automatic fishing", btnPosition, () =>
        //                 {
        //                     VisionContext.Instance().DrawContent.RemoveRect("StartFishingButton");
        //                     _logger.LogInformation("→ {Text}", "Automatic fishing, start!");
        //                     //Click the button below
        //                     var rc = info.CaptureAreaRect;
        //                     Simulation.SendInputEx
        //                         .Mouse
        //                         .MoveMouseTo(
        //                             (rc.X + srcMat.Width * 1d / 2 + rect.X + rect.Width * 1d / 2) * 65535 / info.DesktopRectArea.Width,
        //                             (rc.Y + srcMat.Height * 1d / 2 + rect.Y + rect.Height * 1d / 2) * 65535 / info.DesktopRectArea.Height)
        //                         .LeftButtonClick();
        //                     WeakReferenceMessenger.Default.Send(new PropertyChangedMessage<object>(this, "RemoveButton", new object(), "Start automatic fishing"));
        //                     // The startup needs to be delayed for a while to wait for the fishing interface to switch.
        //                     Sleep(1000);
        //                     IsExclusive = true;
        //                     _switchBaitContinuouslyFrameNum = 0;
        //                     _waitBiteContinuouslyFrameNum = 0;
        //                     _noFishActionContinuouslyFrameNum = 0;
        //                     _isThrowRod = false;
        //                 });
        //                 WeakReferenceMessenger.Default.Send(new PropertyChangedMessage<object>(this, "AddButton", new object(), maskButton));
        //             }
        //         }
        //     }
        //     else
        //     {
        //         WeakReferenceMessenger.Default.Send(new PropertyChangedMessage<object>(this, "RemoveButton", new object(), "Start automatic fishing"));
        //     }
        // }

        //private bool OcrStartFishingForExclusive(CaptureContent content)
        //{
        //    var srcMat = content.CaptureRectArea.SrcMat;
        //    var rightBottomMat = CutHelper.CutRightBottom(srcMat, srcMat.Width / 2, srcMat.Height / 2);
        //    var text = _ocrService.Ocr(rightBottomMat.ToBitmap());
        //    if (!string.IsNullOrEmpty(text) && StringUtils.RemoveAllSpace(text).Contains("start") && StringUtils.RemoveAllSpace(text).Contains("fishing"))
        //    {
        //        return true;
        //    }
        //    return false;
        //}

        /// <summary>
        /// There are 3 scenarios for fishing
        /// 1. The rod is not thrown. BaitButtonRo exists && WaitBiteButtonRo does not exist.
        /// 2. The rod is not pulled after throwing the rod. WaitBiteButtonRo exists && BaitButtonRo does not exist.
        /// 3. Hook and pull strip
        ///
        /// New AI fishing
        /// Prerequisite: You must face the fish pond head-on. The rod will not be automatically thrown when no fish is recognized.
        /// 1. Observe the surrounding environment, determine the location of the fish pond, and align the perspective with the center of the fish pond.
        /// 2. Select bait in advance based on the observation results in the first step
        /// </summary>
        [Obsolete]
        private (int, int) MoveMouseToFish(Rect rect1, Rect rect2)
        {
            int minDistance;

            //First calculate the center points of the two rectangles
            Point c1, c2;
            c1.X = rect1.X + (rect1.Width / 2);
            c1.Y = rect1.Y + (rect1.Height / 2);
            c2.X = rect2.X + (rect2.Width / 2);
            c2.Y = rect2.Y + (rect2.Height / 2);

            // Calculate the distance between the center points of the two rectangles in the X-axis and Y-axis directions respectively
            var dx = Math.Abs(c2.X - c1.X);
            var dy = Math.Abs(c2.Y - c1.Y);

            //Two rectangles that do not intersect and partially overlap in the X-axis direction
            if (dx < (rect1.Width + rect2.Width) / 2 && dy >= (rect1.Height + rect2.Height) / 2)
            {
                minDistance = dy - ((rect1.Height + rect2.Height) / 2);

                var moveY = 5;
                if (minDistance >= 100)
                {
                    moveY = 50;
                }

                if (c1.Y > c2.Y)
                {
                    moveY = -moveY;
                }

                //_logger.LogInformation("Move mouse {X} {Y}", 0, moveY);
                InputHub.Foreground.Mouse.MoveMouseBy(0, moveY);
                return (0, minDistance);
            }

            //Two rectangles that do not intersect and partially overlap in the Y-axis direction
            else if (dx >= (rect1.Width + rect2.Width) / 2 && (dy < (rect1.Height + rect2.Height) / 2))
            {
                minDistance = dx - ((rect1.Width + rect2.Width) / 2);
                var moveX = 10;
                if (minDistance >= 100)
                {
                    moveX = 50;
                }

                if (c1.X > c2.X)
                {
                    moveX = -moveX;
                }

                //_logger.LogInformation("Move mouse {X} {Y}", moveX, 0);
                InputHub.Foreground.Mouse.MoveMouseBy(moveX, 0);
                return (minDistance, 0);
            }

            //Two rectangles do not intersect, and there are no two rectangles that overlap in the X-axis and Y-axis directions.
            else if ((dx >= ((rect1.Width + rect2.Width) / 2)) && (dy >= ((rect1.Height + rect2.Height) / 2)))
            {
                var dpX = dx - ((rect1.Width + rect2.Width) / 2);
                var dpY = dy - ((rect1.Height + rect2.Height) / 2);
                //minDistance = (int)Math.Sqrt(dpX * dpX + dpY * dpY);
                var moveX = 10;
                if (dpX >= 100)
                {
                    moveX = 50;
                }

                var moveY = 5;
                if (dpY >= 100)
                {
                    moveY = 50;
                }

                if (c1.Y > c2.Y)
                {
                    moveY = -moveY;
                }

                if (c1.X > c2.X)
                {
                    moveX = -moveX;
                }

                //_logger.LogInformation("Move mouse {X} {Y}", moveX, moveY);
                InputHub.Foreground.Mouse.MoveMouseBy(moveX, moveY);
                return (dpX, dpY);
            }

            //Two rectangles intersect
            else
            {
                //_logger.LogInformation("No need to move the mouse");
                minDistance = -1;
                return (0, 0);
            }
        }

        public void Sleep(int millisecondsTimeout)
        {
            _runtime.Sleep(millisecondsTimeout);
        }

        /// <summary>
        /// Check whether you are in the phishing interface
        /// The method is to find the exit fishing button in the lower right corner
        /// This trigger enters exclusive mode when entering the fishing interface.
        /// </summary>
        /// <param name="imageRegion"></param>
        internal static Status CheckFishingUserInterface(ImageRegion imageRegion, AutoFishingTrigger autoFishingTrigger)
        {
            var prevIsExclusive = autoFishingTrigger.IsExclusive;
            autoFishingTrigger.IsExclusive = !imageRegion.Find(RecognitionAssets.Get("AutoFishing", "ExitFishingButton", imageRegion)).IsEmpty();
            if (autoFishingTrigger.IsExclusive)
            {
                if (!prevIsExclusive)
                {
                    autoFishingTrigger._logger.LogInformation("→ {Text}", "Semi-automatic fishing, start!");
                    // _logger.LogInformation("Current automatic bait selection and rod throwing status [{Enabled}]", TaskContext.Instance().Config.AutoFishingConfig.AutoThrowRodEnabled.ToChinese());
                }

                return Status.Running;
            }
            else
            {
                if (prevIsExclusive)
                {
                    autoFishingTrigger._logger.LogInformation("← {Text}", "Exit fishing interface");
                }

                return Status.Failure;
            }
        }

        ///// <summary>
        ///// clear canvas
        ///// </summary>
        //public void ClearDraw()
        //{
        //    VisionContext.Instance().DrawContent.PutOrRemoveRectList(new List<(string, RectDrawable)>
        //    {
        //        ("FishingBarLeft", new RectDrawable(System.Windows.Rect.Empty)),
        //        ("FishingBarCur", new RectDrawable(System.Windows.Rect.Empty)),
        //        ("FishingBarRight", new RectDrawable(System.Windows.Rect.Empty))
        //    });
        //    VisionContext.Instance().DrawContent.RemoveRect("FishBiteTips");
        //    VisionContext.Instance().DrawContent.RemoveRect("StartFishingButton");
        //    WeakReferenceMessenger.Default.Send(new PropertyChangedMessage<object>(this, "RemoveButton", new object(), "Start automatic fishing"));
        //}

        //public void Stop()
        //{
        //    ClearDraw();
        //}
    }

    public partial class CheckFishingUserInterfaceBehaviour : Behaviour, IScreenshotBehaviour
    {
        private readonly AutoFishingTrigger _autoFishingTrigger;

        [BlackboardKey(Access = Access.Read)]
        public BehaviourKeyAccess<ImageRegion> Screenshot { get; private set; } = null!;

        private CheckFishingUserInterfaceBehaviour(string name, AutoFishingTrigger autoFishingTrigger) : base(name)
        {
            _autoFishingTrigger = autoFishingTrigger;
        }

        protected async override Task<Status> Update()
        {
            return AutoFishingTrigger.CheckFishingUserInterface(Screenshot.Get(), _autoFishingTrigger);
        }
    }
}
