using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Recognition.ONNX;
using BetterGenshinImpact.GameTask.AutoFishing.Model;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Helpers.Extensions;
using BetterGenshinImpact.Core.Mask;
using Compunet.YoloSharp;
using CsTrees;
using CsTrees.Blackboard;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.GameTask.I18n;
using Microsoft.Extensions.Logging;
using Microsoft.ML.OnnxRuntime;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Vanara.PInvoke;
using static Vanara.PInvoke.User32;

namespace BetterGenshinImpact.GameTask.AutoFishing
{
    /// <summary>
    /// Issue Abort if timeout occurs
    /// </summary>
    public partial class WholeProcessTimeout : Behaviour
    {
        private readonly ILogger _logger;
        private readonly TimeProvider _timeProvider;
        private DateTimeOffset? _timeout;
        private readonly int _seconds;

        /// <summary>
        /// No more fishing
        /// </summary>
        [BlackboardKey(Access = Access.Write)]
        public BehaviourKeyAccess<bool> Abort { get; private set; } = null!;

        private WholeProcessTimeout(string name, ILogger logger, int seconds, TimeProvider? timeProvider = null) : base(name)
        {
            _logger = logger;
            _seconds = seconds;
            _timeProvider = timeProvider ?? TimeProvider.System;
        }

        protected override void Initialize()
        {
            _logger.LogInformation($"The fishing task will time out in {_seconds} seconds");
            _timeout = _timeProvider.GetLocalNow().AddSeconds(_seconds);
        }

        protected async override Task<Status> Update()
        {
            if ((!Abort.Exists() || !Abort.Get()) && _timeProvider.GetLocalNow() >= _timeout)
            {
                Abort.Set(true);
                _logger.LogInformation($"{_seconds} second timeout has expired, end the task");
            }
            return Status.Running;
        }
    }

    /// <summary>
    /// If it does not time out, it returns to running, if it times out, it returns to failure.
    /// </summary>
    public partial class FindFishTimeout : Behaviour
    {
        private readonly ILogger _logger;
        private readonly TimeProvider _timeProvider;
        private DateTimeOffset? _timeout;
        private readonly int _seconds;

        /// <summary>
        /// No more fishing
        /// </summary>
        [BlackboardKey(Access = Access.Write)]
        public BehaviourKeyAccess<bool> Abort { get; private set; } = null!;

        private FindFishTimeout(string name, int seconds, ILogger logger, TimeProvider? timeProvider = null) : base(name)
        {
            _logger = logger;
            _seconds = seconds;
            _timeProvider = timeProvider ?? TimeProvider.System;
        }

        protected override void Initialize()
        {
            _timeout = _timeProvider.GetLocalNow().AddSeconds(_seconds);
        }

        protected async override Task<Status> Update()
        {
            if (_timeProvider.GetLocalNow() >= _timeout)
            {
                Abort.Set(true);
                _logger.LogInformation($"There is no {Name} in {_seconds} seconds, end the task");
                return Status.Failure;
            }
            else
            {
                return Status.Running;
            }
        }
    }

    /// <summary>
    /// Turn in circles to adjust the angle of view
    /// </summary>
    public partial class TurnAround : Behaviour, IScreenshotBehaviour
    {
        private readonly ILogger _logger;
        private readonly IInputChannel _input;
        private readonly BgiYoloPredictor _bgiYoloPredictor;

        [BlackboardKey(Access = Access.Read)]
        public BehaviourKeyAccess<ImageRegion> Screenshot { get; private set; } = null!;

        [BlackboardKey(Access = Access.Read)]
        public BehaviourKeyAccess<Action<int>> Sleep { get; private set; } = null!;

        private TurnAround(string name, ILogger logger, IInputChannel input, BgiYoloPredictor bgiYoloPredictor) : base(name)
        {
            _logger = logger;
            _input = input;
            _bgiYoloPredictor = bgiYoloPredictor;
        }

        protected async override Task<Status> Update()
        {
            var imageRegion = Screenshot.Get();
            Action<int> sleep = Sleep.Get();
            var result = _bgiYoloPredictor.Predictor.Detect(imageRegion.CacheImage);
            if (result.Any())
            {
                Fishpond fishpond = new Fishpond(result);
                _logger.LogInformation("Locate the fish pond:" + string.Join('、',
                    fishpond.Fishes.GroupBy(f => f.FishType).Select(g => $"{g.Key.ChineseName}{g.Count()}")));
                int i = 0;
                foreach (var fish in fishpond.Fishes)
                {
                    imageRegion.Derive(fish.Rect).DrawSelf($"{fish.FishType.ChineseName}.{i++}");
                }

                sleep(1000);
                imageRegion.DrawingBoard.ClearAll();

                var oneFourthX = imageRegion.CacheImage.Width / 4;
                var threeFourthX = imageRegion.CacheImage.Width * 3 / 4;
                if (fishpond.FishpondRect.Left > threeFourthX)
                {
                    InputHub.Foreground.Mouse.MoveMouseBy(100, 0);
                    sleep(100);
                    return Status.Running;
                }
                else if (fishpond.FishpondRect.Right < oneFourthX)
                {
                    InputHub.Foreground.Mouse.MoveMouseBy(-100, 0);
                    sleep(100);
                    return Status.Running;
                }

                #region 1、使人物朝向和镜头方向一致；2、打断角色待机动作，避免钓鱼F交互键被吞

                // After adding day and night switching, I was inexplicably swallowed when I pressed the S key using KeyPress.
                // And I found that if I jump in place and then press the S key, the character will walk to the side and back.
                // So "press for a period of time" is used instead of KeyPress's "press for a moment" in order to achieve stable performance.
                InputHub.Foreground.Keyboard.KeyDown(User32.VK.VK_S);
                sleep(100);
                InputHub.Foreground.Keyboard.KeyUp(User32.VK.VK_S);
                sleep(400);
                InputHub.Foreground.Keyboard.KeyDown(User32.VK.VK_W);
                sleep(100);
                InputHub.Foreground.Keyboard.KeyUp(User32.VK.VK_W);
                sleep(700);

                #endregion

                _logger.LogInformation("Viewing angle adjustment completed");
                return Status.Success;
            }

            _input.Mouse.MoveMouseBy(100, 0);
            sleep(100);

            return Status.Running;
        }
    }

    /// <summary>
    /// Enter fishing mode
    /// </summary>
    public partial class EnterFishingMode : Behaviour, IScreenshotBehaviour
    {
        private readonly ILogger _logger;
        private readonly IInputChannel _input;
        private readonly IItemIconRecognizer _itemRecognizer;
        private readonly TimeProvider _timeProvider;
        private DateTimeOffset? _pressFWaitEndTime;
        private DateTimeOffset? _clickWhiteConfirmButtonWaitEndTime;
        private DateTimeOffset? _overallWaitEndTime;
        private readonly string _fishingLocalizedString;

        [BlackboardKey(Access = Access.Read)]
        public BehaviourKeyAccess<ImageRegion> Screenshot { get; private set; } = null!;

        /// <summary>
        /// Selected bait type
        /// </summary>
        [BlackboardKey(Access = Access.Write)]
        public BehaviourKeyAccess<BaitType?> SelectedBait { get; private set; } = null!;

        /// <summary>
        /// Whether camera pitch is reset by behavior
        /// After entering fishing mode and after lifting the rod, the pitch of the lens will be reset. The pitch angle must be optimized before performing relevant actions to prevent the fish pond from being blocked by the cliff below.
        /// </summary>
        [BlackboardKey(Access = Access.Write)]
        public BehaviourKeyAccess<bool> PitchReset { get; private set; } = null!;

        private EnterFishingMode(string name, ILogger logger, IInputChannel input, IItemIconRecognizer itemRecognizer, TimeProvider? timeProvider = null, CultureInfo? cultureInfo = null) : base(name)
        {
            _logger = logger;
            _input = input;
            _itemRecognizer = itemRecognizer;
            _timeProvider = timeProvider ?? TimeProvider.System;
            _fishingLocalizedString = GameTextService.Instance.Get(GameTextKeys.Fishing.Fish, cultureInfo?.Name ?? GameTextService.BaseLanguage);
        }

        protected async override Task<Status> Update()
        {
            var imageRegion = Screenshot.Get();

            if (this.Status == Status.Invalid)
            {
                _overallWaitEndTime = _timeProvider.GetLocalNow().AddSeconds(10);
                return Status.Running;
            }

            if ((_pressFWaitEndTime == null || _pressFWaitEndTime < _timeProvider.GetLocalNow()) &&
                Bv.FindFAndPress(imageRegion, _input.Keyboard, _fishingLocalizedString))
            {
                _logger.LogInformation("Press the fishing button");
                _pressFWaitEndTime = _timeProvider.GetLocalNow().AddSeconds(3);
                return Status.Running;
            }
            else if ((_clickWhiteConfirmButtonWaitEndTime == null ||
                      _clickWhiteConfirmButtonWaitEndTime < _timeProvider.GetLocalNow()) &&
                     Bv.ClickWhiteConfirmButton(imageRegion))
            {
                // Capture the fishing bait icon area (square, width and height are both 6.5% of the screen width)
                // The last parameter is intentionally Width instead of Height to maintain square cropping
                // Based on experience, Y+H will not exceed the image height at 16:9 common resolutions (720p/1080p/1440p), and no clamping is required for the time being.
                using Mat subMat = imageRegion.SrcMat.SubMat(new Rect((int)(0.824 * imageRegion.Width), (int)(0.669 * imageRegion.Height), (int)(0.065 * imageRegion.Width), (int)(0.065 * imageRegion.Width)));
                using Mat resized = subMat.Resize(new Size(125, 125));
                string? predName = _itemRecognizer.Recognize(resized);
                if (predName!.TryGetEnumValueFromDescription(out BaitType? parsedBait))
                {
                    SelectedBait.Set(parsedBait);
                    _logger.LogInformation("Click to start fishing, the current bait is {bait}", parsedBait.Value.GetDescription());
                }
                else
                {
                    SelectedBait.Set(null);
                    _logger.LogInformation("Click to start fishing, the current bait is not recognized");
                }

                PitchReset.Set(true);

                _clickWhiteConfirmButtonWaitEndTime = _timeProvider.GetLocalNow().AddSeconds(3);

                return Status.Running;
            }

            if (imageRegion.Find(RecognitionAssets.Get("AutoFishing", "ExitFishingButton", imageRegion)).IsEmpty())
            {
                if (_overallWaitEndTime < _timeProvider.GetLocalNow())
                {
                    _logger.LogInformation("Failed to enter fishing mode");
                    return Status.Failure;
                }
                else
                {
                    return Status.Running;
                }
            }
            else
            {
                _logger.LogInformation("Enter fishing mode");
                return Status.Success;
            }
        }
    }

    /// <summary>
    /// Exit fishing mode
    /// </summary>
    public partial class QuitFishingMode : Behaviour, IScreenshotBehaviour
    {
        private readonly ILogger _logger;
        private readonly IInputChannel _input;

        [BlackboardKey(Access = Access.Read)]
        public BehaviourKeyAccess<ImageRegion> Screenshot { get; private set; } = null!;

        [BlackboardKey(Access = Access.Read)]
        public BehaviourKeyAccess<Action<int>> Sleep { get; private set; } = null!;

        [BlackboardKey(Access = Access.Read)]
        public BehaviourKeyAccess<int> HandoffTimeSeconds { get; private set; } = null!;

        private QuitFishingMode(string name, ILogger logger, IInputChannel input) : base(name)
        {
            _logger = logger;
            _input = input;
        }

        protected async override Task<Status> Update()
        {
            if (HandoffTimeSeconds.TryGet(out int handoffTimeSeconds) && handoffTimeSeconds <= 10)   // Handoff will exit fishing mode when idle for more than 10 seconds
            {
                return Status.Success;
            }

            var imageRegion = Screenshot.Get();

            if (this.Status == Status.Invalid)
            {
                return Status.Running;
            }

            if (Bv.IsInMainUi(imageRegion))
            {
                _logger.LogInformation("Already in the main interface, exit is complete");
                return Status.Success;
            }

            Action<int> sleep = Sleep.Get();
            if (Bv.ClickBlackConfirmButton(imageRegion))
            {
                _logger.LogInformation("Click Confirm on the 'Do you want to exit fishing?' interface");
                sleep(1000);
            }
            else
            {
                _input.Keyboard.KeyPress(VK.VK_ESCAPE);
                sleep(2000);
            }

            return Status.Running;
        }
    }

    /// <summary>
    /// bubbling-termination check
    /// Check the abort flag, fail if true, succeed otherwise
    /// </summary>
    public partial class BubbleAbortCheck : Behaviour
    {
        /// <summary>
        /// No more fishing
        /// </summary>
        [BlackboardKey(Access = Access.Read)]
        public BehaviourKeyAccess<bool> Abort { get; private set; } = null!;

        private BubbleAbortCheck(string name) : base(name)
        {
        }

        protected async override Task<Status> Update()
        {
            return (Abort.Exists() && Abort.Get()) ? Status.Failure : Status.Success;
        }
    }

    /// <summary>
    /// Casting rod inspection
    /// Check whether the throwing phase should be terminated (abort/no landing point/no applicable fish), if any condition is true, it will fail.
    /// </summary>
    public partial class CheckThrowRodResult : Behaviour
    {
        /// <summary>
        /// No more fishing
        /// </summary>
        [BlackboardKey(Access = Access.Read)]
        public BehaviourKeyAccess<bool> Abort { get; private set; } = null!;

        /// <summary>
        /// Is there no landing point for throwing the pole?
        /// </summary>
        [BlackboardKey(Access = Access.Read)]
        public BehaviourKeyAccess<bool> ThrowRodNoTarget { get; private set; } = null!;

        /// <summary>
        /// Is there no bait suitable for the fish?
        /// </summary>
        [BlackboardKey(Access = Access.Read)]
        public BehaviourKeyAccess<bool> ThrowRodNoBaitFish { get; private set; } = null!;

        private CheckThrowRodResult(string name) : base(name)
        {
        }

        protected async override Task<Status> Update()
        {
            if ((Abort.Exists() && Abort.Get())
                || (ThrowRodNoTarget.Exists() && ThrowRodNoTarget.Get())
                || (ThrowRodNoBaitFish.Exists() && ThrowRodNoBaitFish.Get()))
            {
                return Status.Failure;
            }

            return Status.Running;
        }
    }

    /// <summary>
    /// screenshot
    /// </summary>
    public partial class TakeScreenshot : Behaviour
    {
        private readonly ILogger _logger;

        /// <summary>
        /// The running environment of the screenshot source, only takes frames from its screenshotr
        /// </summary>
        private readonly GameRuntime _runtime;

        [BlackboardKey(Access = Access.ExclusiveWrite)]
        public BehaviourKeyAccess<ImageRegion> Screenshot { get; private set; } = null!;

        private TakeScreenshot(string name, GameRuntime runtime, ILogger logger) : base(name)
        {
            _runtime = runtime;
            _logger = logger;
        }

        private Mat? _bitmap;
        private CaptureContent? _content;

        protected async override Task<Status> Update()
        {
            _bitmap?.Dispose();
            _bitmap = null;
            if (_runtime.IsStopping)
            {
                // The running environment has been unbound (such as stopping the screenshot maker), press Cancel to process
                throw new OperationCanceledException("Screenshotter has stopped");
            }

            var gameCapture = _runtime.Capture;
            try
            {
                _bitmap = TaskControl.CaptureGameImageNoRetry(gameCapture);
            }
            catch (Exception) when (_runtime.IsStopping)
            {
                // During the screenshot, the running environment is stopped and the screenshotter is released: consistent with the above check, press Cancel.
                throw new OperationCanceledException("Screenshotter has stopped");
            }

            if (_bitmap == null)
            {
                if (_runtime.IsStopping || !gameCapture.IsCapturing)
                {
                    // After the screenshot is stopped (such as starting and stopping BetterGI), press Cancel.
                    throw new OperationCanceledException("Screenshotter has stopped");
                }

                _logger.LogWarning("Screenshot failed");
                return Status.Failure;
            }

            _content?.Dispose();
            _content = new CaptureContent(_bitmap, 0, 0, _runtime.SystemInfo);

            Screenshot.Set(_content.CaptureRectArea);

            return Status.Success;
        }
    }

    /// <summary>
    /// SetupSleep
    /// TaskControl.Sleep is not decoupled from the configuration, so first use it like this
    /// </summary>
    public partial class SetSleep : Behaviour
    {
        [BlackboardKey(Access = Access.Write)]
        public BehaviourKeyAccess<Action<int>> Sleep { get; private set; } = null!;

        private readonly Action<int> _sleep;

        private SetSleep(string name, Action<int> sleep) : base(name)
        {
            this._sleep = sleep;
        }

        protected async override Task<Status> Update()
        {
            Sleep.Set(this._sleep);

            return Status.Success;
        }
    }
}
