using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.GameTask.AutoFight.Assets;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.QuickTeleport.Assets;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.GameTask.I18n;
using OpenCvSharp;
using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;


namespace BetterGenshinImpact.GameTask.Common.BgiVision;

public enum GameUiCategory
{
    Unknown,
    Main,
    Talk,
    BigMap
}

public static partial class Bv
{
    /// <summary>
    /// Capture a frame and determine what type of game interface you are currently in
    /// </summary>
    /// <param name="runtime">Operating environment</param>
    public static GameUiCategory WhichGameUi(GameRuntime runtime)
    {
        using var region = runtime.CaptureToRectArea();
        return WhichGameUi(region);
    }

    public static GameUiCategory WhichGameUi(ImageRegion region)
    {
        if (IsInTalkUi(region))
        {
            return GameUiCategory.Talk;
        }

        if (IsInBigMapUi(region))
        {
            return GameUiCategory.BigMap;
        }

        if (IsInMainUi(region))
        {
            return GameUiCategory.Main;
        }

        return GameUiCategory.Unknown;
    }

    public static GameUiCategory WhichGameUiForTriggers(ImageRegion region)
    {
        if (IsInTalkUi(region))
        {
            return GameUiCategory.Talk;
        }

        if (IsInBigMapUi(region))
        {
            return GameUiCategory.BigMap;
        }

        return GameUiCategory.Unknown;
    }


    /// <summary>
    /// Is it in the main interface?
    /// </summary>
    /// <param name="captureRa"></param>
    /// <returns></returns>
    public static bool IsInMainUi(ImageRegion captureRa)
    {
        using var ra = captureRa.Find(ElementRecognition.Get("PaimonMenu", captureRa));
        return ra.IsExist() && !IsInRevivePrompt(captureRa);
    }

    /// <summary>
    /// Wait for the main interface to load
    /// </summary>
    /// <param name="runtime">Operating environment</param>
    /// <param name="ct"></param>
    /// <param name="retryTimes"></param>
    /// <returns></returns>
    public static async Task<bool> WaitForMainUi(GameRuntime runtime, CancellationToken ct, int retryTimes = 10)
    {
        for (var i = 0; i < retryTimes; i++)
        {
            await runtime.Delay(1000, ct);
            using var ra3 = runtime.CaptureToRectArea();
            if (IsInMainUi(ra3))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Is it in a secret realm?
    /// </summary>
    /// <param name="captureRa"></param>
    /// <returns></returns>
    public static bool IsInDomain(ImageRegion captureRa)
    {
        using var matchRegion = captureRa.Find(ElementRecognition.Get("InDomain", captureRa));
        if (matchRegion.IsEmpty())
        {
            return false;
        }

        bool IsWhite(int r, int g, int b)
        {
            return (r >= 240 && r <= 255) &&
                   (g >= 240 && g <= 255) &&
                   (b >= 240 && b <= 255);
        }

        // If they are all white, they are considered not to be in the secret realm.
        var samplePoints = new[]
        {
            new Point(matchRegion.X + matchRegion.Width / 2, matchRegion.Y + matchRegion.Height / 2),
            new Point(matchRegion.X + matchRegion.Width / 4, matchRegion.Y + matchRegion.Height / 4),
            new Point(matchRegion.X + matchRegion.Width * 3 / 4, matchRegion.Y + matchRegion.Height / 4),
            new Point(matchRegion.X + matchRegion.Width / 4, matchRegion.Y + matchRegion.Height * 3 / 4),
            new Point(matchRegion.X + matchRegion.Width * 3 / 4, matchRegion.Y + matchRegion.Height * 3 / 4)
        };

        bool allWhite = samplePoints.All(pt =>
        {
            var v = captureRa.SrcMat.At<Vec3b>(pt.Y, pt.X);
            return IsWhite(v.Item2, v.Item1, v.Item0);
        });

        return !allWhite && !IsInRevivePrompt(captureRa);
    }

    /// <summary>
    /// In any UI interface that can be closed (identify the close button)
    /// </summary>
    /// <param name="captureRa"></param>
    /// <returns></returns>
    public static bool IsInAnyClosableUi(ImageRegion captureRa)
    {
        using var ra = captureRa.Find(RecognitionAssets.Get("QuickTeleport", "MapCloseButton", captureRa));
        return ra.IsExist();
    }

    /// <summary>
    /// Whether you have entered the game and are in an interface where you can perform tasks: the main interface, any closeable interface, or a secret realm
    /// </summary>
    /// <param name="captureRa">Current screenshot area</param>
    /// <returns>Return true</returns> when in any of the above interfaces
    public static bool IsInGameReadyUi(ImageRegion captureRa)
    {
        return IsInMainUi(captureRa) || IsInAnyClosableUi(captureRa) || IsInDomain(captureRa);
    }

    /// <summary>
    /// Whether in the team selection interface
    /// </summary>
    /// <param name="captureRa"></param>
    /// <returns></returns>
    public static bool IsInPartyViewUi(ImageRegion captureRa)
    {
        using var ra = captureRa.Find(ElementRecognition.Get("PartyBtnChooseView", captureRa));
        return ra.IsExist();
    }

    /// <summary>
    /// Wait for the team selection interface to load.
    /// </summary>
    /// <param name="runtime">Operating environment</param>
    /// <param name="ct"></param>
    /// <param name="retryTimes"></param>
    /// <returns></returns>
    public static async Task<bool> WaitForPartyViewUi(GameRuntime runtime, CancellationToken ct, int retryTimes = 5)
    {
        return await NewRetry.WaitForAction(runtime, () =>
        {
            using var ra = runtime.CaptureToRectArea();
            return IsInPartyViewUi(ra);
        }, ct, retryTimes);
    }

    /// <summary>
    /// Is it in the big map interface?
    /// </summary>
    /// <param name="captureRa"></param>
    /// <returns></returns>
    public static bool IsInBigMapUi(ImageRegion captureRa)
    {
        using var scaleRa = captureRa.Find(RecognitionAssets.Get("QuickTeleport", "MapScaleButton", captureRa));
        if (scaleRa.IsExist())
        {
            return true;
        }

        using var settingsRa = captureRa.Find(RecognitionAssets.Get("QuickTeleport", "MapSettingsButton", captureRa));
        return settingsRa.IsExist();
    }

    /// <summary>
    /// Is the big map interface underground?
    /// The underground icon may be misrecognized when the mouse is hovering over it or when the switching animation is in progress.
    /// </summary>
    /// <param name="captureRa"></param>
    /// <returns></returns>
    public static bool BigMapIsUnderground(ImageRegion captureRa)
    {
        using var ra = captureRa.Find(RecognitionAssets.Get("QuickTeleport", "MapUndergroundSwitchButton", captureRa));
        return ra.IsExist();
    }

    public static double GetBigMapScale(ImageRegion region)
    {
        using var scaleRa = region.Find(RecognitionAssets.Get("QuickTeleport", "MapScaleButton", region));
        if (scaleRa.IsEmpty())
        {
            throw new Exception("You are not currently in the big map interface and cannot use the GetBigMapScale method.");
        }

        // It turns out that the difference between the start and end range here and the hard-coded value in config is 1.
        var start = Config.TpConfig.ZoomStartY;
        var end = Config.TpConfig.ZoomEndY;
        // The scaling is taken from the screenshot frame itself (ZoomOutMax1080PRatio is equal to AssetScale)
        var cur = (scaleRa.Y + scaleRa.Height / 2.0) * region.GetAssetScale(); // Convert to 1080p coordinate system, mainly for situations smaller than 1080p

        return (end * 1.0 - cur) / (end - start);
    }

    public static MotionStatus GetMotionStatus(ImageRegion captureRa)
    {
        using var spaceRa = captureRa.Find(ElementRecognition.Get("SpaceKey", captureRa));
        var spaceExist = spaceRa.IsExist();
        using var xRa = captureRa.Find(ElementRecognition.Get("XKey", captureRa));
        var xExist = xRa.IsExist();
        if (spaceExist)
        {
            return xExist ? MotionStatus.Climb : MotionStatus.Fly;
        }
        else
        {
            return MotionStatus.Normal;
        }
    }

    /// <summary>
    /// Whether a recovery prompt appears
    /// </summary>
    /// <param name="region"></param>
    /// <returns></returns>
    internal static bool IsInRevivePrompt(ImageRegion region)
    {
        using var confirmRectArea = region.Find(RecognitionAssets.Get("AutoFight", "Confirm", region));
        if (!confirmRectArea.IsEmpty())
        {
            var list = region.FindMulti(new RecognitionObject
            {
                RecognitionType = RecognitionTypes.Ocr,
                RegionOfInterest = new Rect(0, 0, region.Width, region.Height / 2)
            });

            string revival = GameTextService.Instance.Get(GameTextKeys.Common.Revive, Config.OtherConfig.GameCultureInfoName);
            if (list.Any(r => r.Text.Contains(revival)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether there will be prompts for death and resuscitation of the entire team
    /// </summary>
    /// <param name="region"></param>
    /// <returns></returns>
    public static bool ClickIfInReviveModal(ImageRegion region)
    {
        var list = region.FindMulti(new RecognitionObject
        {
            RecognitionType = RecognitionTypes.Ocr,
            RegionOfInterest = new Rect(0, region.Height / 4 * 3, region.Width, region.Height / 4)
        });

        string revival = GameTextService.Instance.Get(GameTextKeys.Common.Revive, Config.OtherConfig.GameCultureInfoName);
        using var r = list.FirstOrDefault(r => r.Text.Contains(revival));
        if (r != null)
        {
            r.Click();
            return true;
        }

        return false;
    }

    /// <summary>
    /// Whether the current character has low health
    /// </summary>
    /// <param name="captureRa"></param>
    /// <returns></returns>
    public static bool CurrentAvatarIsLowHp(ImageRegion captureRa)
    {
        var assetScale = captureRa.GetAssetScale();

        // Get the color of the pixel at position (808, 1010)
        var pixelColor = captureRa.SrcMat.At<Vec3b>((int)(1010 * assetScale), (int)(808 * assetScale));

        // Determine whether the color is (255, 90, 90)
        return pixelColor is { Item2: 255, Item1: 90, Item0: 90 };
    }

    /// <summary>
    /// In the empty moon blessing interface
    /// </summary>
    /// <param name="captureRa"></param>
    /// <returns></returns>
    public static bool IsInBlessingOfTheWelkinMoon(ImageRegion captureRa)
    {
        var ra = captureRa;

        using var girlRa = ra.Find(RecognitionAssets.Get("GameLoading", "GirlMoon", ra));
        if (girlRa.IsExist())
        {
            return true;
        }

        using var moonRa = ra.Find(RecognitionAssets.Get("GameLoading", "WelkinMoon", ra));
        return moonRa.IsExist();
    }

    /// <summary>
    /// Is it in the conversation interface?
    /// </summary>
    /// <param name="captureRa"></param>
    /// <returns></returns>
    public static bool IsInTalkUi(ImageRegion captureRa)
    {
        using var ra = captureRa.Find(RecognitionAssets.Get("AutoSkip", "DisabledUiButton", captureRa.Width, captureRa.Height));
        return ra.IsExist();
    }

    /// <summary>
    /// Wait until the conversation interface is loaded
    /// </summary>
    /// <param name="runtime">Operating environment</param>
    /// <param name="ct"></param>
    /// <param name="retryTimes"></param>
    /// <returns></returns>
    public static async Task<bool> WaitAndSkipForTalkUi(GameRuntime runtime, CancellationToken ct, int retryTimes = 5)
    {
        return await NewRetry.WaitForAction(runtime, () =>
        {
            using var ra = runtime.CaptureToRectArea();
            return IsInTalkUi(ra);
        }, ct, retryTimes, 500);
    }

    /// <summary>
    /// Is there a prompt box/confirmation box?
    /// Both black and white models can be recognized
    /// </summary>
    /// <param name="captureRa"></param>
    /// <returns></returns>
    public static bool IsInPromptDialog(ImageRegion captureRa)
    {
        using var ra = captureRa.Find(ElementRecognition.Get("PromptDialogLeftBottomStar", captureRa));
        return ra.IsExist();
    }
    
    
        
    /// <summary>
    /// Identify the UID of the current role via OCR
    /// </summary>
    /// <param name="runtime">Operating environment</param>
    /// <returns>UID number, if recognition fails, return 0</returns>
    public static int Uid(GameRuntime runtime)
    {
        try
        {
            var x = 1683;
            var y = 1051;
            var width = 234;
            var height = 28;
            var scale = runtime.SystemInfo.AssetScale;
            
            x = (int)Math.Round(x * scale);
            y = (int)Math.Round(y * scale);
            width = (int)Math.Round(width * scale);
            height = (int)Math.Round(height * scale);
            
            using var region = runtime.CaptureToRectArea();
            var recognitionObjectOcr = RecognitionObject.Ocr(x, y, width, height);
            var res = region.Find(recognitionObjectOcr);
            if (res?.Text == null) return 0;
            var matches = Regex.Matches(res.Text, @"\d+");
            if (matches.Count == 0) return 0;
            var numberStr = string.Join("", matches.Select(m => m.Value));
            return int.TryParse(numberStr, out var uid) ? uid : 0;
        }
        catch (Exception e)
        {
            TaskControl.Logger.LogError(e, "OCR recognition UID exception");
            return 0;
        }
    }
}

public enum MotionStatus
{
    Normal, // normal
    Fly, // flight
    Climb, // climb
}
