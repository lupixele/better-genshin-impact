using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.Core.Recognition.OpenCv;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Assets;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Model;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Helpers.Extensions;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static BetterGenshinImpact.GameTask.Common.TaskControl;
using Point = OpenCvSharp.Point;

namespace BetterGenshinImpact.GameTask.AutoGeniusInvokation;

/// <summary>
/// Used to control games.
/// Created by <see cref="AutoGeniusInvokationTask"/> each time the automatic Seven Saints Summon is run, only the running environment passed in when created is operated;
/// The material is cached in <see cref="AutoGeniusInvokationAssets"/> according to the screen size and is not cached with the instance.
/// </summary>
public class GeniusInvokationControl
{
    private readonly ILogger<GeniusInvokationControl> _logger = App.GetLogger<GeniusInvokationControl>();

    /// <summary>
    /// The running environment used in this run: screenshots, focus checks, and capture area coordinates all use this
    /// </summary>
    private readonly GameRuntime _runtime;

    private AutoGeniusInvokationConfig _config;

    /// <summary>
    /// Create a game control object for an automatic summon of the Seven Saints
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    /// <param name="config">Configure root </param>
    public GeniusInvokationControl(GameRuntime runtime, AllConfig config)
    {
        _runtime = runtime;
        var captureRect = runtime.SystemInfo.ScaleMax1080PCaptureRect;
        _assets = AutoGeniusInvokationAssets.Get(captureRect.Width, captureRect.Height);
        _actionPhaseDiceMats = _assets.ActionPhaseDiceMats;
        _config = config.AutoGeniusInvokationConfig;
    }

    public static bool OutputImageWhenError = true;

    private CancellationToken _ct;

    private readonly AutoGeniusInvokationAssets _assets;
    private IReadOnlyDictionary<string, Mat> _actionPhaseDiceMats;

    // private IGameCapture? _gameCapture;

    public void Init(CancellationToken ct)
    {
        _ct = ct;
        // _gameCapture = taskParam.Dispatcher.GameCapture;
    }

    public void Sleep(int millisecondsTimeout)
    {
        CheckTask();
        Thread.Sleep(millisecondsTimeout);
        var sleepDelay = _config.SleepDelay;
        if (sleepDelay > 0)
        {
            Thread.Sleep(sleepDelay);
        }
    }

    public Mat CaptureGameMat()
    {
        using var capture = _runtime.CaptureToRectArea();
        return capture.SrcMat.Clone();
    }

    public Mat CaptureGameGreyMat()
    {
        using var capture = _runtime.CaptureToRectArea();
        return capture.CacheGreyMat.Clone();
    }

    public ImageRegion CaptureGameRectArea()
    {
        return _runtime.CaptureToRectArea();
    }

    private RecognitionObject GetRecognitionObject(string objectName)
    {
        return RecognitionAssets.Get("AutoGeniusInvokation", objectName, _runtime.SystemInfo);
    }

    private static RecognitionObject GetRecognitionObject(string objectName, Region region)
    {
        return RecognitionAssets.Get("AutoGeniusInvokation", objectName, region);
    }

    public void CheckTask()
    {
        NewRetry.Do(() =>
        {
            if (_ct is { IsCancellationRequested: true })
            {
                return;
            }

            _runtime.TrySuspend();
            if (!_runtime.IsOperable())
            {
                var name = SystemControl.GetActiveByProcess();
                _logger.LogWarning($"The currently focused window is: {name}, not Genshin Impact, paused");
                throw new RetryException("The currently focused window is not Genshin Impact");
            }
        }, TimeSpan.FromSeconds(1), 100);

        if (_ct is { IsCancellationRequested: true })
        {
            throw new TaskCanceledException("Task canceled");
        }
    }

    public void CommonDuelPrepare()
    {
        // 1. Select initial hand
        Sleep(1000);
        _logger.LogInformation("Start choosing your initial hand");
        while (!ClickConfirm())
        {
            // Loop waiting for card selection screen
            Sleep(1000);
        }

        _logger.LogInformation("Click to confirm");

        // 2. Choose a character to play in the battle
        // Select the second character here, Thor
        _logger.LogInformation("Wait 3 seconds for game preparation...");
        Sleep(3000);

        // Is it the character selection interface?
        NewRetry.Do(IsInCharacterPickRetryThrowable, TimeSpan.FromSeconds(0.8), 20);
        _logger.LogInformation("It is recognized that you are already in the character battle interface, wait for 1.5s");
        Sleep(1500);
    }

    public void SortActionPhaseDiceMats(HashSet<ElementalType> elementSet)
    {
        _actionPhaseDiceMats = _actionPhaseDiceMats.OrderByDescending(kvp =>
            {
                for (var i = 0; i < elementSet.Count; i++)
                {
                    if (kvp.Key == elementSet.ElementAt(i).ToLowerString())
                    {
                        return i;
                    }
                }

                return -1;
            })
            .ToDictionary(x => x.Key, x => x.Value);
        // Print the sorted order
        var msg = _actionPhaseDiceMats.Aggregate("",
            (current, kvp) => current + $"{kvp.Key.ToElementalType().ToChinese()}| ");
        _logger.LogDebug("Current dice sorting: {Msg}", msg);
    }

    /// <summary>
    /// Get three of our character card areas
    /// </summary>
    /// <returns></returns>
    public List<Rect> GetCharacterRects()
    {
        using var srcMat = CaptureGameMat();
        var halfHeight = srcMat.Height / 2;
        using var bottomMat = new Mat(srcMat, new Rect(0, halfHeight, srcMat.Width, srcMat.Height - halfHeight));

        var lowPurple = new Scalar(235, 245, 198);
        var highPurple = new Scalar(255, 255, 236);
        using var gray = OpenCvCommonHelper.Threshold(bottomMat, lowPurple, highPurple);

        // Horizontally projected onto the y-axis, there is normally only one continuous area
        var h = ArithmeticHelper.HorizontalProjection(gray);

        // y-axis confirms the continuous area from top to bottom
        int y1 = 0, y2 = 0;
        int start = 0;
        var inLine = false;
        for (int i = 0; i < h.Length; i++)
        {
            // Histogram
            if (OutputImageWhenError)
            {
                Cv2.Line(bottomMat, 0, i, h[i], i, Scalar.Yellow);
            }

            if (h[i] > h.Average() * 10)
            {
                if (!inLine)
                {
                    //Entering the character area from blank space, record mark
                    inLine = true;
                    start = i;
                }
            }
            else if (inLine)
            {
                //From a continuous area to a blank area
                inLine = false;

                if (y1 == 0)
                {
                    y1 = start;
                    if (OutputImageWhenError)
                    {
                        Cv2.Line(bottomMat, 0, y1, bottomMat.Width, y1, Scalar.Red);
                    }
                }
                else if (y2 == 0 && i - y1 > 20)
                {
                    y2 = i;
                    if (OutputImageWhenError)
                    {
                        Cv2.Line(bottomMat, 0, y2, bottomMat.Width, y2, Scalar.Red);
                    }

                    break;
                }
            }
        }

        if (y1 == 0 || y2 == 0)
        {
            _logger.LogWarning("The character card area is not recognized (Y-axis)");
            if (OutputImageWhenError)
            {
                Cv2.ImWrite("log\\character_card_error.jpg", bottomMat);
            }

            throw new RetryException("Character area not obtained");
        }

        //if (y1 < windowRect.Height / 2 || y2 < windowRect.Height / 2)
        //{
        //    MyLogger.Warn("The recognized character card area (Y-axis) error: y1:{} y2:{}", y1, y2);
        //    if (OutputImageWhenError)
        //    {
        //        Cv2.ImWrite("log\\character_card_error.jpg", bottomMat);
        //    }

        //    throw new RetryException("Character area not obtained");
        //}

        // vertical projection
        var v = ArithmeticHelper.VerticalProjection(gray);

        inLine = false;
        start = 0;
        var colLines = new List<int>();
        //Start identifying segmentation points based on projection values
        for (int i = 0; i < v.Length; ++i)
        {
            if (OutputImageWhenError)
            {
                Cv2.Line(bottomMat, i, 0, i, v[i], Scalar.Yellow);
            }

            if (v[i] > h.Average() * 5)
            {
                if (!inLine)
                {
                    //Entering the character area from blank space, record mark
                    inLine = true;
                    start = i;
                }
            }
            else if (i - start > 30 && inLine)
            {
                //From a continuous area to a blank area
                inLine = false;
                if (OutputImageWhenError)
                {
                    Cv2.Line(bottomMat, start, 0, start, bottomMat.Height, Scalar.Red);
                }

                colLines.Add(start);
            }
        }

        if (colLines.Count != 6)
        {
            _logger.LogWarning("The character card area is not recognized (X-axis recognition points{Count})", colLines.Count);
            if (OutputImageWhenError)
            {
                Cv2.ImWrite("log\\character_card_error.jpg", bottomMat);
            }

            throw new RetryException("Character area not obtained");
        }

        var rects = new List<Rect>();
        for (var i = 0; i < colLines.Count - 1; i++)
        {
            if (i % 2 == 0)
            {
                var r = new Rect(colLines[i], halfHeight + y1, colLines[i + 1] - colLines[i],
                    y2 - y1);
                rects.Add(r);
            }
        }

        if (rects == null || rects.Count != 3)
        {
            throw new RetryException("Character area not obtained");
        }

        //_logger.LogInformation("Character card area recognized:{Rects}", rects);

        //Cv2.ImWrite("log\\character_card_success.jpg", bottomMat);
        return rects;
    }

    /// <summary>
    /// Click to capture the relative position of the area
    /// </summary>
    /// <param name="x"></param>
    /// <param name="y"></param>
    /// <returns></returns>
    public void ClickCaptureArea(int x, int y)
    {
        var rect = _runtime.SystemInfo.CaptureAreaRect;
        ClickExtension.Click(rect.X + x, rect.Y + y);
    }

    /// <summary>
    ///  Click the center point of the game screen
    /// </summary>
    public void ClickGameWindowCenter()
    {
        var p = _runtime.SystemInfo.CaptureAreaRect.GetCenterPoint();
        p.Click();
    }

    /*public static Dictionary<string, List<Point>> FindMultiPicFromOneImage(Mat srcMat, Dictionary<string, Mat> imgSubDictionary, double threshold = 0.8)
    {
        var dictionary = new Dictionary<string, List<Point>>();
        foreach (var kvp in imgSubDictionary)
        {
            var list = MatchTemplateHelper.MatchTemplateMulti(srcMat, kvp.Value, threshold);
            dictionary.Add(kvp.Key, list);
            // Mask the results to avoid repeated recognition
            foreach (var point in list)
            {
                Cv2.Rectangle(srcMat, point, new Point(point.X + kvp.Value.Width, point.Y + kvp.Value.Height), Scalar.Black, -1);
            }
        }

        return dictionary;
    }*/

    public static Dictionary<string, List<Point>> FindMultiPicFromOneImage2OneByOne(Mat srcMat,
        IReadOnlyDictionary<string, Mat> imgSubDictionary, double threshold = 0.8)
    {
        var allMatches = new List<TemplateDetection>();
        foreach (var kvp in imgSubDictionary)
        {
            // First retain the original candidates and scores of each template hit, and then perform unified deduplication across templates.
            var matches = MatchTemplateHelper.FindMatches(
                srcMat,
                kvp.Value,
                TemplateMatchModes.CCoeffNormed,
                null,
                threshold,
                -1);

            foreach (var match in matches)
            {
                allMatches.Add(new TemplateDetection(
                    kvp.Key,
                    new Rect(match.Location.X, match.Location.Y, kvp.Value.Width, kvp.Value.Height),
                    match.Score));
            }
        }

        var selectedMatches = new List<TemplateDetection>();
        // Candidates are retained according to their scores from high to low, and the result with the highest score in the overlapping area is taken by default.
        foreach (var candidate in allMatches.OrderByDescending(x => x.Score))
        {
            if (selectedMatches.Any(x => CalculateIou(x.Bounds, candidate.Bounds) >= 0.5))
            {
                continue;
            }

            selectedMatches.Add(candidate);
        }

        var dictionary = new Dictionary<string, List<Point>>();
        foreach (var key in imgSubDictionary.Keys)
        {
            dictionary.Add(key, []);
        }

        // The deduplicated candidates are then backfilled according to element type into the return structure required by the original caller.
        foreach (var match in selectedMatches)
        {
            dictionary[match.Element].Add(match.Bounds.Location);
        }

        return dictionary;
    }

    private static double CalculateIou(Rect first, Rect second)
    {
        var intersection = first.Intersect(second);
        if (intersection.Width <= 0 || intersection.Height <= 0)
        {
            return 0;
        }

        var intersectionArea = (double)intersection.Width * intersection.Height;
        return intersectionArea / (first.Width * first.Height + second.Width * second.Height - intersectionArea);
    }

    private readonly record struct TemplateDetection(string Element, Rect Bounds, double Score);

    /// <summary>
    /// re-roll dice
    /// </summary>
    /// <param name="holdElementalTypes">Reserved element type</param>
    public bool RollPhaseReRoll(params ElementalType[] holdElementalTypes)
    {
        using var gameSnapshot = CaptureGameMat();
        Cv2.CvtColor(gameSnapshot, gameSnapshot, ColorConversionCodes.BGRA2BGR);
        var dictionary = FindMultiPicFromOneImage2OneByOne(gameSnapshot, _assets.RollPhaseDiceMats, 0.73);

        var count = dictionary.Sum(kvp => kvp.Value.Count);

        if (count != 8)
        {
            _logger.LogDebug("The dice rolling interface has recognized {Count} dice and is waiting to try again.", count);
            return false;
        }
        else
        {
            _logger.LogInformation("The dice throwing interface recognized {Count} dice.", count);
        }

        int upper = 0, lower = 0;
        foreach (var kvp in dictionary)
        {
            foreach (var point in kvp.Value)
            {
                if (point.Y < gameSnapshot.Height / 2)
                {
                    upper++;
                }
                else
                {
                    lower++;
                }
            }
        }

        if (upper != 4 || lower != 4)
        {
            _logger.LogInformation("The dice recognition position is wrong, try again");
            return false;
        }

        foreach (var kvp in dictionary)
        {
            // Skip reserved element types
            if (holdElementalTypes.Contains(kvp.Key.ToElementalType()))
            {
                continue;
            }

            // Select to re-vote
            foreach (var point in kvp.Value)
            {
                ClickCaptureArea(point.X + _assets.RollPhaseDiceMats[kvp.Key].Width / 2,
                    point.Y + _assets.RollPhaseDiceMats[kvp.Key].Height / 2);
                Sleep(100);
            }
        }

        return true;
    }

    /// <summary>
    ///  Select hand/re-roll dice Confirm
    /// </summary>
    public bool ClickConfirm()
    {
        using var ra = CaptureGameRectArea();
        var foundRectArea = ra.Find(GetRecognitionObject("ConfirmButton", ra));
        if (!foundRectArea.IsEmpty())
        {
            foundRectArea.Click();
            foundRectArea.Dispose();
            return true;
        }

        return false;
    }

    public void ReRollDice(params ElementalType[] holdElementalTypes)
    {
        // 3. Re-roll the dice
        _logger.LogInformation("Wait for 5 seconds for the dice rolling animation...");

        var msg = holdElementalTypes.Aggregate(" ",
            (current, elementalType) => current + (elementalType.ToChinese() + " "));

        _logger.LogInformation("Keep {Msg} dice", msg);
        Sleep(5000);
        var retryCount = 0;
        // Keep x, universal dice
        while (!RollPhaseReRoll(holdElementalTypes))
        {
            retryCount++;

            if (IsDuelEnd())
            {
                throw new SoloTaskAbortException(SoloTaskResult.Success("The battle is over, stop automatically playing cards!"));
            }

            //MyLogger.Debug("The number of identified dice is incorrect, retrying for the {}th time...", retryCount);
            Sleep(500);
            if (retryCount > 35)
            {
                throw new System.Exception("The number of identified dice is incorrect, the retry times out, and automatic card play stops!");
            }
        }

        ClickConfirm();
        _logger.LogInformation("Select the dice that need to be re-rolled and click to confirm.");

        Sleep(1000);
        // Move mouse to center
        ClickGameWindowCenter();

        _logger.LogInformation("Wait 5 seconds for the opponent to re-roll");
        Sleep(5000);
    }

    public Point MakeOffset(Point p)
    {
        var rect = _runtime.SystemInfo.CaptureAreaRect;
        return new Point(rect.X + p.X, rect.Y + p.Y);
    }

    /// <summary>
    /// Calculate which dice are currently available
    /// </summary>
    /// <returns></returns>
    public Dictionary<string, int> ActionPhaseDice()
    {
        using var srcMat = CaptureGameMat();
        Cv2.CvtColor(srcMat, srcMat, ColorConversionCodes.BGRA2BGR);
        // Recognize the image after cutting it to speed up. The position is useless, so it is more convenient after cutting.
        using var rightMat = CutRight(srcMat, srcMat.Width / 5);
        var dictionary =
            FindMultiPicFromOneImage2OneByOne(rightMat, _actionPhaseDiceMats, 0.7);

        var msg = "";
        var result = new Dictionary<string, int>();
        foreach (var kvp in dictionary)
        {
            result.Add(kvp.Key, kvp.Value.Count);
            msg += $"{kvp.Key.ToElementalType().ToChinese()} {kvp.Value.Count}| ";
        }

        _logger.LogInformation("Current dice status: {Res}", msg);
        return result;
    }

    /// <summary>
    ///  burn cards
    /// </summary>
    public void ActionPhaseElementalTuning(int currentCardCount)
    {
        var rect = _runtime.SystemInfo.CaptureAreaRect;
        var m = InputHub.Foreground.Mouse;
        ClickExtension.Click(rect.X + rect.Width / 2d, rect.Y + rect.Height - 50);
        Sleep(1500);
        if (currentCardCount == 1)
        {
            // The last card is on the right, not in the middle
            ClickExtension.Move(rect.X + rect.Width / 2d + 120, rect.Y + rect.Height - 50);
        }

        m.LeftButtonDown();
        Sleep(100);
        m = ClickExtension.Move(rect.X + rect.Width - 50, rect.Y + rect.Height / 2d);
        Sleep(100);
        m.LeftButtonUp();
    }

    /// <summary>
    /// The fifth of the moon, Ineve, will cause the cards in the hand to be irreconcilable. According to the number of cards in the hand, try from left to right.
    /// </summary>
    private bool ActionPhaseElementalTuningAlternatives(int currentCardCount)
    {
        var rect = _runtime.SystemInfo.CaptureAreaRect;
        var info = _runtime.SystemInfo;
        var m = InputHub.Foreground.Mouse;

        var startY = rect.Y + rect.Height - 50;
        var endX = rect.X + rect.Width - 50;
        var endY = rect.Y + rect.Height / 2d;

        // The starting point (center) and spacing corresponding to the number of cards in the hand
        var table = new Dictionary<int, (double startX, double spacing)>
        {
            {10, (570.0,    120.0)},
            {9,  (570.0,    130.0)},
            {8,  (600.0,    145.0)},
            {7,  (630.0,    160.0)},
            {6,  (620.0,    200.0)},
            {5,  (720.0,    200.0)},
            {4,  (820.0,    200.0)},
            {3,  (920.0,    200.0)},
            {2,  (1020.0,   200.0)},
            {1,  (1120.0,   200.0)}
        };

        if (!table.ContainsKey(currentCardCount))
        {
            _logger.LogWarning("The starting position configuration corresponding to the number of cards in hand was not found: {Count}", currentCardCount);
            return false;
        }

        var (startX, spacing) = table[currentCardCount];

        // Click on the middle position first to make sure the card is expanded
        ClickExtension.Click(rect.X + rect.Width / 2d, rect.Y + rect.Height - 50);
        Sleep(1500);

        // Try from left to right
        for (int idx = 0; idx < currentCardCount; idx++)
        {
            var x = rect.X + startX * info.AssetScale + idx * spacing * info.AssetScale;

            ClickExtension.Click(x, startY);
            Sleep(500);

            m.LeftButtonDown();
            Sleep(100);
            m = ClickExtension.Move(endX, endY);
            Sleep(100);
            m.LeftButtonUp();

            // Wait for animation and confirm
            Sleep(1200);
            if (ActionPhaseElementalTuningConfirm())
            {
                return true;
            }

            _logger.LogWarning("The attempt to burn the card position failed, number of cards in hand: {Count}, position index: {Idx}", currentCardCount, idx);
            ClickGameWindowCenter(); // reset
            Sleep(1000);
        }

        return false;
    }

    /// <summary>
    ///  Burn card confirmation (elemental reconciliation button)
    /// </summary>
    public bool ActionPhaseElementalTuningConfirm()
    {
        var ra = CaptureGameRectArea();
        // Cv2.ImWrite("log\\" + DateTime.Now.ToString("yyyy-MM-dd HH：mm：ss：ffff") + ".png", ra.SrcMat);
        var foundRectArea = ra.Find(GetRecognitionObject("ElementalTuningConfirmButton", ra));
        if (!foundRectArea.IsEmpty())
        {
            foundRectArea.Click();
            return true;
        }

        return false;
    }

    /// <summary>
    /// Click the cut button
    /// </summary>
    /// <returns></returns>
    public void ActionPhasePressSwitchButton()
    {
        var info = _runtime.SystemInfo;
        var x = info.CaptureAreaRect.X + info.CaptureAreaRect.Width - 100 * info.AssetScale;
        var y = info.CaptureAreaRect.Y + info.CaptureAreaRect.Height - 120 * info.AssetScale;

        ClickExtension.Move(x, y).LeftButtonClick();
        Sleep(800); // Wait for the animation to pop up completely

        ClickExtension.Move(x, y).LeftButtonClick();
    }

    /// <summary>
    /// Use skills
    /// </summary>
    /// <param name="skillIndex">Skill number, counting from right to left, starting from 1</param>
    /// <returns>Elemental dice are sufficient</returns>
    public bool ActionPhaseUseSkill(int skillIndex)
    {
        ClickGameWindowCenter(); // reset
        Sleep(500);
        // Skill coordinates are hardcoded (w - 100 * n, h - 120)
        var info = _runtime.SystemInfo;
        var x = info.CaptureAreaRect.X + info.CaptureAreaRect.Width - 100 * info.AssetScale * skillIndex;
        var y = info.CaptureAreaRect.Y + info.CaptureAreaRect.Height - 120 * info.AssetScale;
        ClickExtension.Click(x, y);
        Sleep(1200); // Wait for the animation to pop up completely

        using var ra = CaptureGameRectArea();
        var foundRectArea = ra.Find(GetRecognitionObject("ElementalDiceLackWarning", ra));
        if (foundRectArea.IsEmpty())
        {
            // Click a few times to ensure you get the click
            _logger.LogInformation("Use skill{SkillIndex}", skillIndex);
            ClickExtension.Click(x, y);
            Sleep(500);
            ClickGameWindowCenter(); // reset
            return true;
        }

        return false;
    }

    /// <summary>
    /// Use skills (if there are not enough elemental dice, cards will be burned automatically)
    /// </summary>
    /// <param name="skillIndex">Skill number, counting from right to left, starting from 1</param>
    /// <param name="diceCost">Skill consumption dice count</param>
    /// <param name="elementalType">Consumption dice element type </param>
    /// <param name="duel">Play against </param>
    /// <returns> Whether the hand cards or elemental dice are sufficient </returns>
    public bool ActionPhaseAutoUseSkill(int skillIndex, int diceCost, ElementalType elementalType, Duel duel)
    {
        var dice9RetryCount = 0;
        var retryCount = 0;
        var diceStatus = ActionPhaseDice();
        while (true)
        {
            int dCount = diceStatus.Sum(x => x.Value);
            if (dCount != duel.CurrentDiceCount)
            {
                if (retryCount > 20)
                {
                    throw new System.Exception("The number of dice is not as expected. There are too many retries. An unknown error may have occurred!");
                }

                if (dCount == 9 && duel.CurrentDiceCount == 8 && diceStatus[ElementalType.Omni.ToLowerString()] > 0)
                {
                    dice9RetryCount++;
                    if (dice9RetryCount > 5)
                    {
                        // The problem of identification errors caused by an increase in the number of dice when there is a Jingjing boy in the support area #1
                        // After 5 retries, there are still 9 dice and at least one universal dice. It is very rare for multiple recognitions to occur. At this time, it can be basically considered that the support area exists. Brother Jingjing
                        // TODO: However, this method is not 100% accurate. Support area judgment needs to be added in the future.
                        _logger.LogInformation("The expected number of dice is 8, which should be the starting expectation. After retrying multiple times, the actual number of 9 dice recognized is 5 times.");
                        duel.CurrentDiceCount = 9; // Correct the current number of dice
                        break;
                    }
                }

                _logger.LogInformation("The current number of dice{Count} is not equal to the expected number of dice{Expect}. Try again.", dCount, duel.CurrentDiceCount);
                diceStatus = ActionPhaseDice();
                retryCount++;
                Sleep(1000);
            }
            else
            {
                break;
            }
        }

        int needSpecifyElementDiceCount = diceCost - diceStatus[ElementalType.Omni.ToLowerString()] -
                                          diceStatus[elementalType.ToLowerString()];
        if (needSpecifyElementDiceCount > 0)
        {
            if (duel.CurrentCardCount < needSpecifyElementDiceCount)
            {
                _logger.LogInformation("The current number of cards in hand {Current} is less than the number of cards required to be burned {Expect}, and the skill cannot be released.", duel.CurrentCardCount,
                    needSpecifyElementDiceCount);
                return false;
            }

            _logger.LogInformation("The number of elemental dice currently required is less than {Cost}, and there is still {Lack}. The current number of cards in hand is {Current}, and cards are burned.", diceCost,
                needSpecifyElementDiceCount, duel.CurrentCardCount);

            for (var i = 0; i < needSpecifyElementDiceCount; i++)
            {
                _logger.LogInformation("- Burn the {Count}th card", i + 1);

                // Try to burn cards in the current hand from left to right
                var tuned = ActionPhaseElementalTuningAlternatives(duel.CurrentCardCount);
                if (!tuned)
                {
                    _logger.LogWarning("All attempts to burn cards in the hand failed, and the release of skills was cancelled.");
                    return false;
                }

                Sleep(1000); // Burning card animation
                ClickGameWindowCenter(); // reset
                Sleep(500);
                duel.CurrentCardCount--;
                // The speed of the last card's recovery is slower, please wait a little longer.
                if (duel.CurrentCardCount <= 1)
                {
                    ClickGameWindowCenter(); // reset
                    Sleep(500);
                }
            }
        }

        return ActionPhaseUseSkill(skillIndex);
    }

    /// <summary>
    /// end of round
    /// </summary>
    public void RoundEnd()
    {
        using var ra = CaptureGameRectArea();
        ra.Find(GetRecognitionObject("RoundEndButton", ra), foundRectArea =>
        {
            foundRectArea.Click();
            Sleep(1000); // There is a pop-up animation
            foundRectArea.Click();
            Sleep(300);
        });

        ClickGameWindowCenter(); // reset
    }

    /// <summary>
    /// Is it the character selection interface?
    /// Retryable method
    /// </summary>
    public void IsInCharacterPickRetryThrowable()
    {
        if (!IsInCharacterPick())
        {
            throw new RetryException("Currently not in the character selection interface");
        }
    }

    /// <summary>
    /// Is it the character selection interface?
    /// </summary>
    /// <returns></returns>
    public bool IsInCharacterPick()
    {
        using var ra = CaptureGameRectArea();
        return !ra.Find(GetRecognitionObject("InCharacterPick", ra)).IsEmpty();
    }

    /// <summary>
    /// is it my turn
    /// </summary>
    /// <returns></returns>
    public bool IsInMyAction()
    {
        using var ra = CaptureGameRectArea();
        return !ra.Find(GetRecognitionObject("RoundEndButton", ra)).IsEmpty();
    }

    /// <summary>
    /// Is it the opponent's turn?
    /// </summary>
    /// <returns></returns>
    public bool IsInOpponentAction()
    {
        using var ra = CaptureGameRectArea();
        return !ra.Find(GetRecognitionObject("InOpponentAction", ra)).IsEmpty();
    }

    /// <summary>
    /// Is it the round settlement stage?
    /// </summary>
    /// <returns></returns>
    public bool IsEndPhase()
    {
        using var ra = CaptureGameRectArea();
        return !ra.Find(GetRecognitionObject("EndPhase", ra)).IsEmpty();
    }

    /// <summary>
    /// Whether the character in battle was defeated
    /// </summary>
    /// <returns></returns>
    public bool IsActiveCharacterTakenOut()
    {
        using var ra = CaptureGameRectArea();
        return !ra.Find(GetRecognitionObject("CharacterTakenOut", ra)).IsEmpty();
    }

    /// <summary>
    /// Which characters in battle were defeated?
    /// </summary>
    /// <returns>true means it has been defeated </returns>
    public bool[] WhatCharacterDefeated(List<Rect> rects)
    {
        if (rects == null || rects.Count != 3)
        {
            throw new System.Exception("Failed to obtain the location of our character card");
        }

        using var greyMat = CaptureGameGreyMat();
        var pList = MatchTemplateHelper.MatchTemplateMulti(greyMat, _assets.CharacterDefeatedMat, 0.8);

        var res = new bool[3];
        foreach (var p in pList)
        {
            for (var i = 0; i < rects.Count; i++)
            {
                if (IsOverlap(rects[i],
                        new Rect(p.X, p.Y, _assets.CharacterDefeatedMat.Width, _assets.CharacterDefeatedMat.Height)))
                {
                    res[i] = true;
                }
            }
        }

        return res;
    }

    /// <summary>
    /// Determine whether rectangles overlap
    /// </summary>
    /// <param name="rc1"></param>
    /// <param name="rc2"></param>
    /// <returns></returns>
    public bool IsOverlap(Rect rc1, Rect rc2)
    {
        if (rc1.X + rc1.Width > rc2.X &&
            rc2.X + rc2.Width > rc1.X &&
            rc1.Y + rc1.Height > rc2.Y &&
            rc2.Y + rc2.Height > rc1.Y
           )
        {
            return true;
        }
        else
        {
            return false;
        }
    }

    /// <summary>
    /// Is the game completely over?
    /// </summary>
    /// <returns></returns>
    public bool IsDuelEnd()
    {
        using var ra = CaptureGameRectArea();
        return !ra.Find(GetRecognitionObject("ExitDuelButton", ra)).IsEmpty();
    }

    public Mat CutRight(Mat srcMat, int saveRightWidth)
    {
        srcMat = new Mat(srcMat, new Rect(srcMat.Width - saveRightWidth, 0, saveRightWidth, srcMat.Height));
        return srcMat;
    }

    /// <summary>
    /// waiting for my turn
    /// Our character may die during this period
    /// </summary>
    public void WaitForMyTurn(Duel duel, int waitTime = 0)
    {
        if (waitTime > 0)
        {
            _logger.LogInformation("Wait for the other party to act{Time}s", waitTime / 1000);
            Sleep(waitTime);
        }

        // Determine whether the opponent's action has ended
        var retryCount = 0;
        var inMyActionCount = 0;
        while (true)
        {
            if (IsInMyAction())
            {
                if (IsActiveCharacterTakenOut())
                {
                    DoWhenCharacterDefeated(duel);
                }
                else
                {
                    // Multi-delay 2s // Ensure that the defeated prompt has been displayed
                    inMyActionCount++;
                    if (inMyActionCount == 3)
                    {
                        break;
                    }
                }
            }
            else if (IsDuelEnd())
            {
                throw new SoloTaskAbortException(SoloTaskResult.Success("The battle is over, stop automatically playing cards!"));
            }

            retryCount++;
            if (retryCount >= 60)
            {
                throw new System.Exception("Waiting for the opponent's action to time out and stop automatically playing cards!");
            }

            _logger.LogInformation("The other party is still in action and continues to wait (number of times{Count})...", retryCount);
            Sleep(1000);
        }
    }

    /// <summary>
    /// Waiting for the opponent's turn and the end of the turn phase
    /// Our character may die during this period
    /// </summary>
    public void WaitOpponentAction(Duel duel)
    {
        var rd = new Random();
        Sleep(3000 + rd.Next(1, 1000));
        // Determine whether the opponent's action has ended
        var retryCount = 0;
        while (true)
        {
            if (IsInOpponentAction())
            {
                _logger.LogInformation("The other party is still in action and continues to wait (number of times{Count})...", retryCount);
            }
            else if (IsEndPhase())
            {
                _logger.LogInformation("At the end of the round, continue to wait (number of times{Count})...", retryCount);
            }
            else if (IsInMyAction())
            {
                if (IsActiveCharacterTakenOut())
                {
                    DoWhenCharacterDefeated(duel);
                }
            }
            else if (IsDuelEnd())
            {
                throw new SoloTaskAbortException(SoloTaskResult.Success("The battle is over, stop automatically playing cards!"));
            }
            else
            {
                // You must make at least three judgments to determine the end of the opponent's action.
                if (retryCount > 2)
                {
                    break;
                }
                else
                {
                    _logger.LogError("When waiting for the opponent's turn and the end of the turn phase, the program did not recognize valid content (number of times{Count})...", retryCount);
                }
            }

            retryCount++;
            if (retryCount >= 60)
            {
                throw new System.Exception("Waiting for the opponent's action to time out and stop automatically playing cards!");
            }

            Sleep(1000 + rd.Next(1, 500));
        }
    }

    /// <summary>
    /// After the character is defeated, you need to switch characters.
    /// </summary>
    /// <param name="duel"></param>
    /// <exception cref="SoloTaskAbortException">Thrown when there is no switchable and surviving character in the subsequent strategy, carrying the failure result </exception>
    public void DoWhenCharacterDefeated(Duel duel)
    {
        _logger.LogInformation("The current combat character is defeated and a new combat character needs to be selected.");
        var defeatedArray = WhatCharacterDefeated(duel.CharacterCardRects);

        for (var i = defeatedArray.Length - 1; i >= 0; i--)
        {
            duel.Characters[i + 1].IsDefeated = defeatedArray[i];
        }

        var orderList = duel.GetCharacterSwitchOrder();
        if (orderList.Count == 0)
        {
            throw new SoloTaskAbortException(SoloTaskResult.Failed("no_available_character",
                "In the follow-up action strategy, there are no more switchable and surviving characters, so automatic card play ends (it is recommended to add more actions)"));
        }

        foreach (var j in orderList)
        {
            if (!duel.Characters[j].IsDefeated)
            {
                duel.Characters[j].SwitchWhenTakenOut(this);
                break;
            }
        }

        ClickGameWindowCenter();
        Sleep(2000); // Cutting people animation
    }

    public void AppendCharacterStatus(Character character, Mat greyMat, int hp = -2)
    {
        // Expand the area of ​​the intercepted combat character and clamp it to the image boundary to prevent crossing the boundary.
        var charRect = new Rect(character.Area.X, character.Area.Y,
            character.Area.Width + 40, character.Area.Height + 10).ClampTo(greyMat);
        using var characterMat = new Mat(greyMat, charRect);
        // Identify character abnormal status
        var pCharacterStatusFreeze = MatchTemplateHelper.MatchTemplate(characterMat, _assets.CharacterStatusFreezeMat,
            TemplateMatchModes.CCoeffNormed);
        if (pCharacterStatusFreeze != new Point())
        {
            character.StatusList.Add(CharacterStatusEnum.Frozen);
        }

        var pCharacterStatusDizziness = MatchTemplateHelper.MatchTemplate(characterMat,
            _assets.CharacterStatusDizzinessMat, TemplateMatchModes.CCoeffNormed);
        if (pCharacterStatusDizziness != new Point())
        {
            character.StatusList.Add(CharacterStatusEnum.Frozen);
        }

        // Identify character energy
        var energyPointList =
            MatchTemplateHelper.MatchTemplateMulti(characterMat, _assets.CharacterEnergyOnMat, 0.8);
        character.EnergyByRecognition = energyPointList.Count;

        character.Hp = hp;

        _logger.LogInformation("Currently playing {Character}", character);
    }

    public Character WhichCharacterActiveWithRetry(Duel duel)
    {
        // Check if the character is defeated // Check again here because if the last character survives, it will automatically go into battle
        var defeatedArray = WhatCharacterDefeated(duel.CharacterCardRects);
        for (var i = defeatedArray.Length - 1; i >= 0; i--)
        {
            duel.Characters[i + 1].IsDefeated = defeatedArray[i];
        }

        return WhichCharacterActiveByHpOcr(duel);
    }

    public Character WhichCharacterActiveByHpWord(Duel duel)
    {
        if (duel.CharacterCardRects == null || duel.CharacterCardRects.Count != 3)
        {
            throw new System.Exception("Failed to obtain the location of our character card");
        }

        using var srcMat = CaptureGameMat();

        int halfHeight = srcMat.Height / 2;
        using Mat bottomMat = new(srcMat, new Rect(0, halfHeight, srcMat.Width, srcMat.Height - halfHeight));

        var lowPurple = new Scalar(239, 239, 239);
        var highPurple = new Scalar(255, 255, 255);
        using Mat gray = OpenCvCommonHelper.Threshold(bottomMat, lowPurple, highPurple);

        using var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new OpenCvSharp.Size(15, 10),
            new OpenCvSharp.Point(-1, -1));
        Cv2.Dilate(gray, gray, kernel); //Expansion

        Cv2.FindContours(gray, out var contours, out _, RetrievalModes.External,
            ContourApproximationModes.ApproxSimple, null);

        if (contours.Length > 0)
        {
            // .Where(w => w.Width > 1 && w.Height >= 5)
            var rects = contours
                .Select(Cv2.BoundingRect)
                // Sort by Y-axis height
                .OrderBy(r => r.Y)
                .ToList();

            // The first rectangle that overlaps the character card
            foreach (var rect in rects)
            {
                for (var i = 0; i < duel.CharacterCardRects.Count; i++)
                {
                    // Extend height to ensure intersection
                    var rect1 = new Rect(rect.X, halfHeight + rect.Y, rect.Width + 20,
                        rect.Height + 20);
                    if (IsOverlap(rect1, duel.CharacterCardRects[i]) &&
                        halfHeight + rect.Y < duel.CharacterCardRects[i].Y)
                    {
                        // The first intersecting rectangle is the character in battle
                        duel.CurrentCharacter = duel.Characters[i + 1];
                        using var grayMat = new Mat();
                        Cv2.CvtColor(srcMat, grayMat, ColorConversionCodes.BGR2GRAY);
                        AppendCharacterStatus(duel.CurrentCharacter, grayMat);

                        Cv2.Rectangle(srcMat, rect1, Scalar.Yellow);
                        Cv2.Rectangle(srcMat, duel.CharacterCardRects[i], Scalar.Blue, 2);
                        OutputImage(duel, rects, bottomMat, halfHeight, "log\\active_character2_success.jpg");
                        return duel.CurrentCharacter;
                    }
                }
            }

            OutputImage(duel, rects, bottomMat, halfHeight, "log\\active_character2_no_overlap_error.jpg");
        }
        else
        {
            if (OutputImageWhenError)
            {
                Cv2.ImWrite("log\\active_character2_no_rects_error.jpg", gray);
            }
        }

        throw new RetryException("No combat characters were identified.");
    }

    public Character WhichCharacterActiveByHpOcr(Duel duel)
    {
        if (duel.CharacterCardRects == null || duel.CharacterCardRects.Count != 3)
        {
            throw new System.Exception("Failed to obtain the location of our character card");
        }

        using var imageRegion = _runtime.CaptureToRectArea();

        var hpArray = new int[3]; // 1 means not playing 2 means playing
        for (var i = 0; i < duel.CharacterCardRects.Count; i++)
        {
            if (duel.Characters[i + 1].IsDefeated)
            {
                // Characters that have been defeated must not appear in battle
                hpArray[i] = 1;
                continue;
            }

            var cardRect = duel.CharacterCardRects[i];
            // The HP area of ​​the character who is not in battle
            using var hpMat = new Mat(imageRegion.SrcMat, new Rect(cardRect.X + _config.CharacterCardExtendHpRect.X,
                cardRect.Y + _config.CharacterCardExtendHpRect.Y,
                _config.CharacterCardExtendHpRect.Width, _config.CharacterCardExtendHpRect.Height));
            var text = OcrFactory.Paddle.Ocr(hpMat);
            //Cv2.ImWrite($"log\\hp_n_{i}.jpg", hpMat);
            Debug.WriteLine($"Character {i} did not participate in the battle. HP position identification result {text}");
            if (!string.IsNullOrWhiteSpace(text))
            {
                // It means that this character has not played in the battle
                hpArray[i] = 1;
            }
            else
            {
                // The HP area of ​​the character in battle is shifted upward and clamped to the image boundary to prevent crossing the boundary.
                var activeHpRect = new Rect(
                    cardRect.X + _config.CharacterCardExtendHpRect.X,
                    cardRect.Y + _config.CharacterCardExtendHpRect.Y - _config.ActiveCharacterCardSpace,
                    _config.CharacterCardExtendHpRect.Width,
                    _config.CharacterCardExtendHpRect.Height).ClampTo(imageRegion.SrcMat);
                using var activeHpMat = new Mat(imageRegion.SrcMat, activeHpRect);
                text = OcrFactory.Paddle.Ocr(activeHpMat);
                //Cv2.ImWrite($"log\\hp_active_{i}.jpg", hpMat);
                Debug.WriteLine($"Character {i} appears in battle and HP position identification result {text}");
                if (!string.IsNullOrWhiteSpace(text))
                {
                    var hp = -2;
                    if (RegexHelper.FullNumberRegex().IsMatch(text))
                    {
                        hp = int.Parse(text);
                    }

                    hpArray[i] = 2;
                    duel.CurrentCharacter = duel.Characters[i + 1];
                    AppendCharacterStatus(duel.CurrentCharacter, imageRegion.CacheGreyMat, hp);
                    return duel.CurrentCharacter;
                }
            }
        }

        if (hpArray.Count(x => x == 1) == 2)
        {
            // Find the ones that are not equal to 1
            var index = hpArray.ToList().FindIndex(x => x != 1);
            Debug.WriteLine($"The character participating in the battle was not identified through the OCR HP method, but the character was confirmed through the elimination method.{index + 1}In a state of war!");
            duel.CurrentCharacter = duel.Characters[index + 1];
            AppendCharacterStatus(duel.CurrentCharacter, imageRegion.CacheGreyMat);
            return duel.CurrentCharacter;
        }

        // The above judgment is invalid
        _logger.LogWarning("The character participating in the battle was not recognized through OCR HP {Array}", hpArray);
        return NewRetry.Do(() => WhichCharacterActiveByHpWord(duel), TimeSpan.FromSeconds(0.3), 2);
    }

    private static void OutputImage(Duel duel, List<Rect> rects, Mat bottomMat, int halfHeight, string fileName)
    {
        if (OutputImageWhenError)
        {
            foreach (var rect2 in rects)
            {
                Cv2.Rectangle(bottomMat, new OpenCvSharp.Point(rect2.X, rect2.Y),
                    new OpenCvSharp.Point(rect2.X + rect2.Width, rect2.Y + rect2.Height), Scalar.Red, 1);
            }

            foreach (var rc in duel.CharacterCardRects)
            {
                Cv2.Rectangle(bottomMat,
                    new Rect(rc.X, rc.Y - halfHeight, rc.Width, rc.Height), Scalar.Green, 1);
            }

            Cv2.ImWrite(fileName, bottomMat);
        }
    }

    /// <summary>
    /// Identify the current number of dice through OCR
    /// </summary>
    /// <returns></returns>
    public int GetDiceCountByOcr()
    {
        using var srcMat = CaptureGameGreyMat();
        using var diceCountMap = new Mat(srcMat, _config.MyDiceCountRect);
        var text = OcrFactory.Paddle.OcrWithoutDetector(diceCountMap);
        text = text.Replace(" ", "")
            .Replace("①", "1")
            .Replace("②", "2")
            .Replace("③", "3")
            .Replace("④", "4")
            .Replace("⑤", "5")
            .Replace("⑥", "6")
            .Replace("⑦", "7")
            .Replace("⑧", "8")
            .Replace("⑨", "9")
            .Replace("⑩", "10")
            .Replace("⑪", "11")
            .Replace("⑫", "12")
            .Replace("⑬", "13")
            .Replace("⑭", "14")
            .Replace("⑮", "15");
        if (string.IsNullOrWhiteSpace(text))
        {
            _logger.LogWarning("The result of identifying the current number of dice through OCR is empty, which has no effect.");
#if DEBUG
            Cv2.ImWrite($"log\\dice_count_empty{DateTime.Now:yyyy-MM-dd HH：mm：ss：ffff}.jpg", diceCountMap);
#endif
            return -10;
        }
        else if (RegexHelper.FullNumberRegex().IsMatch(text))
        {
            _logger.LogInformation("Identify the current number of dice through OCR: {Text}", text);
            return int.Parse(text);
        }
        else
        {
            _logger.LogWarning("Identify the current dice result via OCR: {Text}", text);
#if DEBUG
            Cv2.ImWrite($"log\\dice_count_error_{DateTime.Now:yyyy-MM-dd HH：mm：ss：ffff}.jpg", diceCountMap);
#endif
            return -10;
        }
    }
}
