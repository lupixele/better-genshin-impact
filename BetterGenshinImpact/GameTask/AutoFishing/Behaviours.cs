using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.Core.Recognition.ONNX;
using BetterGenshinImpact.Core.Recognition.OpenCv;
using BetterGenshinImpact.Core.Simulator;
using BetterGenshinImpact.GameTask.AutoFishing.Model;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.Model;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Model.GameUI;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Helpers.Extensions;
using BetterGenshinImpact.Core.Mask;
using BetterGenshinImpact.Service;
using Compunet.YoloSharp;
using CsTrees;
using CsTrees.Blackboard;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.GameTask.I18n;
using Microsoft.Extensions.Logging;
using Microsoft.ML.OnnxRuntime;
using OpenCvSharp;
using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static Vanara.PInvoke.User32;
using Color = System.Drawing.Color;

namespace BetterGenshinImpact.GameTask.AutoFishing
{
    /// <summary>
    /// Detect fish schools
    /// </summary>
    public partial class GetFishpond : Behaviour, IScreenshotBehaviour
    {
        private readonly ILogger logger;
        private readonly TimeProvider timeProvider;
        private DateTimeOffset? detectInterval;
        private readonly BgiYoloPredictor _predictor;

        [BlackboardKey(Access = Access.Read)]
        public BehaviourKeyAccess<ImageRegion> Screenshot { get; private set; } = null!;

        /// <summary>
        /// fish pond
        /// </summary>
        [BlackboardKey(Access = Access.Write)]
        public BehaviourKeyAccess<Fishpond> Fishpond { get; private set; } = null!;

        /// <summary>
        /// List of failed bait selections
        /// A bait type is added once it fails. The number of baits with the same name in the list represents how many times this type has failed.
        /// </summary>
        [BlackboardKey(Access = Access.Read)]
        public BehaviourKeyAccess<List<BaitType>> ChooseBaitFailures { get; private set; } = null!;

        /// <summary>
        /// List of failures when casting the rod without target fish
        /// A bait type is added once it fails. The number of baits with the same name in the list represents how many times this type has failed.
        /// </summary>
        [BlackboardKey(Access = Access.Read)]
        public BehaviourKeyAccess<List<BaitType>> ThrowRodNoBaitFishFailures { get; private set; } = null!;

        [BlackboardKey(Access = Access.Read)]
        public BehaviourKeyAccess<Action<int>> Sleep { get; private set; } = null!;

        private GetFishpond(string name, ILogger logger, BgiYoloPredictor predictor, TimeProvider? timeProvider = null) : base(name)
        {
            this.logger = logger;
            this._predictor = predictor;
            this.timeProvider = timeProvider ?? TimeProvider.System;
        }

        protected override void Initialize()
        {
            logger.LogInformation("Start looking for fish ponds");
        }

        protected async override Task<Status> Update()
        {
            var imageRegion = Screenshot.Get();
            if (detectInterval != null && timeProvider.GetLocalNow() < detectInterval)
            {
                return Status.Running;
            }
            else
            {
                detectInterval = timeProvider.GetLocalNow().AddSeconds(0.5);
            }
            var result = _predictor.Predictor.Detect(imageRegion.CacheImage);
            Debug.WriteLine($"YOLO recognition: {result.Speed}");
            var fishpond = new Fishpond(result, ignoreObtained: true);
            if (fishpond.FishpondRect == default)
            {
                return Status.Running;
            }
            else
            {
                Fishpond.Set(fishpond);

                BaitType[] chooseBaitfailuresIgnoredBaits = ChooseBaitFailures.Exists() ? ChooseBaitFailures.Get().GroupBy(f => f).Where(g => g.Count() >= ChooseBait.MAX_FAILED_TIMES).Select(g => g.Key).ToArray() : [];
                BaitType[] throwRodNoTargetFishfailuresIgnoredBaits = ThrowRodNoBaitFishFailures.Exists() ? ThrowRodNoBaitFishFailures.Get().GroupBy(f => f).Where(g => g.Count() >= LiftRod.MAX_NO_BAIT_FISH_TIMES).Select(g => g.Key).ToArray() : [];

                logger.LogInformation("Locate the fish pond:" + string.Join('、', fishpond.Fishes.GroupBy(f => f.FishType)
                    .Select(g => $"{g.Key.ChineseName}{g.Count()}" + ((chooseBaitfailuresIgnoredBaits.Contains(g.Key.BaitType) || throwRodNoTargetFishfailuresIgnoredBaits.Contains(g.Key.BaitType)) ? "(neglect)" : ""))
                    ));
                int i = 0;
                foreach (var fish in fishpond.Fishes)
                {
                    imageRegion.Derive(fish.Rect).DrawSelf($"{fish.FishType.ChineseName}.{i++}");
                }
                Sleep.Get()(1000);
                imageRegion.DrawingBoard.ClearAll();
                if (Fishpond.Get().Fishes.Any(f =>
                    !chooseBaitfailuresIgnoredBaits.Contains(f.FishType.BaitType)
                    && !throwRodNoTargetFishfailuresIgnoredBaits.Contains(f.FishType.BaitType)))
                {
                    return Status.Success;
                }
                else
                {
                    return Status.Running;
                }
            }
        }
    }

    /// <summary>
    /// Choose bait
    /// </summary>
    public partial class ChooseBait : Behaviour, IScreenshotBehaviour
    {
        private readonly ISystemInfo systemInfo;
        private readonly IInputChannel input;
        private readonly IItemIconRecognizer itemRecognizer;
        private readonly ILogger logger;
        private readonly TimeProvider timeProvider;
        private DateTimeOffset? chooseBaitUIOpenWaitEndTime; // The end time to wait for the bait selection interface to appear and try to find the bait
        public const int MAX_FAILED_TIMES = 2;

        [BlackboardKey(Access = Access.Read)]
        public BehaviourKeyAccess<ImageRegion> Screenshot { get; private set; } = null!;

        /// <summary>
        /// fish pond
        /// </summary>
        [BlackboardKey(Access = Access.Read)]
        public BehaviourKeyAccess<Fishpond> Fishpond { get; private set; } = null!;

        /// <summary>
        /// Selected bait type
        /// </summary>
        [BlackboardKey(Access = Access.Write)]
        public BehaviourKeyAccess<BaitType?> SelectedBait { get; private set; } = null!;

        /// <summary>
        /// List of failed bait selections
        /// A bait type is added once it fails. The number of baits with the same name in the list represents how many times this type has failed.
        /// </summary>
        [BlackboardKey(Access = Access.Write)]
        public BehaviourKeyAccess<List<BaitType>> ChooseBaitFailures { get; private set; } = null!;

        /// <summary>
        /// Whether you are selecting the bait interface?
        /// There is a shadow mask at this time, and OpenCv's image matching will be interfered with
        /// </summary>
        [BlackboardKey(Access = Access.Write)]
        public BehaviourKeyAccess<bool> ChooseBaitUIOpening { get; private set; } = null!;

        [BlackboardKey(Access = Access.Read)]
        public BehaviourKeyAccess<Action<int>> Sleep { get; private set; } = null!;

        private ChooseBait(string name, ILogger logger, ISystemInfo systemInfo, IInputChannel input, IItemIconRecognizer itemRecognizer, TimeProvider? timeProvider = null) : base(name)
        {
            this.logger = logger;
            this.systemInfo = systemInfo;
            this.input = input;
            this.itemRecognizer = itemRecognizer;
            this.timeProvider = timeProvider ?? TimeProvider.System;
        }

        protected async override Task<Status> Update()
        {
            var imageRegion = Screenshot.Get();
            Action<int> sleep = Sleep.Get();

            if (this.Status == Status.Invalid)
            {
                if (SelectedBait.TryGet(out var existingSelectedBait) && Fishpond.Get().Fishes.Any(f => f.FishType.BaitType == existingSelectedBait))    // If you haven’t caught all the fish of that species, there is no need to change the bait.
                {
                    return Status.Success;
                }
                chooseBaitUIOpenWaitEndTime = timeProvider.GetLocalNow().AddSeconds(3);
                logger.LogInformation("Open the bait changing interface");
                ChooseBaitUIOpening.Set(true);
                input.Mouse.RightButtonClick();
                sleep(100);
                input.Mouse.MoveMouseBy(0, 200); // Move the mouse to prevent interference
                sleep(500);
                return Status.Running;
            }

            var fishpond = Fishpond.Get();
            var chooseBaitFailures = ChooseBaitFailures.Exists() ? ChooseBaitFailures.Get() : [];
            var selectedBait = fishpond.Fishes.GroupBy(f => f.FishType.BaitType)
                .Where(b => !chooseBaitFailures.GroupBy(f => f).Where(g => g.Count() >= MAX_FAILED_TIMES).Any(g => g.Key == b.Key))  // It cannot be a bait that has failed twice.
                .OrderByDescending(g => g.Count()).First().Key; // Choose the bait that most fish will eat
            SelectedBait.Set(selectedBait);
            logger.LogInformation("Choose bait {Text}", selectedBait.GetDescription());

            // looking for bait
            var boxAndBaits = FindBait(imageRegion);

            foreach ((Rect box, string? predName) in boxAndBaits)
            {
                if (predName == selectedBait.GetDescription())
                {
                    using ImageRegion resRa = imageRegion.DeriveCrop(box);
                    resRa.Click();
                    sleep(700);
                    // It may be clicked repeatedly, so click to fix the interface.
                    imageRegion.ClickTo((int)(imageRegion.Width * 0.675), (int)(imageRegion.Height / 3d));
                    sleep(200);
                    // Click OK
                    using var ra = imageRegion.Find(new RecognitionObject
                    {
                        Name = "BtnWhiteConfirm",
                        RecognitionType = RecognitionTypes.TemplateMatch,
                        TemplateImageMat = GameTaskManager.LoadAssetImage(@"Common\Element", "btn_white_confirm.png", systemInfo),
                        Use3Channels = true
                    }.InitTemplate());
                    if (ra.IsExist())
                    {
                        ra.Click();
                    }
                    ChooseBaitUIOpening.Set(false);
                    logger.LogInformation("Exit the bait changing interface");
                    sleep(500); // Waiting for interface switching

                    return Status.Success;
                }
            }

            if (timeProvider.GetLocalNow() >= chooseBaitUIOpenWaitEndTime)
            {
                logger.LogWarning("Target bait not found");
                input.Keyboard.KeyPress(VK.VK_ESCAPE);
                ChooseBaitUIOpening.Set(false);
                logger.LogInformation("Exit the bait changing interface");

                if (ChooseBaitFailures.Exists())
                {
                    ChooseBaitFailures.Get().Add(selectedBait);
                }
                else
                {
                    ChooseBaitFailures.Set([selectedBait]);
                }
                if (ChooseBaitFailures.Get().Count(f => f == selectedBait) >= MAX_FAILED_TIMES)
                {
                    logger.LogWarning($"{selectedBait.GetDescription()} will be ignored this time");
                }

                SelectedBait.Set(null);

                return Status.Failure;
            }
            else
            {
                sleep(200);
                return Status.Running;
            }
        }

        public IEnumerable<(Rect, string?)> FindBait(ImageRegion imageRegion1080p)
        {
            using ImageRegion singleRowGrid = imageRegion1080p.DeriveCrop(0.28 * imageRegion1080p.Width, 0.37 * imageRegion1080p.Height, 0.45 * imageRegion1080p.Width, 0.22 * imageRegion1080p.Height);
            using Mat grey = singleRowGrid.SrcMat.CvtColor(ColorConversionCodes.BGR2GRAY);
            using Mat canny = grey.Canny(20, 40);

            Cv2.FindContours(canny, out Point[][] contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple, null);
            contours = contours
                .Where(c =>
                {
                    Rect r = Cv2.BoundingRect(c);
                    if (r.Width < 0.065 * imageRegion1080p.Width * 0.80)   // Remove those that are too small
                    {
                        return false;
                    }
                    if (r.Height == 0)
                    {
                        return false;
                    }
                    return Math.Abs((float)r.Width / r.Height - 0.81) < 0.05; // Filter by shape
                }).ToArray();
            IEnumerable<Rect> boxes = contours.Select(Cv2.BoundingRect);
            foreach (Rect box in boxes)
            {
                using ImageRegion resRa = singleRowGrid.DeriveCrop(box);
                using Mat img125 = resRa.SrcMat.GetGridIcon();
                string? predName = itemRecognizer.Recognize(img125);
                if (predName != null && !availableBaitNames.Contains(predName))
                {
                    predName = null;
                }
                yield return (new Rect(singleRowGrid.X + box.X, singleRowGrid.Y + box.Y, box.Width, box.Height), predName);
            }
        }

        private static readonly FrozenSet<string> availableBaitNames = Enum.GetValues<BaitType>()
            .Select(bt => bt.GetDescription())
            .ToFrozenSet();
    }

    [Obsolete]
    /// <summary>
    /// 《How to Cast a Fly Rod: Step-by-Step Guide for Beginners》：https://hookedonfly.fishing/2024/10/how-to-cast-a-fly-rod/
    /// 《How to Catch Fish》：https://game8.co/games/Genshin-Impact/archives/340798
    /// 《Tutorial/Fishing》：https://genshin-impact.fandom.com/wiki/Tutorial/Fishing
    /// </summary>
    public partial class LiftAndHold : Behaviour, IScreenshotBehaviour
    {
        private readonly ILogger logger;
        private readonly IInputChannel input;

        [BlackboardKey(Access = Access.Read)]
        public BehaviourKeyAccess<ImageRegion> Screenshot { get; private set; } = null!;

        /// <summary>
        /// Whether camera pitch is reset by behavior
        /// After entering fishing mode and after lifting the rod, the pitch of the lens will be reset. The pitch angle must be optimized before performing relevant actions to prevent the fish pond from being blocked by the cliff below.
        /// </summary>
        [BlackboardKey(Access = Access.Write)]
        public BehaviourKeyAccess<bool> PitchReset { get; private set; } = null!;

        /// <summary>
        /// No more fishing
        /// </summary>
        [BlackboardKey(Access = Access.Write)]
        public BehaviourKeyAccess<bool> Abort { get; private set; } = null!;

        private LiftAndHold(string name, ILogger logger, IInputChannel input) : base(name)
        {
            this.logger = logger;
            this.input = input;
        }

        protected override void Initialize()
        {
            input.Mouse.LeftButtonDown();
            PitchReset.Set(true);
            logger.LogInformation("Press and hold to lift the fishing rod");
        }

        protected async override Task<Status> Update()
        {
            // todo This solution is not satisfactory. The bottom layer should be an event listener to record clicks. The bottom layer should expose something similar to the Timer. It should have a method to start recording and a method to get whether it has been clicked from the beginning to the present.
            // But in the final analysis, checking whether the mouse is interfered with is not a necessary method. It would be better to make a highly accurate graphics detection solution to detect which step you are currently at.
            if (!input.IsKeyDown(VK.VK_LBUTTON))
            {
                logger.LogWarning("It is detected that the current left mouse button status does not meet the requirements and may be interfered with. Exit the task.");
                Abort.Set(true);
                return Status.Failure;
            }
            return Status.Running;
        }
    }

    /// <summary>
    /// Raise the fishing rod and aim at the fish
    /// </summary>
    public partial class LiftRod : Behaviour, IScreenshotBehaviour
    {
        private readonly IInputChannel input;
        private readonly ILogger logger;

        /// <summary>
        /// The drawing entry of the running environment where the latest screenshot was taken. The screenshot may have been released during Terminate, so save it separately.
        /// </summary>
        private IMaskWindowDrawingBoard drawingBoard = NullMaskWindowDrawingBoard.Instance;
        private readonly TimeProvider timeProvider;
        private DateTimeOffset? ignoreObtainedEndTime;
        public const int MAX_NO_BAIT_FISH_TIMES = 2;
        private DateTimeOffset? findTargetEndTime;
        private bool foundTarget;
        private readonly BgiYoloPredictor _predictor;

        private int noPlacementTimes; // No hits
        private int noTargetFishTimes; // Number of times without target fish

        [BlackboardKey(Access = Access.Read)]
        public BehaviourKeyAccess<ImageRegion> Screenshot { get; private set; } = null!;

        /// <summary>
        /// fish pond
        /// </summary>
        [BlackboardKey(Access = Access.Write)]
        public BehaviourKeyAccess<Fishpond> Fishpond { get; private set; } = null!;

        /// <summary>
        /// Selected bait type
        /// </summary>
        [BlackboardKey(Access = Access.Write)]
        public BehaviourKeyAccess<BaitType?> SelectedBait { get; private set; } = null!;

        /// <summary>
        /// Is there no landing point for throwing the pole?
        /// </summary>
        [BlackboardKey(Access = Access.Write)]
        public BehaviourKeyAccess<bool> ThrowRodNoTarget { get; private set; } = null!;

        /// <summary>
        /// Number of times without landing point
        /// </summary>
        [BlackboardKey(Access = Access.Write)]
        public BehaviourKeyAccess<int> ThrowRodNoTargetTimes { get; private set; } = null!;

        /// <summary>
        /// Is there no bait suitable for the fish?
        /// </summary>
        [BlackboardKey(Access = Access.Write)]
        public BehaviourKeyAccess<bool> ThrowRodNoBaitFish { get; private set; } = null!;

        /// <summary>
        /// List of failures when casting the rod without target fish
        /// A bait type is added once it fails. The number of baits with the same name in the list represents how many times this type has failed.
        /// </summary>
        [BlackboardKey(Access = Access.Write)]
        public BehaviourKeyAccess<List<BaitType>> ThrowRodNoBaitFishFailures { get; private set; } = null!;

        /// <summary>
        /// Whether camera pitch is reset by behavior
        /// After entering fishing mode and after lifting the rod, the pitch of the lens will be reset. The pitch angle must be optimized before performing relevant actions to prevent the fish pond from being blocked by the cliff below.
        /// </summary>
        [BlackboardKey(Access = Access.Write)]
        public BehaviourKeyAccess<bool> PitchReset { get; private set; } = null!;

        /// <summary>
        /// No more fishing
        /// </summary>
        [BlackboardKey(Access = Access.Write)]
        public BehaviourKeyAccess<bool> Abort { get; private set; } = null!;

        [BlackboardKey(Access = Access.Read)]
        public BehaviourKeyAccess<Action<int>> Sleep { get; private set; } = null!;

        private LiftRod(string name, ILogger logger, IInputChannel input, BgiYoloPredictor predictor, TimeProvider? timeProvider = null) : base(name)
        {
            this.logger = logger;
            this.input = input;
            this._predictor = predictor;
            this.timeProvider = timeProvider ?? TimeProvider.System;
        }

        protected override void Initialize()
        {
            noPlacementTimes = 0;
            noTargetFishTimes = 0;
            ThrowRodNoBaitFish.Set(false);
            ignoreObtainedEndTime = timeProvider.GetLocalNow().AddSeconds(6);
            ThrowRodNoTarget.Set(false);
            findTargetEndTime = timeProvider.GetLocalNow().AddSeconds(5);
            foundTarget = false;
            mouseMoveI *= -1;
            mouseMoveR = 0d;

            input.Mouse.LeftButtonDown();
            PitchReset.Set(true);
            logger.LogInformation("Press and hold to lift the fishing rod");
        }

        protected override void Terminate(Status newStatus)
        {
            drawingBoard.Clear("Target");
            drawingBoard.Clear("Fish");
        }

        /// <summary>
        /// current fish
        /// </summary>
        public OneFish? currentFish { get; private set; }

        private int mouseMoveI = 1; // Initial direction control parameters for moving the perspective up and down
        private double mouseMoveR; // Switching frequency control parameters for moving the viewing angle up and down

        protected async override Task<Status> Update()
        {
            var imageRegion = Screenshot.Get();
            drawingBoard = imageRegion.DrawingBoard;
            Action<int> sleep = Sleep.Get();

            // Find the bait landing spot
            var result = _predictor.Predictor.Detect(imageRegion.CacheImage);
            Debug.WriteLine($"YOLOv8 recognition: {result.Speed}");
            var fishpond = new Fishpond(result, includeTarget: timeProvider.GetLocalNow() <= ignoreObtainedEndTime);
            Fishpond.Set(fishpond);
            Random _rd = new();
            if (fishpond.TargetRect == null || fishpond.TargetRect == default)
            {
                if (!foundTarget)
                {
                    if (timeProvider.GetLocalNow() <= findTargetEndTime)
                    {
                        // Move the viewing angle up and down to see the landing point
                        mouseMoveR += Math.PI / 16d;
                        input.Mouse.MoveMouseBy(0, mouseMoveI * 80 * Math.Sign(Math.Cos(mouseMoveR)));
                        sleep(100);
                        return Status.Running;
                    }
                    else
                    {
                        logger.LogInformation("Failed to lift the fishing rod and never found the landing point.");

                        ThrowRodNoTarget.Set(true);
                        ThrowRodNoTargetTimes.TryGet(out int throwRodNoTargetTimes);
                        ThrowRodNoTargetTimes.Set(throwRodNoTargetTimes + 1);
                        if (ThrowRodNoTargetTimes.Get() > 2)
                        {
                            logger.LogWarning("The landing point has not been found too many times. The current position may not have a good view. Exit.");
                            Abort.Set(true);
                        }

                        return Status.Failure;
                    }
                }

                noPlacementTimes++;
                sleep(50);
                Debug.WriteLine($"The bait landing point was not found {noPlacementTimes} times");

                var cX = imageRegion.CacheImage.Width / 2;
                var cY = imageRegion.CacheImage.Height / 2;
                var rdX = _rd.Next(0, imageRegion.CacheImage.Width);
                var rdY = _rd.Next(0, imageRegion.CacheImage.Height);

                var moveX = 100 * (cX - rdX) / imageRegion.CacheImage.Width;
                var moveY = 100 * (cY - rdY) / imageRegion.CacheImage.Height;

                input.Mouse.MoveMouseBy(moveX, moveY);

                if (noPlacementTimes > 25)
                {
                    logger.LogInformation("Lost the bait landing point during the process, try again");
                    return Status.Failure;
                }

                return Status.Running;
            }
            else
            {
                foundTarget = true;
            }

            Rect fishpondTargetRect = (Rect)fishpond.TargetRect;

            // Find the fish closest to the landing point
            currentFish = null;
            var throwRodNoBaitFishFailures = ThrowRodNoBaitFishFailures.Exists() ? ThrowRodNoBaitFishFailures.Get() : [];
            BaitType[] ignoredBaits = throwRodNoBaitFishFailures.GroupBy(f => f).Where(g => g.Count() >= MAX_NO_BAIT_FISH_TIMES).Select(g => g.Key).ToArray();
            var selectedBait = SelectedBait.Get();
            var list = fishpond.Fishes
                .Where(f => !ignoredBaits.Contains(f.FishType.BaitType))   // It cannot be a bait that has failed twice;
                .Where(f => f.FishType.BaitType == selectedBait).OrderByDescending(f => f.Confidence)
                .ToList();
            if (list.Count > 0)
            {
                currentFish = list.OrderBy(f => f.Rect.GetCenterPoint().DistanceTo(fishpond.TargetRect.Value.GetCenterPoint())).ThenByDescending(fish => fish.Confidence).First();
            }

            if (currentFish == null)
            {
                Debug.WriteLine("Suitable for fish without bait");
                noTargetFishTimes++;

                if (noTargetFishTimes > 10)
                {
                    // No suitable fish found for bait, please reselect bait.
                    ThrowRodNoBaitFish.Set(true);
                    if (selectedBait == null)
                    {
                        throw new NullReferenceException();
                    }
                    if (ThrowRodNoBaitFishFailures.Exists())
                    {
                        ThrowRodNoBaitFishFailures.Get().Add(selectedBait.Value);
                    }
                    else
                    {
                        ThrowRodNoBaitFishFailures.Set([selectedBait.Value]);
                    }
                    if (ThrowRodNoBaitFishFailures.Get().Count(f => f == selectedBait) >= MAX_NO_BAIT_FISH_TIMES)
                    {
                        logger.LogWarning("{bait} will be ignored this time", selectedBait.GetDescription());
                    }

                    SelectedBait.Set(null);
                    logger.LogInformation("No bait found for fish");

                    return Status.Failure;
                }

                return Status.Running;
            }
            else
            {
                noTargetFishTimes = 0;
                imageRegion.DrawRect(fishpondTargetRect, "Target", System.Drawing.Pens.White);
                imageRegion.Derive(currentFish.Rect).DrawSelf("Fish");

                // drawContent.PutRect("Target", fishpond.TargetRect.ToRectDrawable());
                // drawContent.PutRect("Fish", currentFish.Rect.ToRectDrawable());

                // Casting Techniques from HutaoFisher
                var rod = fishpondTargetRect;
                var fish = currentFish.Rect;
                if (ScaleMax1080PCaptureRect == default)  // Configurations such as todo can be injected and placed together with SystemInfo.ScaleMax1080PCaptureRect
                {
                    if (imageRegion.Width > 1920)
                    {
                        var scale = imageRegion.Width / 1920d;
                        ScaleMax1080PCaptureRect = new Rect(imageRegion.X, imageRegion.Y, 1920, (int)(imageRegion.Height / scale));
                    }
                    else
                    {
                        ScaleMax1080PCaptureRect = new Rect(imageRegion.X, imageRegion.Y, imageRegion.Width, imageRegion.Height);
                    }
                }
                var dx = NormalizeXTo1024(fish.Left + fish.Right - rod.Left - rod.Right) / 2.0;
                var dy = NormalizeYTo576(fish.Top + fish.Bottom - rod.Top - rod.Bottom) / 2.0;
                var dl = Math.Sqrt(dx * dx + dy * dy);
                //logger.LogInformation("dl = {dl}", dl);

                RodInput rodInput = new RodInput
                {
                    rod_x1 = NormalizeXTo1024(rod.Left),
                    rod_x2 = NormalizeXTo1024(rod.Right),
                    rod_y1 = NormalizeYTo576(rod.Top),
                    rod_y2 = NormalizeYTo576(rod.Bottom),
                    fish_x1 = NormalizeXTo1024(fish.Left),
                    fish_x2 = NormalizeXTo1024(fish.Right),
                    fish_y1 = NormalizeYTo576(fish.Top),
                    fish_y2 = NormalizeYTo576(fish.Bottom),
                    fish_label = BigFishType.GetIndex(currentFish.FishType)
                };
                int state = new RodNet().GetRodState(rodInput);

                // If hutao fishing has not been updated for the time being and an error is reported, you can use this paragraph first to make do.
                //int state;
                //System.Drawing.Rectangle rod3XRectangle = new System.Drawing.Rectangle(rod.Left - rod.Width, rod.Top - rod.Height, rod.Width * 3, rod.Height * 3);
                //System.Drawing.Rectangle rod5XRectangle = new System.Drawing.Rectangle(rod.Left - rod.Width * 2, rod.Top - rod.Height * 2, rod.Width * 5, rod.Height * 5);
                //System.Drawing.Rectangle fishRectangle = new System.Drawing.Rectangle(fish.Left, fish.Top, fish.Width, fish.Height);
                //if (rod3XRectangle.IntersectsWith(fishRectangle))
                //{
                //    state = 1;
                //}
                //else if (rod5XRectangle.IntersectsWith(fishRectangle))
                //{
                //    state = 0;
                //}
                //else
                //{
                //    state = 2;
                //}

                if (state == -1)
                {
                    // Failed to move mouse randomly
                    var cX = imageRegion.CacheImage.Width / 2;
                    var cY = imageRegion.CacheImage.Height / 2;
                    var rdX = _rd.Next(0, imageRegion.CacheImage.Width);
                    var rdY = _rd.Next(0, imageRegion.CacheImage.Height);

                    var moveX = 100 * (cX - rdX) / imageRegion.CacheImage.Width;
                    var moveY = 100 * (cY - rdY) / imageRegion.CacheImage.Height;

                    logger.LogInformation("Failed Random move {DX}, {DY}", moveX, moveY);
                    input.Mouse.MoveMouseBy(moveX, moveY);
                }
                else if (state == 0)
                {
                    // successful cast
                    logger.LogInformation("Try fishing for {Text}", currentFish.FishType.ChineseName);
                    return Status.Success;
                }
                else if (state == 1)
                {
                    // too close
                    // set a minimum step
                    dx = dx / dl * 30;
                    dy = dy / dl * 30;
                    // _logger.LogInformation("Too close moving {DX}, {DY}", dx, dy);
                    input.Mouse.MoveMouseBy((int)(-dx / 1.5), (int)(-dy * 1.5));
                }
                else if (state == 2)
                {
                    // too far
                    // _logger.LogInformation("Too far moving {DX}, {DY}", dx, dy);
                    input.Mouse.MoveMouseBy((int)(dx / 1.5), (int)(dy * 1.5));
                }
                sleep((int)dl);
                return Status.Running;
            }
        }

        private Rect ScaleMax1080PCaptureRect { get; set; }

        private double NormalizeXTo1024(int x)
        {
            return x * 1.0 / ScaleMax1080PCaptureRect.Width * 1024;
        }

        private double NormalizeYTo576(int y)
        {
            return y * 1.0 / ScaleMax1080PCaptureRect.Height * 576;
        }
    }

    /// <summary>
    /// Throwing rod
    /// <para>The pole cannot be closed immediately after being thrown, and may be rebounded, so it is regarded as running when it is stuck in the air</para>
    /// </summary>
    public partial class Cast : Behaviour, IScreenshotBehaviour
    {
        private readonly ILogger logger;
        private readonly IInputChannel input;
        private readonly TimeProvider timeProvider;

        private DateTimeOffset? castDelay;

        [BlackboardKey(Access = Access.Read)]
        public BehaviourKeyAccess<ImageRegion> Screenshot { get; private set; } = null!;

        private Cast(string name, ILogger logger, IInputChannel input, TimeProvider? timeProvider = null) : base(name)
        {
            this.logger = logger;
            this.input = input;
            this.timeProvider = timeProvider ?? TimeProvider.System;
        }

        protected override void Initialize()
        {
            castDelay = null;
        }

        protected async override Task<Status> Update()
        {
            if (castDelay == null)
            {
                logger.LogInformation("Throwing rod");
                input.Mouse.LeftButtonUp();
                castDelay = timeProvider.GetLocalNow();
                return Status.Running;
            }
            else if ((timeProvider.GetLocalNow() - castDelay.Value).TotalSeconds < 2)
            {
                return Status.Running;
            }

            return Status.Success;
        }
    }

    /// <summary>
    /// Check casting results
    /// </summary>
    public partial class CheckThrowRod : Behaviour, IScreenshotBehaviour
    {
        private readonly ILogger logger;
        private readonly TimeProvider timeProvider;
        private DateTimeOffset? timeDelay;
        private bool hasChecked;

        [BlackboardKey(Access = Access.Read)]
        public BehaviourKeyAccess<ImageRegion> Screenshot { get; private set; } = null!;

        private CheckThrowRod(string name, ILogger logger, TimeProvider? timeProvider = null) : base(name)
        {
            this.logger = logger;
            this.timeProvider = timeProvider ?? TimeProvider.System;
        }

        protected override void Initialize()
        {
            timeDelay = timeProvider.GetLocalNow().AddSeconds(3);
            hasChecked = false;
        }

        protected async override Task<Status> Update()
        {
            var imageRegion = Screenshot.Get();

            if (timeProvider.GetLocalNow() < timeDelay || hasChecked)
            {
                return Status.Running;
            }

            using Region btnRectArea = imageRegion.Find(RecognitionAssets.Get("AutoFishing", "BaitButton", imageRegion));
            if (btnRectArea.IsEmpty())
            {
                hasChecked = true;
                return Status.Running;
            }
            else
            {
                logger.LogInformation("Failed to cast");
                return Status.Failure;
            }
        }
    }

    /// <summary>
    /// Hook timeout check
    /// <para>It has a built-in mechanism that closes the pole first and then fails after a certain period of delay. Cooperating with CheckFishBite in parallel, you can avoid timeout and hook collision</para>
    /// </summary>
    public partial class FishBiteTimeout : Behaviour, IScreenshotBehaviour
    {
        private readonly ILogger logger;
        private readonly IInputChannel input;
        private readonly TimeProvider timeProvider;
        private DateTimeOffset? waitFishBiteTimeout;
        private readonly int seconds;
        public bool leftButtonClicked;

        [BlackboardKey(Access = Access.Read)]
        public BehaviourKeyAccess<ImageRegion> Screenshot { get; private set; } = null!;

        private FishBiteTimeout(string name, int seconds, ILogger logger, IInputChannel input, TimeProvider? timeProvider = null) : base(name)
        {
            this.logger = logger;
            this.seconds = seconds;
            this.input = input;
            this.timeProvider = timeProvider ?? TimeProvider.System;
        }

        protected override void Initialize()
        {
            waitFishBiteTimeout = timeProvider.GetLocalNow().AddSeconds(seconds);
            leftButtonClicked = false;
        }

        protected async override Task<Status> Update()
        {
            if (timeProvider.GetLocalNow() >= waitFishBiteTimeout)
            {
                if (leftButtonClicked)
                {
                    logger.LogInformation($"Finish successfully");

                    return Status.Failure;
                }
                else
                {
                    logger.LogInformation($"{seconds}No bite for {seconds}seconds, this round ends");
                    leftButtonClicked = true;
                    input.Mouse.LeftButtonClick();
                    waitFishBiteTimeout = timeProvider.GetLocalNow().AddSeconds(2);
                    return Status.Running;
                }
            }
            else
            {
                return Status.Running;
            }
        }
    }

    /// <summary>
    /// Check pole lifting results
    /// </summary>
    public partial class CheckRaiseHook : Behaviour, IScreenshotBehaviour
    {
        private readonly ILogger logger;
        private readonly TimeProvider timeProvider;
        private DateTimeOffset? timeDelay;
        private bool hasChecked;

        [BlackboardKey(Access = Access.Read)]
        public BehaviourKeyAccess<ImageRegion> Screenshot { get; private set; } = null!;

        /// <summary>
        /// Check pole lifting results
        /// Fails if the rod lift button is still found
        /// </summary>
        private CheckRaiseHook(string name, ILogger logger, TimeProvider? timeProvider = null) : base(name)
        {
            this.logger = logger;
            this.timeProvider = timeProvider ?? TimeProvider.System;
        }

        protected override void Initialize()
        {
            timeDelay = timeProvider.GetLocalNow().AddSeconds(3);
            hasChecked = false;
        }

        protected async override Task<Status> Update()
        {
            var imageRegion = Screenshot.Get();

            if (timeProvider.GetLocalNow() < timeDelay || hasChecked)
            {
                return Status.Running;
            }

            using Region btnRectArea = imageRegion.Find(RecognitionAssets.Get("AutoFishing", "WaitBiteButton", imageRegion));
            if (btnRectArea.IsEmpty())
            {
                hasChecked = true;
                return Status.Running;
            }
            else
            {
                logger.LogInformation("Failed to lift pole");
                return Status.Failure;
            }
        }
    }

    /// <summary>
    /// Check if the hook bites
    /// </summary>
    public partial class CheckFishBite : Behaviour, IScreenshotBehaviour
    {
        private readonly ILogger logger;
        private readonly IOcrService ocrService;
        private readonly string getABiteLocalizedString;

        [BlackboardKey(Access = Access.Read)]
        public BehaviourKeyAccess<ImageRegion> Screenshot { get; private set; } = null!;

        private CheckFishBite(string name, ILogger logger, IOcrService ocrService, CultureInfo? cultureInfo = null) : base(name)
        {
            this.logger = logger;
            this.ocrService = ocrService;
            this.getABiteLocalizedString = GameTextService.Instance.Get(GameTextKeys.Fishing.Bite, cultureInfo?.Name ?? GameTextService.BaseLanguage);
        }

        protected override void Initialize()
        {
            logger.LogInformation("Rod lifting recognition starts");
        }

        protected async override Task<Status> Update()
        {
            var imageRegion = Screenshot.Get();

            // The automatically recognized fishing frame extends down to the middle of the screen
            //var liftingWordsAreaRect = new Rect(fishBoxRect.X, fishBoxRect.Y + fishBoxRect.Height * 2,
            //    fishBoxRect.Width, imageRegion.CaptureRectArea.SrcMat.Height / 2 - fishBoxRect.Y - fishBoxRect.Height * 5);
            // The upper half of the screen and the middle 1/2 area
            var liftingWordsAreaRect = new Rect(imageRegion.SrcMat.Width / 3, 0, imageRegion.SrcMat.Width / 3,
                imageRegion.SrcMat.Height / 2);
            //VisionContext.Instance().DrawContent.PutRect("liftingWordsAreaRect", liftingWordsAreaRect.ToRectDrawable(new Pen(Color.Cyan, 2)));
            using var wordCaptureMat = new Mat(imageRegion.SrcMat, liftingWordsAreaRect);
            var currentBiteWordsTips = AutoFishingImageRecognition.MatchFishBiteWords(wordCaptureMat, liftingWordsAreaRect);
            if (currentBiteWordsTips != null)
            {
                // VisionContext.Instance().DrawContent.PutRect("FishBiteTips",
                //     currentBiteWordsTips
                //         .ToWindowsRectangleOffset(liftingWordsAreaRect.X, liftingWordsAreaRect.Y)
                //         .ToRectDrawable());
                using var tipsRa = imageRegion.Derive((Rect)currentBiteWordsTips + liftingWordsAreaRect.Location);
                tipsRa.DrawSelf("FishBiteTips");

                return RaiseRod("block of text", imageRegion.DrawingBoard);
            }

            // Image pole lifting judgment
            using var liftRodButtonRa = imageRegion.Find(RecognitionAssets.Get("AutoFishing", "LiftRodButton", imageRegion));
            if (!liftRodButtonRa.IsEmpty())
            {
                return RaiseRod("image recognition", imageRegion.DrawingBoard);
            }

            // OCR rod lifting judgment
            var text = ocrService.Ocr(wordCaptureMat);

            if (!string.IsNullOrEmpty(text) && StringUtils.RemoveAllSpace(text).Contains(this.getABiteLocalizedString))
            {
                return RaiseRod("OCR", imageRegion.DrawingBoard);
            }

            return Status.Running;
        }

        private Status RaiseRod(string method, IMaskWindowDrawingBoard drawingBoard)
        {
            logger.LogInformation(@"┌------------------------┐");
            logger.LogInformation("Lift pole identification=>{m}", method);
            drawingBoard.Clear("FishBiteTips");
            return Status.Success;
        }
    }

    /// <summary>
    /// Lift the rod, regardless of whether the hook is bitten or not.
    /// <para>If the hook or bite icon is not found after a certain period of time, the operation will be successful without any operation</para>
    /// </summary>
    public partial class RaiseHook : Behaviour, IScreenshotBehaviour
    {
        private readonly ILogger logger;
        private readonly IInputChannel input;
        private readonly TimeProvider timeProvider;

        /// <summary>
        /// After lifting the rod, delay this time before returning success
        /// </summary>
        private DateTimeOffset? raiseHookDelay;

        /// <summary>
        /// Try to find the icon and lift the pole during this time
        /// </summary>
        private DateTimeOffset? raiseHookTimeout;

        [BlackboardKey(Access = Access.Read)]
        public BehaviourKeyAccess<ImageRegion> Screenshot { get; private set; } = null!;

        private RaiseHook(string name, ILogger logger, IInputChannel input, TimeProvider? timeProvider = null) : base(name)
        {
            this.logger = logger;
            this.input = input;
            this.timeProvider = timeProvider ?? TimeProvider.System;
        }

        protected override void Initialize()
        {
            raiseHookDelay = null;
            raiseHookTimeout = timeProvider.GetLocalNow().AddSeconds(2);
        }

        protected async override Task<Status> Update()
        {
            if (timeProvider.GetLocalNow() < raiseHookTimeout && raiseHookDelay == null)
            {
                var imageRegion = Screenshot.Get();

                using Region waitBiteButton = imageRegion.Find(RecognitionAssets.Get("AutoFishing", "WaitBiteButton", imageRegion));
                using Region liftRodButton = imageRegion.Find(RecognitionAssets.Get("AutoFishing", "LiftRodButton", imageRegion));
                if (!(waitBiteButton.IsEmpty() && liftRodButton.IsEmpty()))
                {
                    logger.LogInformation("lift pole");
                    input.Mouse.LeftButtonClick();
                    raiseHookDelay = timeProvider.GetLocalNow().AddSeconds(0.8);
                }

                return Status.Running;
            }
            else if (raiseHookDelay != null && timeProvider.GetLocalNow() < raiseHookDelay.Value)
            {
                return Status.Running;
            }

            return Status.Success;
        }
    }

    /// <summary>
    /// When entering the fishing interface, first try to obtain the location of the fishing box.
    /// </summary>
    public partial class GetFishBoxArea : Behaviour, IScreenshotBehaviour
    {
        private readonly ILogger logger;
        private readonly TimeProvider timeProvider;
        private DateTimeOffset? waitFishBoxAppearEndTime;
        private readonly bool saveScreenshotOnError;

        /// <summary>
        /// Saving service for error screenshots. When it is null, even if error screenshot is enabled, it will not be saved.
        /// </summary>
        private readonly GameScreenshotService? screenshots;

        [BlackboardKey(Access = Access.Read)]
        public BehaviourKeyAccess<ImageRegion> Screenshot { get; private set; } = null!;

        /// <summary>
        /// Identification box for pull bar position
        /// </summary>
        [BlackboardKey(Access = Access.Write)]
        public BehaviourKeyAccess<Rect> FishBoxRect { get; private set; } = null!;

        private GetFishBoxArea(string name, ILogger logger, bool saveScreenshotOnError, TimeProvider? timeProvider = null, GameScreenshotService? screenshots = null) : base(name)
        {
            this.logger = logger;
            this.saveScreenshotOnError = saveScreenshotOnError;
            this.timeProvider = timeProvider ?? TimeProvider.System;
            this.screenshots = screenshots;
        }

        protected override void Initialize()
        {
            logger.LogInformation("Fishing frame recognition begins");
            waitFishBoxAppearEndTime = timeProvider.GetLocalNow().AddSeconds(5);
        }

        protected async override Task<Status> Update()
        {
            var imageRegion = Screenshot.Get();

            if (timeProvider.GetLocalNow() > waitFishBoxAppearEndTime)
            {
                logger.LogInformation("Fishing frame recognition failed");
                return Status.Failure;
            }

            using var topMat = new Mat(imageRegion.SrcMat, new Rect(0, 0, imageRegion.Width, imageRegion.Height / 2));

            var rects = AutoFishingImageRecognition.GetFishBarRect(topMat);
            if (rects != null && rects.Count == 2)
            {
                Rect _cur, _right;
                if (Math.Abs(rects[0].Height - rects[1].Height) > 10)
                {
                    if (saveScreenshotOnError)
                    {
                        screenshots?.Save(imageRegion.SrcMat, $"{DateTime.Now:yyyyMMddHHmmssfff}_{this.GetType().Name}_Error.png");
                    }
                    logger.LogError("The height difference between the two rectangles is too large and the fishing frame is not recognized.");
                    return Status.Running;
                }

                if (rects[0].Width < rects[1].Width)
                {
                    _cur = rects[0];
                    _right = rects[1];
                }
                else
                {
                    _cur = rects[1];
                    _right = rects[0];
                }

                if (_right.X < _cur.X // cur is the cursor position. In the initial state, cur must be on the left side of the right
                    || _cur.Width > _right.Width // right must be wider than cur
                    || _cur.X + _cur.Width > topMat.Width / 2 // cur must be on the left side of the screen
                    || _cur.X + _cur.Width > _right.X - _right.Width / 2 // cur must be on the left side of right + half the width of right
                    || _cur.X + _cur.Width > topMat.Width / 2 - _right.Width // cur must be on the left side of the center axis of the screen minus the width of the entire right
                   )
                {
                    return Status.Running;
                }

                int hExtra = _cur.Height, vExtra = _cur.Height / 4;
                {
                    int rx = _cur.X - hExtra;
                    int ry = _cur.Y - vExtra;
                    int rw = (topMat.Width / 2 - _cur.X) * 2 + hExtra * 2;
                    int rh = _cur.Height + vExtra * 2;
                    var rect = new Rect(rx, ry, rw, rh).ClampTo(imageRegion.SrcMat);
                    FishBoxRect.Set(rect);
                }
                using var boxRa = imageRegion.Derive(FishBoxRect.Get());
                boxRa.DrawSelf("FishBox", System.Drawing.Pens.LightPink);
                logger.LogInformation("Fishing frame recognized");
                return Status.Success;
            }

            return Status.Running;
        }
    }

    /// <summary>
    /// pimp
    /// </summary>
    public partial class Fishing : Behaviour, IScreenshotBehaviour
    {
        private readonly IInputChannel input;
        private readonly ILogger logger;
        private readonly TimeProvider timeProvider;
        private DateTimeOffset? noDetectionDuringTime;
        private readonly bool saveScreenshotOnError;

        /// <summary>
        /// Saving service for error screenshots. When it is null, even if error screenshot is enabled, it will not be saved.
        /// </summary>
        private readonly GameScreenshotService? screenshots;

        [BlackboardKey(Access = Access.Read)]
        public BehaviourKeyAccess<ImageRegion> Screenshot { get; private set; } = null!;

        /// <summary>
        /// Identification box for pull bar position
        /// </summary>
        [BlackboardKey(Access = Access.Read)]
        public BehaviourKeyAccess<Rect> FishBoxRect { get; private set; } = null!;

        private Fishing(string name, ILogger logger, bool saveScreenshotOnError, IInputChannel input, TimeProvider? timeProvider = null, GameScreenshotService? screenshots = null) : base(name)
        {
            this.logger = logger;
            this.saveScreenshotOnError = saveScreenshotOnError;
            this.input = input;
            this.timeProvider = timeProvider ?? TimeProvider.System;
            this.screenshots = screenshots;
        }

        protected override void Initialize()
        {
            logger.LogInformation("Pulling begins");
        }

        private MOUSEEVENTF _prevMouseEvent = MOUSEEVENTF.MOUSEEVENTF_LEFTUP;

        protected async override Task<Status> Update()
        {
            var imageRegion = Screenshot.Get();

            using var fishBarMat = new Mat(imageRegion.SrcMat, FishBoxRect.Get());
            var rects = AutoFishingImageRecognition.GetFishBarRect(fishBarMat);
            if (rects != null && rects.Count > 0)
            {
                // More than 3 rectangles are abnormal. Take the three rectangles with the highest heights for identification.
                if (rects.Count > 3)
                {
                    if (saveScreenshotOnError)
                    {
                        screenshots?.Save(imageRegion.SrcMat, $"{DateTime.Now:yyyyMMddHHmmssfff}_{this.GetType().Name}_Error.png");
                    }
                    logger.LogError("If more than 3 rectangles are identified, take the top three");
                    rects.Sort((a, b) => b.Height.CompareTo(a.Height));
                    rects.RemoveRange(3, rects.Count - 3);
                }

                //Debug.WriteLine($"{rects.Count} rectangles recognized");
                if (rects.Count == 2)
                {
                    // When the cursor rectangle is not within the range or is exactly at both ends of the range, only two rectangles will be detected.
                    Rect _cursor, _target;
                    if (rects[0].Width < rects[1].Width)
                    {
                        _cursor = rects[0];
                        _target = rects[1];
                    }
                    else
                    {
                        _cursor = rects[1];
                        _target = rects[0];
                    }
                    if (_target.Width < _cursor.Width * 10) // Exception: When the target rectangle is obviously not long enough, it is considered an invalid detection and no action is taken.
                    {
                        return Status.Running;
                    }

                    PutRects(imageRegion, _target, _cursor, new Rect());

                    if (_cursor.X < _target.X)
                    {
                        if (_prevMouseEvent != MOUSEEVENTF.MOUSEEVENTF_LEFTDOWN)
                        {
                            input.Mouse.LeftButtonDown();
                            //input.PostMessage(TaskContext.Instance().GameHandle).LeftButtonDown();
                            _prevMouseEvent = MOUSEEVENTF.MOUSEEVENTF_LEFTDOWN;
                            //Debug.WriteLine("Not enough progress, left button pressed");
                        }
                    }
                    else
                    {
                        if (_prevMouseEvent == MOUSEEVENTF.MOUSEEVENTF_LEFTDOWN)
                        {
                            input.Mouse.LeftButtonUp();
                            //input.PostMessage(TaskContext.Instance().GameHandle).LeftButtonUp();
                            _prevMouseEvent = MOUSEEVENTF.MOUSEEVENTF_LEFTUP;
                            //Debug.WriteLine("Progress exceeded, release the left button");
                        }
                    }
                }
                else if (rects.Count == 3)
                {
                    // The cursor rectangle will detect three rectangles in the interval, that is, the target interval is divided into the left half and the right half by the cursor.
                    Rect _cursor, _left, _right;
                    rects.Sort((a, b) => a.X.CompareTo(b.X));
                    _left = rects[0];
                    _cursor = rects[1];
                    _right = rects[2];
                    PutRects(imageRegion, _left, _cursor, _right);

                    if (_right.X + _right.Width - (_cursor.X + _cursor.Width) <= _cursor.X - _left.X)
                    {
                        if (_prevMouseEvent == MOUSEEVENTF.MOUSEEVENTF_LEFTDOWN)
                        {
                            input.Mouse.LeftButtonUp();
                            //input.PostMessage(TaskContext.Instance().GameHandle).LeftButtonUp();
                            _prevMouseEvent = MOUSEEVENTF.MOUSEEVENTF_LEFTUP;
                            //Debug.WriteLine("Enter the middle of the box and release the left button");
                        }
                    }
                    else
                    {
                        if (_prevMouseEvent != MOUSEEVENTF.MOUSEEVENTF_LEFTDOWN)
                        {
                            input.Mouse.LeftButtonDown();
                            //input.PostMessage(TaskContext.Instance().GameHandle).LeftButtonDown();
                            _prevMouseEvent = MOUSEEVENTF.MOUSEEVENTF_LEFTDOWN;
                            //Debug.WriteLine("Left click before reaching the middle of the box");
                        }
                    }
                }
                else
                {
                    PutRects(imageRegion, new Rect(), new Rect(), new Rect());
                }
            }
            else
            {
                PutRects(imageRegion, new Rect(), new Rect(), new Rect());

                if (noDetectionDuringTime == null)
                {
                    noDetectionDuringTime = timeProvider.GetLocalNow().AddSeconds(1);
                    return Status.Running;
                }
                else if (timeProvider.GetLocalNow() < noDetectionDuringTime)
                {
                    return Status.Running;
                }

                // Fishing is considered complete if there is no rectangle
                imageRegion.DrawingBoard.Clear("FishBox");
                _prevMouseEvent = MOUSEEVENTF.MOUSEEVENTF_LEFTUP;
                logger.LogInformation("Pulling over");
                logger.LogInformation(@"└------------------------┘");

                // Make sure the mouse is released
                input.Mouse.LeftButtonUp();


                return Status.Success;
            }


            noDetectionDuringTime = null;
            return Status.Running;
        }

        private void PutRects(ImageRegion imageRegion, Rect left, Rect cur, Rect right)
        {
            //var list = new List<RectDrawable>
            //{
            //    left.ToWindowsRectangleOffset(_fishBoxRect.X, _fishBoxRect.Y).ToRectDrawable(System.Drawing.Pens.Red),
            //    cur.ToWindowsRectangleOffset(_fishBoxRect.X, _fishBoxRect.Y).ToRectDrawable(System.Drawing.Pens.Red),
            //    right.ToWindowsRectangleOffset(_fishBoxRect.X, _fishBoxRect.Y).ToRectDrawable(System.Drawing.Pens.Red)
            //};
            using var fishBoxRa = imageRegion.Derive(FishBoxRect.Get());
            var list = new List<MaskWindowDrawingRect>
                {
                    fishBoxRa.ToMaskWindowDrawingRect(left, System.Drawing.Pens.Red),
                    fishBoxRa.ToMaskWindowDrawingRect(cur, System.Drawing.Pens.Red),
                    fishBoxRa.ToMaskWindowDrawingRect(right, System.Drawing.Pens.Red),
                }.Where(r => r.Bounds.Height != 0).ToList();
            imageRegion.DrawingBoard.Set("FishingBarAll", list);
        }
    }

    /// <summary>
    /// If the perspective has been reset by other actions, adjust the perspective to look down.
    /// </summary>
    public partial class MoveViewpointDown : Behaviour, IScreenshotBehaviour
    {
        private readonly ILogger logger;
        private readonly IInputChannel input;

        [BlackboardKey(Access = Access.Read)]
        public BehaviourKeyAccess<ImageRegion> Screenshot { get; private set; } = null!;

        /// <summary>
        /// Whether camera pitch is reset by behavior
        /// After entering fishing mode and after lifting the rod, the pitch of the lens will be reset. The pitch angle must be optimized before performing relevant actions to prevent the fish pond from being blocked by the cliff below.
        /// </summary>
        [BlackboardKey(Access = Access.Write)]
        public BehaviourKeyAccess<bool> PitchReset { get; private set; } = null!;

        [BlackboardKey(Access = Access.Read)]
        public BehaviourKeyAccess<Action<int>> Sleep { get; private set; } = null!;

        private MoveViewpointDown(string name, ILogger logger, IInputChannel input) : base(name)
        {
            this.logger = logger;
            this.input = input;
        }

        protected async override Task<Status> Update()
        {
            if (!PitchReset.Exists() || PitchReset.Get())
            {
                logger.LogInformation("Adjust the viewing angle to look down");
                PitchReset.Set(false);
                // Move the viewing angle downward to see fish easily
                input.Mouse.MoveMouseBy(0, 500);
                Sleep.Get()(100);
                return Status.Running;
            }
            return Status.Success;
        }
    }

    /// <summary>
    /// Check the initial state of starting to catch a fish
    /// </summary>
    public partial class CheckInitalState : Behaviour, IScreenshotBehaviour
    {
        private readonly ILogger logger;
        private readonly IInputChannel input;
        private readonly TimeProvider timeProvider;
        private DateTimeOffset? moveMouseInterval;

        [BlackboardKey(Access = Access.Read)]
        public BehaviourKeyAccess<ImageRegion> Screenshot { get; private set; } = null!;

        private CheckInitalState(string name, ILogger logger, IInputChannel input, TimeProvider? timeProvider = null) : base(name)
        {
            this.logger = logger;
            this.input = input;
            this.timeProvider = timeProvider ?? TimeProvider.System;
        }

        protected override void Initialize()
        {
            logger.LogInformation("Start looking for bait change icon");
            theta = 0d;
        }

        private double theta;

        protected async override Task<Status> Update()
        {
            var imageRegion = Screenshot.Get();

            using Region btnRectArea = imageRegion.Find(RecognitionAssets.Get("AutoFishing", "BaitButton", imageRegion));
            if (btnRectArea.IsEmpty())
            {
                if (moveMouseInterval == null || timeProvider.GetLocalNow() > moveMouseInterval)
                {
                    theta += Math.PI / 10;
                    double rho = 10 + 2 * theta;
                    double x = rho * Math.Cos(theta);
                    double y = rho * Math.Sin(theta);

                    input.Mouse.MoveMouseBy((int)x, (int)y);
                    moveMouseInterval = timeProvider.GetLocalNow().AddSeconds(0.1);
                }
                return Status.Running;
            }
            else
            {
                logger.LogInformation("Find the bait change icon");
                return Status.Success;
            }
        }
    }
}
