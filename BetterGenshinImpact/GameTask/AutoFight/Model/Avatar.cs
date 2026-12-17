using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.Core.Recognition.OpenCv;
using BetterGenshinImpact.Core.Script.Dependence;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.AutoFight.Config;
using BetterGenshinImpact.GameTask.AutoFight.Script;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.Helpers;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception;
using BetterGenshinImpact.GameTask.AutoTrackPath;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Service;
using Vanara.PInvoke;
using static BetterGenshinImpact.GameTask.Common.TaskControl;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.AutoFight.Assets;
using BetterGenshinImpact.ViewModel.Pages;
using BetterGenshinImpact.ViewModel.Windows;
using BetterGenshinImpact.GameTask.AutoPathing;
using BetterGenshinImpact.GameTask.AutoPathing.Model.Enum;
using BetterGenshinImpact.Core.Recognition.ONNX;
using Compunet.YoloSharp;
using Compunet.YoloSharp.Data;
using Microsoft.Extensions.DependencyInjection;

namespace BetterGenshinImpact.GameTask.AutoFight.Model;

/// <summary>
/// Role within the team
/// </summary>
public class Avatar
{
    /// <summary>
    /// Role information in the configuration file
    /// </summary>
    public readonly CombatAvatar CombatAvatar;

    /// <summary>
    /// Character name Chinese
    /// </summary>
    public string Name { get; set; }

    /// <summary>
    /// Serial number within the team
    /// </summary>
    public int Index { get; set; }

    /// <summary>
    /// The most recent CD expiration time identified by OCR
    /// is a CD recording of the original E skill (number "01"),
    /// </summary>
    private DateTime OcrSkillCd { get; set; }

    /// <summary>
    /// Manually configured skill CD. If it has it, OCR will not be used. If it is less than 0, it will be automatic.
    /// </summary>
    public double ManualSkillCd { get; set; }

    /// <summary>
    /// Whether to enable E skill ONNX classification recognition (<see cref="IsESkillReadyByClassify"/>).
    /// YoloSharp classifier does not support concurrent calls, only serial callers such as AutoCombo are enabled;
    /// Default is false, <see cref="ReadSkillCdFromScreenshot"/> falls back to pure OCR.
    /// </summary>
    public bool EnableESkillClassify { get; set; }

    /// <summary>
    /// The last time the elemental combat skill was used
    /// </summary>
    public DateTime LastSkillTime { get; set; }

    /// <summary>
    /// Is elemental burst ready?
    /// </summary>
    public bool IsBurstReady { get; set; }

    /// <summary>
    /// The rectangular position of the name
    /// </summary>
    public Rect NameRect { get; set; }

    /// <summary>
    /// The number position to the right of the name
    /// </summary>
    public Rect IndexRect { get; set; }

    /// <summary>
    /// Task cancellation token
    /// </summary>
    public CancellationToken Ct { get; set; }

    /// <summary>
    /// battle scene
    /// </summary>
    public CombatScenes CombatScenes { get; set; }

    /// <summary>
    /// The running environment where the character is located. The role instance carried by the creation session is rebound through <see cref="AttachTo"/> when <see cref="CombatScenes.FromAvatars"/> takes over, so it is not readonly
    /// </summary>
    private GameRuntime _runtime;

    /// <summary>
    /// Configure root
    /// </summary>
    private readonly AllConfig _config;

    /// <summary>
    /// The running environment where the character is located, allowing the character's behavior tree nodes, combat instructions, etc. to access the same running environment.
    /// </summary>
    public GameRuntime Runtime => _runtime;

    /// <summary>
    /// Escape direction array (front/back/left/right)
    /// </summary>
    private static readonly GIActions[] UnstuckDirections =
    {
        GIActions.MoveForward,
        GIActions.MoveBackward,
        GIActions.MoveLeft,
        GIActions.MoveRight
    };

    private static readonly Random UnstuckRandom = new();

    private static readonly Lazy<BgiYoloPredictor> QBurstClassifierLazy = new(() =>
        App.ServiceProvider.GetRequiredService<BgiOnnxFactory>().CreateYoloPredictor(BgiOnnxModel.BgiQClassify));

    private static readonly Lazy<BgiYoloPredictor> ESkillClassifierLazy = new(() =>
        App.ServiceProvider.GetRequiredService<BgiOnnxFactory>().CreateYoloPredictor(BgiOnnxModel.BgiEClassify));

    // The E skill classification model is shared by all roles, and reasoning is performed serially to avoid concurrent calls to the same session.
    private static readonly object ESkillClassifierLock = new();

    /// <summary>
    /// Create a character in your team
    /// </summary>
    /// <param name="runtime">The running environment where the character is located</param>
    /// <param name="config">Configure root </param>
    /// <param name="combatScenes"> belongs to the battle scene </param>
    /// <param name="name">Character Chinese name</param>
    /// <param name="index">Serial number within the team, starting from 1</param>
    /// <param name="nameRect">The rectangular position where the name is located</param>
    /// <param name="manualSkillCd"> Manually configured skill CD, less than 0 means automatic </param>
    public Avatar(GameRuntime runtime, AllConfig config, CombatScenes combatScenes, string name, int index, Rect nameRect, double manualSkillCd = -1)
    {
        _runtime = runtime;
        _config = config;
        CombatScenes = combatScenes;
        Name = name;
        Index = index;
        NameRect = nameRect;
        CombatAvatar = DefaultAutoFightConfig.CombatAvatarMap[name];
        ManualSkillCd = manualSkillCd;
        AutoFightTask.FightStatusFlag = false;
    }

    /// <summary>
    /// Take over the new battle scene: update the scene backreference and running environment
    /// </summary>
    /// <param name="combatScenes">Take over this character’s battle scene</param>
    /// <param name="runtime">The operating environment used for this operation</param>
    internal void AttachTo(CombatScenes combatScenes, GameRuntime runtime)
    {
        CombatScenes = combatScenes;
        _runtime = runtime;
    }


    /// <summary>
    /// Whether a character is defeated
    /// Pass judgment confirmation button
    /// </summary>
    /// <param name="runtime">The operating environment used for screenshots, waiting, and transmission</param>
    /// <param name="config">Configure root </param>
    /// <param name="region"></param>
    /// <param name="ct"></param>
    /// <returns></returns>
    public static void ThrowWhenDefeated(GameRuntime runtime, AllConfig config, ImageRegion region, CancellationToken ct)
    {
        if (Bv.IsInRevivePrompt(region))
        {
            Logger.LogWarning("The recovery interface is detected, the existing character is defeated, go to the Seven Heavens Statue to be resurrected");
            // Open the map first
            InputHub.Foreground.Keyboard.KeyPress(User32.VK.VK_ESCAPE); // NOTE: Pressing Esc here is to close the recovery interface, no need to change the key
            runtime.Sleep(600, ct);
            TpForRecover(runtime, config, ct, new RetryException("The recovery interface is detected, the existing character is defeated, go to the Seven Heavens Statue to be resurrected"));
        }
        else if (AutoFightParam.SwimmingEnabled && AutoFightTask.FightStatusFlag && SwimmingConfirm(region))
        {
            if (AutoFightTask.FightWaypoint is not null)
            {
                // Secondary confirmation: Delay 800ms and retake the screenshot to avoid misjudgment of the same frame.
                runtime.Sleep(800, ct);
                using var ra = runtime.CaptureToRectArea();
                if (!SwimmingConfirm(ra))
                {
                    return;
                }

                Logger.LogInformation("Swim Detection: Try to get back to the battle location");

                using (AvatarRecognition.BeginExclusiveOperation())
                {
                    // Save original MoveMode for finally restore
                    var originalMoveMode = AutoFightTask.FightWaypoint.MoveMode;
                    // Link external cancellation tokens to ensure timely response to external cancellations; using ensures automatic Dispose
                    using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);

                    try
                    {
                        var pathExecutor = new PathExecutor(runtime, config, cts.Token);

                        // FaceTo toward combat point, timeout 2 seconds
                        cts.CancelAfter(2000);
                        pathExecutor.FaceTo(AutoFightTask.FightWaypoint).GetAwaiter().GetResult();

                        // Reset timeout, MoveTo times out 15 seconds
                        cts.CancelAfter(15000);
                        // Use Climb mode: MoveTo internally skips stuck and escape detection in Climb mode to avoid the infinite loop of TrapEscaper in water
                        AutoFightTask.FightWaypoint.MoveMode = MoveModeEnum.Climb.Code;
                        InputHub.Foreground.Mouse.RightButtonDown();
                        pathExecutor.MoveTo(AutoFightTask.FightWaypoint).GetAwaiter().GetResult();
                        Logger.LogInformation("Swimming detection: end of movement");
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (OperationCanceledException)
                    {
                        Logger.LogWarning("Swimming Detection: Timeout returning to combat location");
                    }
                    catch (Exception ex)
                    {
                        Logger.LogError(ex, "Swimming Detection: Abnormal return to combat location");
                    }
                    finally
                    {
                        // Ensure all resources and state are properly cleaned up in any path
                        cts.Cancel(); // Terminate PathExecutor internal screenshot loop
                        AutoFightTask.FightWaypoint.MoveMode = originalMoveMode;
                        AutoFightTask.FightWaypoint = null;
                        InputHub.Foreground.Mouse.RightButtonUp();
                        InputHub.ReleaseAll();
                    }
                }

                using var bitmap2 = runtime.CaptureToRectArea();
                if (!SwimmingConfirm(bitmap2))
                {
                    Logger.LogInformation("Swimming test: Swimming out of trouble successfully");
                    return;
                }

                Logger.LogWarning("Swim Detection: Failed to return to combat location");
            }

            Logger.LogWarning("Swimming was detected during the battle. Go to the Seven Heavens Statue and try again.");
            TpForRecover(runtime, config, ct, new RetryException("Swimming was detected during the battle. Go to the Seven Heavens Statue and try again."));
        }
    }

    /// <summary>
    /// Swimming detection (color block connectivity detection)
    /// When swimming, a mouse icon will appear in the lower right corner with a yellow color block, which is not affected by changing the keys.
    /// </summary>
    private static bool SwimmingConfirm(Region region)
    {
        var imageRegion = region.ToImageRegion();
        using var cropped = imageRegion.DeriveCrop(1819, 1025, 9, 11);
        using var mask = OpenCvCommonHelper.Threshold(cropped.SrcMat, new Scalar(242, 223, 39), new Scalar(255, 233, 44));
        using var labels = new Mat();
        using var stats = new Mat();
        using var centroids = new Mat();

        var numLabels = Cv2.ConnectedComponentsWithStats(mask, labels, stats, centroids,
            connectivity: PixelConnectivity.Connectivity4, ltype: MatType.CV_32S);

        return numLabels > 1;
    }

    /// <summary>
    /// tp to restore the statue of the Seven Heavenly Gods
    /// </summary>
    /// <param name="runtime">The operating environment used for transmission</param>
    /// <param name="config">Configure root </param>
    /// <param name="ct"></param>
    /// <param name="retryException"></param>
    /// <exception cref="RetryException"></exception>
    public static void TpForRecover(GameRuntime runtime, AllConfig config, CancellationToken ct, RetryException retryException)
    {
        try
        {
            // tp to the resurrection of the seven-day statue. Preserves the ability to wait for cancellation while preventing Wait from wrapping the original exception into an AggregateException.
            Pluggable.Get<ITpTaskFactory>().Create(runtime, config, ct).TpToStatueOfTheSeven().WaitAsync(ct).GetAwaiter().GetResult();
            Logger.LogInformation("Blood volume recovery is completed. [Settings]-[Seven-Heaven Statue Settings] can modify the configuration related to blood regeneration.");
        }
        catch (NormalEndException)
        {
            throw;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Once you enter the recovery process, you cannot return to the original battle cycle; otherwise, the return point will be executed from the Seven Heavens Statue to the old battle point.
            Logger.LogWarning(ex, "An exception occurred when going to the Seven Heavens Statue to recover, and the current mission will be retried.");
        }

        throw retryException;
    }

    /// <summary>
    /// Switch to this role
    /// Switching cd takes 1 second. If the switch fails, it will try to switch again, up to 5 times.
    /// </summary>
    public void Switch()
    {
        var context = new AvatarActiveCheckContext();
        for (var i = 0; i < 30; i++)
        {
            if (Ct is { IsCancellationRequested: true })
            {
                return;
            }

            using var region = _runtime.CaptureToRectArea();
            ThrowWhenDefeated(_runtime, _config, region, Ct);

            // Switch successful
            if (CombatScenes.GetActiveAvatarIndex(region, context) == Index)
            {
                if (EnableESkillClassify)
                {
                    ESkillClassifyViewModel.Instance.Result = null;
                }
                return;
            }

            SimulateSwitchAction(Index);
            // Debug.WriteLine($"Switch to position {Index}");
            // Cv2.ImWrite($"log/switch.png", region.SrcMat);

            // On the 10th retry, perform escape actions in combat mode
            if (i == 10 && AutoFightTask.FightStatusFlag)
            {
                PerformUnstuckAction(Ct);
            }

            _runtime.Sleep(250, Ct);
        }
    }

    /// <summary>
    /// Try switching to this role
    /// </summary>
    /// <param name="tryTimes"></param>
    /// <param name="needLog"></param>
    /// <returns></returns>
    public bool TrySwitch(int tryTimes = 4)
    {
        var context = new AvatarActiveCheckContext();
        var shouldResendSwitchAction = CombatScenes.UpdateTrySwitchTarget(Index);
        for (var i = 0; i < tryTimes; i++)
        {
            if (Ct is { IsCancellationRequested: true })
            {
                return false;
            }

            using var region = _runtime.CaptureToRectArea();
            ThrowWhenDefeated(_runtime, _config, region, Ct);

            if (CombatScenes.GetActiveAvatarIndex(region, context) == Index)
            {
                // Reissue when the target changes and the switching button has not been actually sent this time to avoid identifying false positives.
                if (shouldResendSwitchAction)
                {
                    SimulateSwitchAction(Index);
                }
                return true;
            }
            else
            {
                if (i == tryTimes - 1 && tryTimes == 4) //In the default state, if the number of retries is not specifically set, the log will be output only after the last retry fails.
                {
                    Logger.LogWarning("Failed to switch roles, last attempt, current role number: {CurrentIndex}, expected role number: {ExpectedIndex}", CombatScenes.GetActiveAvatarIndex(region, context), Index);
                }
                else
                {
                    // In situations where escape is specifically required, the number of retries will be set to activate escape detection. At the 10th retry (switching fails in 2.5 seconds, exceeding the character's ultimate animation time), for example, the number will reach the tenth time during the shield position function.
                    if (i == 9 && AutoFightTask.FightStatusFlag)
                    {
                        PerformUnstuckAction(Ct);
                    }
                }
            }

            SimulateSwitchAction(Index);
            shouldResendSwitchAction = false;

            _runtime.Sleep(250, Ct);
        }

        Logger.LogWarning("Failed to switch roles:{Name}", Name);

        return false;
    }

    private void SimulateSwitchAction(int index)
    {
        InputHub.Foreground.SimulateAction(GIActions.Drop); //Anyway, I’ll try again and won’t wait until I land.
        switch (index)
        {
            case 1:
                InputHub.Foreground.SimulateAction(GIActions.SwitchMember1);
                break;
            case 2:
                InputHub.Foreground.SimulateAction(GIActions.SwitchMember2);
                break;
            case 3:
                InputHub.Foreground.SimulateAction(GIActions.SwitchMember3);
                break;
            case 4:
                InputHub.Foreground.SimulateAction(GIActions.SwitchMember4);
                break;
            case 5:
                InputHub.Foreground.SimulateAction(GIActions.SwitchMember5);
                break;
            default:
                break;
        }
    }

    /// <summary>
    /// Actions to escape when switching characters during combat: jump → move in random directions + switch → attack → release button
    /// </summary>
    private void PerformUnstuckAction(CancellationToken ct)
    {
        var direction = UnstuckDirections[UnstuckRandom.Next(4)];
        Logger.LogWarning("Switch characters and get stuck, perform escape (direction: {Dir})", direction);

        InputHub.Foreground.SimulateAction(GIActions.Jump);
        _runtime.Sleep(200, ct);
        InputHub.Foreground.SimulateAction(direction, KeyType.KeyDown);
        SimulateSwitchAction(Index);
        _runtime.Sleep(1000, ct);
        InputHub.Foreground.SimulateAction(GIActions.NormalAttack);
        InputHub.ReleaseAll();
    }

    /// <summary>
    /// Switch to this role
    /// Switching cd takes 1 second. If the switch fails, it will try to switch again, up to 5 times.
    /// </summary>
    public void SwitchWithoutCts()
    {
        var context = new AvatarActiveCheckContext();
        for (var i = 0; i < 10; i++)
        {
            using var region = _runtime.CaptureToRectArea();
            ThrowWhenDefeated(_runtime, _config, region, Ct);

            if (CombatScenes.GetActiveAvatarIndex(region, context) == Index)
            {
                return;
            }

            SimulateSwitchAction(Index);

            _runtime.Sleep(250);
        }
    }

    /// <summary>
    /// Whether to fight or not
    /// </summary>
    /// <returns></returns>
    public bool IsActive(ImageRegion region)
    {
        if (IndexRect == default)
        {
            throw new Exception("IndexRect is empty");
        }
        else
        {
            var white = IsIndexRectWhite(region, IndexRect);
            return !white;
        }
    }

    private bool IsIndexRectWhite(ImageRegion region, Rect rect)
    {
        // Cut out the IndexRect area
        using var indexRa = region.DeriveCrop(rect);
        using var mat = indexRa.CacheGreyMat;
        var count = OpenCvCommonHelper.CountGrayMatColor(mat, 251, 255);
        if (count * 1.0 / (mat.Width * mat.Height) > 0.5)
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// Whether to fight or not
    /// </summary>
    /// <returns></returns>
    [Obsolete]
    public bool IsActiveNoIndexRect(ImageRegion region)
    {
        // Find the character number on the right to determine whether you are going to fight.
        if (IndexRect == default)
        {
            var assetScale = _runtime.SystemInfo.AssetScale;
            // Cut out the team area
            var teamRa = region.DeriveCrop(AutoFightAssets.Get(region).TeamRect);
            var blockX = NameRect.X + NameRect.Width * 2 - 10;
            var block = teamRa.DeriveCrop(new Rect(blockX, NameRect.Y, teamRa.Width - blockX, NameRect.Height * 2));
            // Cv2.ImWrite($"block_{Name}.png", block.SrcMat);
            // Take the white area
            var bMat = OpenCvCommonHelper.Threshold(block.SrcMat, new Scalar(255, 255, 255), new Scalar(255, 255, 255));
            // Cv2.ImWrite($"block_b_{Name}.png", bMat);
            // Rectangle recognition
            Cv2.FindContours(bMat, out var contours, out _, RetrievalModes.External,
                ContourApproximationModes.ApproxSimple);
            if (contours.Length > 0)
            {
                var boxes = contours.Select(Cv2.BoundingRect)
                    .Where(w => w.Width >= 20 * assetScale && w.Height >= 18 * assetScale)
                    .OrderByDescending(w => w.Width).ToList();
                if (boxes.Count is not 0)
                {
                    IndexRect = boxes.First();
                    return false;
                }
            }
        }
        else
        {
            // Cut out the IndexRect area
            var teamRa = region.DeriveCrop(AutoFightAssets.Get(region).TeamRect);
            var blockX = NameRect.X + NameRect.Width * 2 - 10;
            var indexBlock = teamRa.DeriveCrop(new Rect(blockX + IndexRect.X, NameRect.Y + IndexRect.Y, IndexRect.Width,
                IndexRect.Height));
            // Cv2.ImWrite($"indexBlock_{Name}.png", indexBlock.SrcMat);
            var count = OpenCvCommonHelper.CountGrayMatColor(indexBlock.CacheGreyMat, 255);
            if (count * 1.0 / (IndexRect.Width * IndexRect.Height) > 0.5)
            {
                return false;
            }
        }

        Logger.LogInformation("{Name} Currently playing", Name);
        return true;
    }

    /// <summary>
    /// Normal Attack
    /// </summary>
    /// <param name="ms">Attack duration, it is recommended to be a multiple of 200</param>
    public void Attack(int ms = 0)
    {
        while (ms >= 0)
        {
            if (Ct is { IsCancellationRequested: true })
            {
                return;
            }

            InputHub.Foreground.SimulateAction(GIActions.NormalAttack);
            ms -= 200;
            _runtime.Sleep(200, Ct);
        }
    }

    /// <summary>
    /// Use elemental combat skill E
    /// </summary>
    public void UseSkill(bool hold = false)
    {
        if (AvatarSpecialAction.ExecuteSpecializedAction(_runtime, this, "UseSkill", Name, new ActionArgs(Hold: hold))) return;

        if (Ct is { IsCancellationRequested: true })
        {
            return;
        }

        if (hold)
        {
            InputHub.Foreground.SimulateAction(GIActions.ElementalSkill, KeyType.Hold);
        }
        else
        {
            InputHub.Foreground.SimulateAction(GIActions.ElementalSkill);
        }

        // Loop detection within 0.2 seconds (classifier priority, OCR after confirmation of cooling) until CD is recognized or timeout
        var recordedCd = 0d;
        var deadline = DateTime.UtcNow.AddMilliseconds(200);
        while (recordedCd <= 0 && DateTime.UtcNow < deadline)
        {
            _runtime.Sleep(35, Ct);

            using (var region = _runtime.CaptureToRectArea())
            {
                var cd = AfterUseSkill(region);
                recordedCd = ESkillCdTracker.Record(Name, cd);
            }
        }

        // Slow device safety: The detection in polling may cross the cut-off time (for example, it starts at 0.035s and ends at 0.25s), and the CD number appears just after that. After the timeout, another check will be made.
        if (recordedCd <= 0)
        {
            using (var region = _runtime.CaptureToRectArea())
            {
                var cd = AfterUseSkill(region);
                recordedCd = ESkillCdTracker.Record(Name, cd);
            }
        }

        if (recordedCd <= 0)
        {
            recordedCd = ESkillCdTracker.ApplyFallback(Name);
        }

        if (recordedCd > 0)
        {
            Logger.LogInformation(hold ? "{Name} Long press elemental combat skill, cd: {Cd} seconds" : "{Name} Click elemental combat skill, cd: {Cd} seconds", Name,
                Math.Round(recordedCd, 2));
        }
    }

    /// <summary>
    /// After using the callback of elemental combat skills, please note that it will not detect whether you need to run the Seven-Heaven Idol here <br/>
    /// It will be called in the UseSkill method. If you do not use UseSkill but remember to call this method after releasing the skill.
    /// </summary>
    /// <returns>Current skill CD</returns>
    public double AfterUseSkill(ImageRegion? givenRegion = null)
    {
        LastSkillTime = DateTime.UtcNow;
        if (ManualSkillCd > 0)
        {
            return GetSkillCdSeconds();
        }

        // The caller is responsible for releasing the screenshots passed in by the caller. The method only releases the screenshots it created.
        // Public contract: 0 means not recorded to CD (ready or not read number) for the caller to retry/recover the truth
        if (givenRegion != null)
        {
            return ReadSkillCdFromScreenshot(givenRegion).Cd ?? 0;
        }

        using var region = _runtime.CaptureToRectArea();
        return ReadSkillCdFromScreenshot(region).Cd ?? 0;
    }

    /// <summary>
    /// Determine E skill status from screenshots and read remaining CD: <see cref="EnableESkillClassify"/> when enabled
    /// First use <see cref="IsESkillReadyByClassify"/> classification judgment,
    /// Only when Cooldown is explicitly determined, OCR reads the specific remaining seconds; ready returns 0;
    /// When not enabled, the State is always Unknown, and only OCR extracts the CD value;
    /// No OCR when unknown (insufficient confidence/role mismatch), to avoid misreading and contaminating records when the screenshot’s ownership is uncertain.
    /// Note that OCR may not be able to read the number in the Cooldown state (<see cref="Cd"/> is <c>null</c>), and the caller must refer to the State.
    /// </summary>
    private (SkillCdState State, double? Cd) ReadSkillCdFromScreenshot(ImageRegion imageRegion, bool onlyCode01Ready = true)
    {
        // Classification recognition is not enabled (default): no status classification is performed, State is always Unknown, and only OCR extracts CD numbers.
        if (!EnableESkillClassify)
        {
            var ocrCd = ReadSkillCdByOcr(imageRegion);
            if (ocrCd > 0)
            {
                ESkillCdTracker.Record(Name, ocrCd.Value);
            }
            return (SkillCdState.Unknown, ocrCd);
        }

        var (State, Code) = IsESkillReadyByClassify(imageRegion, onlyCode01Ready);
        if (State == SkillCdState.Ready)
        {
            // Only the Ready of the original E (number "01") is cleared OcrSkillCd
            // Ready of special status skills (02/03...) is not cleared
            if (string.Equals(Code, "01", StringComparison.OrdinalIgnoreCase))
            {
                OcrSkillCd = DateTime.UtcNow;
            }
            return (SkillCdState.Ready, 0);
        }

        // OCR reads specific seconds only if the classifier explicitly determines Cooldown
        // When Unknown (insufficient confidence/role mismatch), the ownership of the screenshot is questionable, and OCR is not used to avoid misreading contaminated records.
        if (State == SkillCdState.Cooldown)
        {
            var cd = ReadSkillCdByOcr(imageRegion);
            if (cd > 0)
            {
                ESkillCdTracker.Record(Name, cd.Value);
            }
            return (State, cd);
        }

        // Unknown
        return (State, null);
    }

    /// <summary>
    /// Identify whether elemental combat skills are in the CD based on Ocr
    /// Lower right 267x132
    /// 77x77
    /// </summary>
    /// <returns>Remaining CD seconds recognized; <c>null</c> when no number is read (<see cref="OcrSkillCd"/> is credited when a valid CD is read) </returns>
    private double? ReadSkillCdByOcr(ImageRegion imageRegion)
    {
        using var eRa = imageRegion.DeriveCrop(AutoFightAssets.Get(imageRegion).ECooldownRect);
        using var eRaWhite = OpenCvCommonHelper.InRangeHsv(eRa.SrcMat, new Scalar(0, 0, 235), new Scalar(0, 25, 255));
        var text = OcrFactory.Paddle.OcrWithoutDetector(eRaWhite);
        var cd = StringUtils.TryParseDouble(text);
        if (cd is > 0 && cd <= CombatAvatar.SkillCd)
        {
            OcrSkillCd = DateTime.UtcNow.AddSeconds(cd);
            return cd;
        }

        return null;
    }


    /// <summary>
    /// Use Elemental Burst Q
    /// Q release waits for 2s. If it times out, it is considered that there is no Q skill.
    /// </summary>
    public void UseBurst()
    {
        using (AvatarRecognition.BeginExclusiveOperation())
        {
            // Return immediately to the CD and try to release the remaining scenes
            using var region1 = _runtime.CaptureToRectArea();
            if (IsBurstReadyByClassify(region1) != BurstReadyState.Ready)
            {
                // Logger.LogInformation("Q is in CD, skip");
                return;
            }

            for (var i = 0; i < 10; i++)
            {
                if (Ct is { IsCancellationRequested: true })
                {
                    return;
                }

                // Logger.LogInformation("Release Q");
                InputHub.Foreground.SimulateAction(GIActions.ElementalBurst);
                _runtime.Sleep(200, Ct);

                using var region = _runtime.CaptureToRectArea();
                ThrowWhenDefeated(_runtime, _config, region, Ct);

                if (!PartyAvatarSideIndexHelper.HasAnyIndexRect(region))
                {
                    // Failure to find the character number block means that the skill is released successfully.
                    _runtime.Sleep(1500, Ct);
                    return;
                }
                else
                {
                    // Find the number block to determine whether you have entered CD. Four-star characters do not have ultimate move animations.
                    if (IsBurstReadyByClassify(region) != BurstReadyState.Ready)
                    {
                        // Logger.LogInformation("CD detected after releasing Q");
                        _runtime.Sleep(1500, Ct);
                        return;
                    }
                }
            }
        }
    }

    /// <summary>
    /// Use the ONNX classifier to determine whether the Q burst of the current character on the field is ready (only valid for characters on the field)
    /// </summary>
    internal static BurstReadyState IsBurstReadyByClassify(ImageRegion imageRegion)
    {
        using var qRa = imageRegion.DeriveCrop(AutoFightAssets.Get(imageRegion).QRectForClassify);
        var result = QBurstClassifierLazy.Value.Predictor.Classify(qRa.CacheImage);
        var topClass = result.GetTopClass();
        var topClassName = topClass.Name.Name;
        // Logger.LogInformation("Q skill cooling classification: {ClassName}, confidence level: {Confidence:F2}", topClassName, topClass.Confidence);

        // When the confidence level is insufficient, it will directly return to unknown to avoid misjudgment leading to missed/random placement.
        if (topClass.Confidence <= 0.7)
        {
            // Logger.LogInformation("Insufficient confidence in Q skill cooling classification: {Confidence:F2}, category: {ClassName}", topClass.Confidence, topClassName);
            return BurstReadyState.Unknown;
        }

        if (topClassName.Contains("cd 1", StringComparison.OrdinalIgnoreCase))
        {
            return BurstReadyState.Cooldown;
        }

        if (topClassName.Contains("energy 1 cd 0", StringComparison.OrdinalIgnoreCase))
        {
            return BurstReadyState.Ready;
        }

        return BurstReadyState.Unknown;
    }

    /// <summary>
    /// Use the ONNX classifier to determine whether the E skill (elemental combat skill) of the current character on the field is ready (only valid for characters on the field)
    /// </summary>
    /// <param name="onlyCode01Ready">
    /// Numbered segment (3rd segment) strategy:
    /// <list type="bullet">
    /// <item><c>true</c> (Default): Only "01" is considered ready, other numbers (special status icons after the E skill is turned on) are conservatively considered to be on cooldown. </item>
    /// <item><c>false</c>: Any number participates in the readiness determination, and Ready will not be blocked based on the number. </item>
    /// </list>
    /// </param>
    public (SkillCdState State, string? Code) IsESkillReadyByClassify(ImageRegion imageRegion, bool onlyCode01Ready = true)
    {
        var eRect1080 = AutoFightAssets.Get(imageRegion).ERectForClassify;
        using var eRa = imageRegion.DeriveCrop(eRect1080);
        YoloResult<Classification> result;
        lock (ESkillClassifierLock)
        {
            result = ESkillClassifierLazy.Value.Predictor.Classify(eRa.CacheImage);
        }
        var topClass = result.GetTopClass();
        var topClassName = topClass.Name.Name;
        // Logger.LogInformation("E Skill Readiness Classification: {ClassName}, Confidence: {Confidence:F2}", topClassName, topClass.Confidence);

        (SkillCdState State, string? Code) classifyResult;

        // When the confidence level is insufficient, it will directly return to unknown to avoid misjudgment leading to missed/random placement.
        if (topClass.Confidence <= 0.7)
        {
            // Logger.LogInformation("E Skill Readiness Classification Confidence Insufficient: {Confidence:F2}, Category: {ClassName}", topClass.Confidence, topClassName);
            classifyResult = (SkillCdState.Unknown, null);
        }
        else
        {
            // The actual output category name format of the e_classify_sim model: "<前缀> <角色名> <编号> <状态>",
            // Actual test sample: "S Arlecchino 01 nocd" (confidence 1.0) means no cooling/ready.
            // The second paragraph is the English name of the character, which is compared case-insensitively with the CombatAvatar.NameEn of the current Avatar;
            // A mismatch indicates that the classification result does not belong to this character (the character is not covered by the model or the screenshot is misaligned with the current Avatar). Unknown is returned to avoid misjudgment.
            var parts = topClassName.Split(' ');
            if (parts.Length < 4 ||
                !string.Equals(parts[1], CombatAvatar.NameEn, StringComparison.OrdinalIgnoreCase))
            {
                classifyResult = (SkillCdState.Unknown, null);
            }
            else
            {
                // The numbered segment (segment 3) must be "01" to be considered ready; other numbers correspond to the special status icon after the E skill is turned on.
                // Conservatively consider it to be on cooldown to avoid misjudging the skill as being ready and misplacing the skill in this state.
                if (onlyCode01Ready &&
                    !string.Equals(parts[2], "01", StringComparison.OrdinalIgnoreCase))
                {
                    classifyResult = (SkillCdState.Cooldown, parts[2]);
                }
                else if (topClassName.Contains("nocd", StringComparison.OrdinalIgnoreCase))
                {
                    classifyResult = (SkillCdState.Ready, parts[2]);
                }
                // Cooling state measured sample: "S Arlecchino 01 cd"
                // The order is important: nocd contains the cd substring, nocd must be judged first and then cd.
                else if (topClassName.Contains("cd", StringComparison.OrdinalIgnoreCase))
                {
                    classifyResult = (SkillCdState.Cooldown, parts[2]);
                }
                else
                {
                    classifyResult = (SkillCdState.Unknown, parts[2]);
                }
            }
        }

        // The recognition results are written to the VM, and the module that needs to be displayed (such as AutoComboRunTask) subscribes to INPC and draws it after the change (data and display are decoupled)
        var domainToCaptureFactor = (double)_runtime.SystemInfo.CaptureAreaRect.Width / imageRegion.Width;
        var eRectCapture = new Rect((int)(eRect1080.X * domainToCaptureFactor), (int)(eRect1080.Y * domainToCaptureFactor),
            (int)(eRect1080.Width * domainToCaptureFactor), (int)(eRect1080.Height * domainToCaptureFactor));
        ESkillClassifyViewModel.Instance.Result = new ESkillClassifyResult
        {
            State = classifyResult.State,
            Code = classifyResult.Code,
            AvatarName = CombatAvatar.Name,
            ClassifyRect = eRectCapture.ToWindowsRectangle(),
            TextPosition = new System.Windows.Point(eRectCapture.X, eRectCapture.Y - 24 * domainToCaptureFactor),
        };
        return classifyResult;
    }

    // /// <summary>
    // /// Is the element burst in CD?
    // /// Lower right 157x165
    // /// 110x110
    // /// </summary>
    // public double GetBurstCurrentCd(CaptureContent content)
    // {
    //     var qRa = content.CaptureRectArea.Crop(AutoFightAssets.Get(content.CaptureRectArea).QRect);
    //     var text = OcrFactory.Paddle.Ocr(qRa.SrcGreyMat);
    //     return StringUtils.TryParseDouble(text);
    // }

    /// <summary>
    /// sprint
    /// </summary>
    public void Dash(int ms = 0)
    {
        if (Ct is { IsCancellationRequested: true })
        {
            return;
        }

        if (ms == 0)
        {
            ms = 200;
        }

        InputHub.Foreground.SimulateAction(GIActions.SprintMouse, KeyType.KeyDown);
        _runtime.Sleep(ms); // Sprint cannot be canceled by cts
        InputHub.Foreground.SimulateAction(GIActions.SprintMouse, KeyType.KeyUp);
    }

    public void Walk(string key, int ms)
    {
        if (Ct is { IsCancellationRequested: true })
        {
            return;
        }

        User32.VK vk = User32.VK.VK_NONAME;
        if (key == "w")
        {
            vk = GIActions.MoveForward.ToActionKey().ToVK();
        }
        else if (key == "s")
        {
            vk = GIActions.MoveBackward.ToActionKey().ToVK();
        }
        else if (key == "a")
        {
            vk = GIActions.MoveLeft.ToActionKey().ToVK();
        }
        else if (key == "d")
        {
            vk = GIActions.MoveRight.ToActionKey().ToVK();
        }

        if (vk == User32.VK.VK_NONAME)
        {
            return;
        }

        InputHub.Foreground.Keyboard.KeyDown(vk);
        _runtime.Sleep(ms); // Walking cannot be canceled by cts
        InputHub.Foreground.Keyboard.KeyUp(vk);
    }

    /// <summary>
    /// mobile camera
    /// </summary>
    /// <param name="pixelDeltaX"> Negative numbers shift left, positive numbers shift right </param>
    /// <param name="pixelDeltaY"></param>
    public void MoveCamera(int pixelDeltaX, int pixelDeltaY)
    {
        InputHub.Foreground.Mouse.MoveMouseBy(pixelDeltaX, pixelDeltaY);
    }

    /// <summary>
    /// wait
    /// </summary>
    /// <param name="ms"></param>
    public void Wait(int ms)
    {
        _runtime.Sleep(ms); // The wait should not be canceled by cts due to the presence of macro operations
    }

    /// <summary>
    /// wait for completion
    /// </summary>
    public void Ready()
    {
        _runtime.Sleep(10, Ct);

        for (int i = 0; i < 20; i++)
        {
            if (Ct is { IsCancellationRequested: true })
            {
                return;
            }

            using var region = _runtime.CaptureToRectArea();
            // Wait for the character number block to appear
            if (PartyAvatarSideIndexHelper.HasAnyIndexRect(region))
            {
                region.Dispose();
                return;
            }

            _runtime.Sleep(150, Ct);
        }
    }

    /// <summary>
    ///
    /// Calculate whether E skill is good or not based on cd
    /// </summary>
    /// <param name="skillCd">Forced skill CD</param>
    /// Does <param name="printLog">log output </param>
    /// <returns>Is it better</returns>
    public bool IsSkillReady(bool printLog = false)
    {
        var cd = GetSkillCdSeconds();
        if (cd > 0)
        {
            if (printLog)
            {
                Logger.LogInformation("The E skill of {Name} is not ready, and the CD is {Seconds} seconds.", Name, Math.Round(cd, 2));
            }

            return false;
        }

        return true;
    }

    /// <summary>
    /// Three states of the E skill from a pure OCR perspective: only based on the OCR record (<see cref="OcrSkillCd"/>) and the last use time
    /// (<see cref="LastSkillTime"/>)’s relative newness judgment record reliability.
    /// </summary>
    private SkillCdState GetSkillCdStateFromRecord()
    {
        // OCR record is later than last used → record is trusted
        if (OcrSkillCd > LastSkillTime)
        {
            return DateTime.UtcNow > OcrSkillCd ? SkillCdState.Ready : SkillCdState.Cooldown;
        }

        // never used (default time) → ready; otherwise the record is expired (used but not read to CD)
        return LastSkillTime == default ? SkillCdState.Ready : SkillCdState.Unknown;
    }

    /// <summary>
    /// Gets the combined three-state cooldown status of the E skill (Ready/Cooling/Unknown).
    /// Priority: <see cref="ManualSkillCd"/> Manual configuration → Visual judgment for characters on the field (<see cref="IsESkillReadyByClassify"/>) → Reuse screenshots to run OCR and read CD → <see cref="GetSkillCdStateFromRecord"/> OCR perspective estimation.
    /// Vision judgment is only valid for on-field characters; background characters or vision returns Unknown when downgraded to OCR estimation.
    /// </summary>
    /// <param name="onlyCode01Ready">
    /// Passthrough to <see cref="IsESkillReadyByClassify"/>:
    /// <c>true</c> (Default) Only the original E (number "01") is ready to return Ready, special status skills (02/03...) are considered Cooldown;
    /// When <c>false</c>, the special status skill ready also returns Ready, but clearing <see cref="OcrSkillCd"/> still only takes effect on the number "01" (the special status skill Ready does not pollute the original E's OCR perspective record).
    /// </param>
    public SkillCdState GetSkillCdState(bool onlyCode01Ready = true)
    {
        // Manual configuration: directly judge based on the last release time + manual CD
        if (ManualSkillCd > 0)
        {
            var dif = DateTime.UtcNow - LastSkillTime;
            return ManualSkillCd > dif.TotalSeconds ? SkillCdState.Cooldown : SkillCdState.Ready;
        }

        // Priority is given to visual judgment for characters on the field: Use ONNX classifier to determine E skill status, and return first when the confidence level is sufficient
        using (var region = _runtime.CaptureToRectArea())
        {
            var context = new AvatarActiveCheckContext();
            if (CombatScenes.GetActiveAvatarIndex(region, context) == Index)
            {
                var (state, _) = ReadSkillCdFromScreenshot(region, onlyCode01Ready);
                if (state != SkillCdState.Unknown)
                {
                    return state;
                }

                // state == Unknown → falls to OCR record calculation
            }
            // Background role → Perform OCR record calculation
        }

        return GetSkillCdStateFromRecord();
    }

    /// <summary>
    /// Reset E skill usage record (<see cref="OcrSkillCd"/> and <see cref="LastSkillTime"/>)
    /// </summary>
    public void ResetSkillCdRecord()
    {
        OcrSkillCd = default;
        LastSkillTime = default;
    }

    /// <summary>
    /// Calculate how long the CD is left since the last time the skill was used.
    /// </summary>
    /// <returns></returns>
    public double GetSkillCdSeconds()
    {
        switch (ManualSkillCd)
        {
            case < 0:
                {
                    var now = DateTime.UtcNow;
                    // If the skill has not been released through OCR, the last time plus the longest skill time
                    var maxCd = Math.Max(CombatAvatar.SkillHoldCd, CombatAvatar.SkillCd);
                    var target =
                        LastSkillTime >= OcrSkillCd
                            ? LastSkillTime.AddSeconds(Math.Max(CombatAvatar.SkillHoldCd, CombatAvatar.SkillCd))
                            : OcrSkillCd;
                    var result = now > target ? 0d : (target - now).TotalSeconds;
                    if (!(result > maxCd)) return result;
                    Logger.LogWarning("{Name}’s current skill CD is greater than its maximum skill CD {MaxCd}. This is a bug if you haven't adjusted the system time.", Name, maxCd);
                    return maxCd;
                }
            case > 0:
                {
                    // User settings, so it is calculated directly based on the last time the skill was released.
                    var dif = DateTime.UtcNow - LastSkillTime;
                    if (ManualSkillCd > dif.TotalSeconds)
                    {
                        return ManualSkillCd - dif.TotalSeconds;
                    }

                    break;
                }
        }

        return 0;
    }

    /// <summary>
    /// Trusted version of calculating remaining skill CD: same origin as <see cref="GetSkillCdState"/>, based only on
    /// <see cref="ManualSkillCd"/> Manual configuration with <see cref="OcrSkillCd"/> OCR recording,
    /// Do not use <see cref="CombatAvatar.SkillCd"/> for calculations (not allowed for characters whose CD starts after the duration ends).
    /// Return value three-state: &gt;0 Seconds remaining in cooling; 0 confirmed ready; null unknown (used but not read to CD).
    /// </summary>
    public double? GetSkillCdSecondsV2()
    {
        if (ManualSkillCd > 0)
        {
            // User settings are calculated directly from the last time the skill was released; there is no unknown state in manual configuration
            var dif = DateTime.UtcNow - LastSkillTime;
            return ManualSkillCd > dif.TotalSeconds ? ManualSkillCd - dif.TotalSeconds : 0;
        }

        // The trustworthiness judgment of OCR records is consistent with GetOcrSkillCdState: only records later than the latest usage time are recognized
        if (OcrSkillCd > LastSkillTime)
        {
            var remaining = (OcrSkillCd - DateTime.UtcNow).TotalSeconds;
            return remaining > 0 ? remaining : 0;
        }

        // Never used → ready; used but record expired/missing → unknown
        return LastSkillTime == default ? 0 : null;
    }

    /// <summary>
    /// Waiting for skill CD
    /// </summary>
    /// <param name="ct">CancellationToken</param>
    public async Task WaitSkillCd(CancellationToken ct = default)
    {
        // Get CD time
        if (IsSkillReady())
        {
            return;
        }

        var s = GetSkillCdSeconds() + 0.2;
        Logger.LogInformation("{Name}’s E skill CD has not ended yet, wait {Seconds} seconds", Name, Math.Round(s, 2));
        await _runtime.Delay((int)Math.Ceiling(s * 1000), ct);
    }

    /// <summary>
    /// jump
    /// </summary>
    public void Jump()
    {
        InputHub.Foreground.SimulateAction(GIActions.Jump);
    }

    /// <summary>
    /// Blow
    /// </summary>
    public void Charge(int ms = 0)
    {
        // The default slam lasts for 1 second; it must be normalized before the specialization is dispatched, otherwise the specialization handler will receive an exception when receiving ms=0
        if (ms == 0)
        {
            ms = 1000;
        }

        if (AvatarSpecialAction.ExecuteSpecializedAction(_runtime, this, "Charge", Name, new ActionArgs(Ms: ms))) return;

        InputHub.Foreground.SimulateAction(GIActions.NormalAttack, KeyType.KeyDown);
        _runtime.Sleep(ms);
        InputHub.Foreground.SimulateAction(GIActions.NormalAttack, KeyType.KeyUp);
    }

    public void MouseDown(string key = "left")
    {
        key = key.ToLower();
        if (key == "left")
        {
            InputHub.Foreground.Mouse.LeftButtonDown();
        }
        else if (key == "right")
        {
            InputHub.Foreground.Mouse.RightButtonDown();
        }
        else if (key == "middle")
        {
            InputHub.Foreground.Mouse.MiddleButtonDown();
        }
    }

    public void MouseUp(string key = "left")
    {
        key = key.ToLower();
        if (key == "left")
        {
            InputHub.Foreground.Mouse.LeftButtonUp();
        }
        else if (key == "right")
        {
            InputHub.Foreground.Mouse.RightButtonUp();
        }
        else if (key == "middle")
        {
            InputHub.Foreground.Mouse.MiddleButtonUp();
        }
    }

    public void Click(string key = "left")
    {
        key = key.ToLower();
        if (key == "left")
        {
            InputHub.Foreground.Mouse.LeftButtonClick();
        }
        else if (key == "right")
        {
            InputHub.Foreground.Mouse.RightButtonClick();
        }
        else if (key == "middle")
        {
            InputHub.Foreground.Mouse.MiddleButtonClick();
        }
    }

    public void MoveBy(int x, int y)
    {
        using (AvatarRecognition.BeginExclusiveOperation())
        {
            // Scale the displacement according to the DPI of this runtime environment (consistent with the result of GlobalMethod.MoveMouseBy when the default script DPI is 1),
            // No longer go through script global methods to avoid relying on the static state of the script host
            var dpi = _runtime.SystemInfo.DpiScale;
            InputHub.Foreground.Mouse.MoveMouseBy((int)(x * dpi), (int)(y * dpi));
        }
    }

    public void Scroll(int scrollAmountInClicks)
    {
        InputHub.Foreground.Mouse.VerticalScroll(scrollAmountInClicks);
    }

    // Mouse keys (VK_LBUTTON, VK_RBUTTON, VK_MBUTTON, VK_XBUTTON1, VK_XBUTTON2) are converted from input channels to corresponding mouse keys
    public void KeyDown(string key)
    {
        InputHub.Foreground.Keyboard.KeyDown(KeyBindingsSettingsPageViewModel.MappingKey(User32Helper.ToVk(key)));
    }

    public void KeyUp(string key)
    {
        InputHub.Foreground.Keyboard.KeyUp(KeyBindingsSettingsPageViewModel.MappingKey(User32Helper.ToVk(key)));
    }

    public void KeyPress(string key)
    {
        InputHub.Foreground.Keyboard.KeyPress(KeyBindingsSettingsPageViewModel.MappingKey(User32Helper.ToVk(key)));
    }

    /// <summary>
    /// Find role cd from configuration string
    /// Returns -1 if only the character name is found, returns null if no character is found.
    /// </summary>
    /// <param name="avatarName">Character name</param>
    /// <param name="input">Sequence</param>
    /// <returns></returns>
    public static double? ParseActionSchedulerByCd(string avatarName, string input)
    {
        if (string.IsNullOrEmpty(input) || string.IsNullOrEmpty(avatarName))
            return null;

        var searchIndex = input.Length - 1;

        while (true)
        {
            // Reverse search for the last occurrence of a character's name
            var foundIndex = input.LastIndexOf(avatarName, searchIndex, StringComparison.Ordinal);
            if (foundIndex == -1) return null;

            // Validate forward bounds (semicolon or string start)
            var startValid = foundIndex == 0 ||
                             input[foundIndex - 1] == ';';

            // Validate backward boundaries (comma or semicolon/string endpoint)
            var endValid = foundIndex + avatarName.Length == input.Length ||
                           input[foundIndex + avatarName.Length] == ',' ||
                           input[foundIndex + avatarName.Length] == ';';

            if (startValid && endValid)
            {
                var valueStart = foundIndex + avatarName.Length;
                // Process the numerical part after the comma
                if (valueStart >= input.Length || input[valueStart] != ',') return -1;
                var valueEnd = input.IndexOf(';', valueStart);
                if (valueEnd == -1) valueEnd = input.Length;

                if (double.TryParse(input.AsSpan(valueStart + 1, valueEnd - valueStart - 1),
                        out var result))
                {
                    return result;
                }

                // There is a character name but no numerical value
                return -1;
            }

            // Update search scope and continue searching
            searchIndex = foundIndex - 1;
            if (searchIndex < 0) break;
        }

        return null;
    }
}
