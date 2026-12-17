using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.Core.Recognition.ONNX;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.Service;
using CsTrees;
using CsTrees.Composites;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace BetterGenshinImpact.GameTask.AutoFishing
{
    /// <summary>
    /// Automatic fishing independent tasks
    /// </summary>
    [SoloTaskInfo(TaskId, "automatic fishing", Group = "Collection and life", Order = 320)]
    public class AutoFishingTask : ISoloTask<AutoFishingTaskParam, NoData>
    {
        /// <summary>
        /// Stable task ID
        /// </summary>
        public const string TaskId = "auto_fishing";

        private readonly ILogger _logger = App.GetLogger<AutoFishingTask>();
        private IInputChannel input => InputHub.Foreground;

        private CancellationToken _ct;

        /// <summary>
        /// The fishing parameters for this run are assigned at the beginning of <see cref="RunAsync"/>
        /// </summary>
        private AutoFishingTaskParam param = null!;

        /// <summary>
        /// The operating environment used for this run: only use it for screenshots, waiting, and foreground judgment.
        /// </summary>
        private readonly GameRuntime _runtime;

        /// <summary>
        /// Configuration root, passed in by the creator
        /// </summary>
        private readonly AllConfig _config;

        /// <summary>
        /// Screenshot saving service, only used when <see cref="AutoFishingTaskParam.SaveScreenshotOnKeyTick"/> is true; can be null
        /// </summary>
        private readonly GameScreenshotService? _screenshots;

        /// <summary>
        /// Create a separate fishing task
        /// </summary>
        /// <param name="runtime">The operating environment used for this operation</param>
        /// <param name="config">Configure root </param>
        /// <param name="screenshots">Save service for keyframes and error screenshots; only used when the parameter SaveScreenshotOnKeyTick is turned on, skip saving if not provided</param>
        public AutoFishingTask(GameRuntime runtime, AllConfig config, GameScreenshotService? screenshots = null)
        {
            _runtime = runtime;
            _config = config;
            _screenshots = screenshots;
        }

        /// <summary>
        /// Run automated fishing. There is no means to confirm the fish caught, and the normal end returns unconfirmed; an exception is thrown when canceling.
        /// </summary>
        /// <param name="param">Fishing parameters</param>
        /// <param name="ct">Cancel token</param>
        /// <returns>Task Result</returns>
        public async Task<SoloTaskResult<NoData>> RunAsync(AutoFishingTaskParam param, CancellationToken ct)
        {
            this.param = param;
            using var predictor = App.ServiceProvider.GetRequiredService<BgiOnnxFactory>().CreateYoloPredictor(BgiOnnxModel.BgiFish);
            this._ct = ct;

            IOcrService ocrService = OcrFactory.Paddle;
            using IItemIconRecognizer itemRecognizer = ItemIconRecognizerFactory.CreateConfigured();

            // Error screenshots are only saved when keyframe screenshots are turned on and the creator provides a screenshot service.
            var screenshots = param.SaveScreenshotOnKeyTick ? _screenshots : null;
            if (param.SaveScreenshotOnKeyTick && screenshots == null)
            {
                _logger.LogWarning("No screenshot service is provided, and keyframe screenshots will not be saved for this fishing.");
            }

            CsTrees.Blackboard.Blackboard blackboard = new CsTrees.Blackboard.Blackboard();

            // @formatter:off
            var builder = new AutoFishingBuilder()
                .WithBlackboard(blackboard)
                    .Sequence("-", memory: false)
                        .OneShot(@"\")
                            .SetSleep("Set sleep method", Sleep)
                        .End()
                        .Always("Always take screenshots")
                            .TakeScreenshot("screenshot", _runtime, _logger)
                        .Then()
                            .Parallel("Fishing within the overall timeout", policy: new ParallelPolicy.SuccessOnOne())
                                .Sequence("Adjust your perspective and fish", memory: true)
                                    .Parallel("Find fish without timing out", policy: new ParallelPolicy.SuccessOnAll())
                                        .Sequence("looking for fish", memory: true)
                                            .MoveViewpointDown("Adjust the viewing angle to look down", _logger, input)
                                            .Parallel("Find fish for 20 seconds", policy: new ParallelPolicy.SuccessOnOne())
                                                .TurnAround("Turn in circles to adjust the angle of view", _logger, input, predictor)
                                                .FindFishTimeout("find fish", 20, _logger)
                                            .End()
                                        .End()
                                        .BubbleAbortCheck("Terminate check")
                                    .End()
                                    .Try("Enter fishing mode")
                                        .Sequence("-", memory: true)
                                            .EnterFishingMode("Enter fishing mode", _logger, input, itemRecognizer, cultureInfo: param.GameCultureInfo)
                                            .SuccessIsRunning(@"\")
                                                .Sequence("Keep fishing until there are no more fish", memory: false)
                                                    .FailureIsSuccess(@"always successful")
                                                        .Sequence("Start by looking for fish", memory: true)
                                                            .MoveViewpointDown("Adjust the viewing angle to look down", _logger, input)
                                                            .Parallel("Find fish for 10 seconds", policy: new ParallelPolicy.SuccessOnOne())
                                                                .Sequence("-", memory: true)
                                                                    .CheckInitalState("Initial status confirmation", _logger, input)
                                                                    .GetFishpond("Detect fish schools", _logger, predictor)
                                                                .End()
                                                                .FindFishTimeout("Confirm initial status and find fish", 10, _logger)
                                                            .End()
                                                            .ChooseBait("Choose bait", _logger, _runtime.SystemInfo, input, itemRecognizer)
                                                            .Try("Throwing the rod and waiting for the hook to be lifted")
                                                                .Sequence("Throwing the rod and waiting for the bait", memory: true)
                                                                    .Parallel("Cast until success or error", policy: new ParallelPolicy.SuccessOnOne())
                                                                        .FailureIsRunning("Repeat the cast until successful")
                                                                            .Selector("If it fails, throw the rod first, then lift the rod and throw again", memory: true)
                                                                                .Try("Lift the fishing rod, aim and cast")
                                                                                    .Sequence("-", memory: true)
                                                                                        .MoveViewpointDown("Adjust the viewing angle to look down", _logger, input)
                                                                                        .LiftRod("Raise the fishing rod and aim", _logger, input, predictor)
                                                                                    .End()
                                                                                .Finally()
                                                                                    .Cast("Throwing rod", _logger, input)
                                                                                .End()
                                                                                .SuccessIsFailure("-")
                                                                                    .RaiseHook("lift pole", _logger, input)
                                                                                .End()
                                                                            .End()
                                                                        .End()
                                                                        .CheckThrowRodResult("Casting rod inspection")
                                                                    .End()
                                                                    .Parallel("downswing", new ParallelPolicy.SuccessOnOne())
                                                                        .CheckThrowRod("Check casting results", _logger)    // Todo is followed by a downswing detection method with high recall rate.
                                                                        .CheckFishBite("Check the hook", _logger, ocrService, cultureInfo: param.GameCultureInfo)
                                                                        .FishBiteTimeout("Downswing timeout check", param.ThrowRodTimeOutTimeoutSeconds, _logger, input)
                                                                    .End()
                                                                .End()
                                                            .Finally()
                                                                .RaiseHook("lift pole", _logger, input)
                                                            .End()
                                                            .Parallel("In the process of pimping", policy: new ParallelPolicy.SuccessOnOne())
                                                                .CheckRaiseHook("Check pole lifting results", _logger)
                                                                .Sequence("Tie sequence", memory: true)
                                                                    .GetFishBoxArea("Wait for the pull bar to appear", _logger, param.SaveScreenshotOnKeyTick, null, screenshots)
                                                                    .Fishing("fishing rod", _logger, param.SaveScreenshotOnKeyTick, input, null, screenshots)
                                                                .End()
                                                            .End()
                                                        .End()
                                                    .End()
                                                    .BubbleAbortCheck("bubbling-termination check")
                                                .End()
                                            .End()
                                        .End()
                                    .Finally()
                                        .QuitFishingMode("Exit fishing mode", _logger, input)
                                    .End()
                                .End()
                                .WholeProcessTimeout("Check overall timeout", _logger, param.WholeProcessTimeoutSeconds)
                            .End()
                        .End()
                    .End()
                .End();
            // @formatter:on

            var behaviourTree = SetUpTree(builder, screenshots);

            /*
            Blackboard blackboard = new Blackboard(_predictor, this.Sleep);

            var behaviourTree = FluentBuilder.Create<ImageRegion>()
                .Sequence("Fishing and making sure to exit fishing mode when finished")
                    .MySimpleParallel("Fishing within the overall timeout", policy: SimpleParallelPolicy.OnlyOneMustSucceed)
                        .Sequence("Adjust the perspective and fish")
                            .PushLeaf(() => new MoveViewpointDown("Adjust the viewing angle to look down", blackboard, _logger, param.SaveScreenshotOnKeyTick, input))
                            .MySimpleParallel("Find fish for 20 seconds", policy: SimpleParallelPolicy.OnlyOneMustSucceed)
                                .PushLeaf(() => new TurnAround("Turn around to adjust the viewing angle", blackboard, _logger, param.SaveScreenshotOnKeyTick, input))
                                .PushLeaf(() => new FindFishTimeout("find fish", 20, blackboard, _logger, param.SaveScreenshotOnKeyTick))
                            .End()
                            .PushLeaf(() => new EnterFishingMode("Enter fishing mode", blackboard, _logger, param.SaveScreenshotOnKeyTick, input, itemRecognizer, cultureInfo: param.GameCultureInfo))
                            .UntilFailed(@"\")
                                .Sequence("Keep fishing until there are no more fish")
                                    .AlwaysSucceed(@"\")
                                        .Sequence("Start by looking for fish")
                                            .PushLeaf(() => new MoveViewpointDown("Adjust the viewing angle to look down", blackboard, _logger, param.SaveScreenshotOnKeyTick, input))
                                            .MySimpleParallel("Find fish for 10 seconds", policy: SimpleParallelPolicy.OnlyOneMustSucceed)
                                                .UntilSuccess("Find fish + initial status confirmation")
                                                    .Sequence("-")
                                                        .PushLeaf(() => new CheckInitalState("Initial state confirmation", blackboard, _logger, param.SaveScreenshotOnKeyTick, input))
                                                        .PushLeaf(() => new GetFishpond("Detect fish school", blackboard, _logger, param.SaveScreenshotOnKeyTick))
                                                    .End()
                                                .End()
                                                .PushLeaf(() => new FindFishTimeout("Confirm initial status and find fish", 10, blackboard, _logger, param.SaveScreenshotOnKeyTick))
                                            .End()
                                            .PushLeaf(() => new ChooseBait("Choose bait", blackboard, _logger, param.SaveScreenshotOnKeyTick, TaskContext.Instance().SystemInfo, input, itemRecognizer))
                                            .MySimpleParallel("Throw the rod until success or error", policy: SimpleParallelPolicy.OnlyOneMustSucceed)
                                                .UntilSuccess("Repeat throwing rod")
                                                    .Sequence("-")
                                                        .PushLeaf(() => new MoveViewpointDown("Adjust the viewing angle to look down", blackboard, _logger, param.SaveScreenshotOnKeyTick, input))
                                                            //.MySimpleParallel("Raise the fishing rod and throw the rod", policy: SimpleParallelPolicy.OnlyOneMustSucceed)
                                                            // .PushLeaf(() => new LiftAndHold("Lift the fishing rod", blackboard, _logger, param.SaveScreenshotOnKeyTick, input))
                                                            .PushLeaf(() => new ThrowRod("Throw Rod", blackboard, _logger, param.SaveScreenshotOnKeyTick, input))
                                                    //.End()
                                                    .End()
                                                .End()
                                                .Do("Throw Rod Check", _ => (blackboard.abort || blackboard.throwRodNoTarget || blackboard.throwRodNoBaitFish) ? BehaviorStatus.Failed : BehaviorStatus.Running)
                                            .End()
                                            .MySimpleParallel("Downstroke", SimpleParallelPolicy.OnlyOneMustSucceed)
                                                .PushLeaf(() => new CheckThrowRod("Check the result of throwing the rod", blackboard, _logger, param.SaveScreenshotOnKeyTick)) // After todo, connect a high recall rate down pole detection method in series
                                                .PushLeaf(() => new FishBite("Automatic lifting pole", blackboard, _logger, param.SaveScreenshotOnKeyTick, input, ocrService, cultureInfo: param.GameCultureInfo))
                                                .PushLeaf(() => new FishBiteTimeout("Downstroke timeout check", param.ThrowRodTimeOutTimeoutSeconds, _logger, param.SaveScreenshotOnKeyTick, input))
                                            .End()
                                            .MySimpleParallel("Pull in", policy: SimpleParallelPolicy.OnlyOneMustSucceed)
                                                .PushLeaf(() => new CheckRaiseHook("Check rod lifting result", blackboard, _logger, param.SaveScreenshotOnKeyTick))
                                                .Sequence("pull sequence")
                                                    .PushLeaf(() => new GetFishBoxArea("Waiting for the pull bar to appear", blackboard, _logger, param.SaveScreenshotOnKeyTick))
                                                    .PushLeaf(() => new Fishing("fishing pull strip", blackboard, _logger, param.SaveScreenshotOnKeyTick, input))
                                                .End()
                                            .End()
                                        .End()
                                    .End()
                                    .Do("Bubbling-Abort Check", _ => blackboard.abort ? BehaviorStatus.Failed : BehaviorStatus.Succeeded)
                                .End()
                            .End()
                        .End()
                        .PushLeaf(() => new WholeProcessTimeout("Check overall timeout", param.WholeProcessTimeoutSeconds, _logger, param.SaveScreenshotOnKeyTick))
                    .End()
                    .PushLeaf(() => new QuitFishingMode("Exit fishing mode", blackboard, _logger, param.SaveScreenshotOnKeyTick, input, param.GameCultureInfo))
                .End()
                .Build();
            */
            _logger.LogInformation("→ {Text}", "Automatic fishing, start!");
            _logger.LogWarning("Please do not bring any {Msg}, as it is very likely to be misidentified and slow down!", "follow pet");
            _logger.LogInformation(
                $"Current parameters: {param.WholeProcessTimeoutSeconds}, {param.ThrowRodTimeOutTimeoutSeconds}, {param.FishingTimePolicy}, {param.SaveScreenshotOnKeyTick}, {param.GameCultureInfo}");
            _config.AutoFishingConfig.Enabled = false;
            _logger.LogInformation("When running fully automatically, the semi-automatic fishing function in real-time tasks is automatically switched to off.");

            async Task tickARound()
            {
                blackboard.Clear();
                behaviourTree = SetUpTree(builder, screenshots);

                try
                {
                    var prevManualGc = DateTime.MinValue;
                    while (!ct.IsCancellationRequested)
                    {
                        if (!_runtime.IsOperable())
                        {
                            var name = SystemControl.GetActiveByProcess();
                            _logger.LogWarning($"The currently focused window is: {name}, not Genshin Impact, stop execution.");
                            return;
                        }

                        await behaviourTree.Tick();

                        if (behaviourTree.Root.Status != Status.Running)
                        {
                            //string snapshot = CsTrees.Display.Display.AsciiTree(behaviourTree.Root, showStatus: true);
                            //_logger.LogDebug(snapshot);
                            _logger.LogInformation("Fishing is over");

                            break;
                        }

                        if ((DateTime.Now - prevManualGc).TotalSeconds > 2)
                        {
                            GC.Collect();
                            prevManualGc = DateTime.Now;
                        }
                    }
                }
                finally
                {
                    if (ct.IsCancellationRequested)
                    {
                        _logger.LogInformation("Fishing begins and ends");
                        var handoffTimeSecondsWriteAccess = blackboard.GrantExclusiveWrite<int>(null!, "HandoffTimeSeconds");
                        handoffTimeSecondsWriteAccess.Set(1);   // For the time being, we only consider manual stop, and humans will take over in the next second. In the future, input parameters should be used
                        var sleepWriteAccess = blackboard.GrantWrite<Action<int>>(null!, "Sleep");
                        // Closing is not affected by task cancellation, but will still be interrupted when the running environment is stopped.
                        sleepWriteAccess.Set(ms => _runtime.Sleep(ms));

                        while (behaviourTree.Root.Status == Status.Running)
                        {
                            await behaviourTree.Handoff();
                        }
                        _logger.LogInformation("Fishing is over");
                    }
                }
            }

            using var ra = _runtime.CaptureToRectArea();
            if (ra.FindMulti(RecognitionAssets.Get("AutoFight", "P", ra)).Count != 0)
            {
                _logger.LogInformation("Currently online, not using day and night settings");
                await tickARound();
            }
            else if (param.FishingTimePolicy == FishingTimePolicy.DontChange)
            {
                await tickARound();
            }
            else
            {
                SetTimeTask setTimeTask = new SetTimeTask(_runtime);
                foreach (int hour in param.FishingTimePolicy == FishingTimePolicy.Daytime
                             ? [7]
                             : (param.FishingTimePolicy == FishingTimePolicy.Nighttime ? [19] : new int[] { 7, 19 }))
                {
                    setTimeTask.Start(hour, 0, ct).Wait(ct);
                    await tickARound();
                }
            }

            _logger.LogInformation("→ The fishing mission ends");

            // The ending has been completed when canceling, and the cancellation is thrown upward instead of being treated as a normal end.
            ct.ThrowIfCancellationRequested();
            return SoloTaskResult.Unverified("Fishing mission ends");
        }

        public void Sleep(int millisecondsTimeout)
        {
            _runtime.Sleep(millisecondsTimeout, _ct);
        }

        /// <summary>
        /// Build a behavior tree; hang up the keyframe screenshot accessor when the screenshot service is provided
        /// </summary>
        /// <param name="builder">Phishing Behavior Tree Builder</param>
        /// <param name="screenshots">Screenshot saving service, when it is null, keyframe screenshots will not be saved</param>
        private BehaviourTree SetUpTree(AutoFishingBuilder builder, GameScreenshotService? screenshots)
        {
            var behaviourTree = new BehaviourTree(builder.Build());
            if (screenshots != null)
            {
                behaviourTree.AddVisitor(new ScreenshotVisitor(screenshots, _logger));
            }
            return behaviourTree;
        }
    }
}
