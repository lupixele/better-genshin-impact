using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.GameTask.AutoPick.Assets;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.Service;
using OpenCvSharp;
using System;
using System.Text.RegularExpressions;
using System.Threading;

namespace BetterGenshinImpact.GameTask.Common.BgiVision;

/// <summary>
/// Static class that imitates OpenCv
/// Used for various identification and control operations of Genshin Impact
///
/// This is mainly to identify some states in the game
/// </summary>
public static partial class Bv
{
    /// <summary>
    /// Configure root. Bv is a collection of static identification methods. No creator can pass parameters and temporarily read the static entry (see section 5 of task-context-removal.md)
    /// </summary>
    private static AllConfig Config => ConfigService.Config!;

    /// <summary>
    /// General method: Find the identified object and click if it exists
    /// </summary>
    /// <param name="captureRa">Screenshot area</param>
    /// <param name="ro">Recognize object</param>
    /// <returns>Find and click </returns>
    public static bool FindAndClick(ImageRegion captureRa, RecognitionObject ro)
    {
        var ra = captureRa.Find(ro);
        if (ra.IsExist())
        {
            Thread.Sleep(500);
            ra.Click();
            return true;
        }
        return false;
    }

    /// <summary>
    /// Find elements in the entire game screen in a specified range and click on them
    /// </summary>
    /// <param name="captureRa">Screenshot area of ​​the entire game screen</param>
    /// <param name="objectName">Recognition object name</param>
    /// <param name="searchRect"> Optional local search area, coordinates relative to the entire game screen </param>
    /// <returns>Find and click </returns>
    private static bool FindElementAndClick(ImageRegion captureRa, string objectName, Rect? searchRect = null)
    {
        // ------- This paragraph needs to be commented out ------------
        // The entire frame size is derived from the region tree and is consistent with ScaleMax1080PCaptureRect when binding
        var expectedCaptureRect = captureRa.GetScaleMax1080PFrameSize();
        if (captureRa.Width != expectedCaptureRect.Width || captureRa.Height != expectedCaptureRect.Height)
        {
            throw new ArgumentException(
                $"captureRa must be the screenshot area of ​​the entire game screen. The expected size is {expectedCaptureRect.Width}x{expectedCaptureRect.Height} and the actual size is {captureRa.Width}x{captureRa.Height}. For local search, please pass in searchRect.",
                nameof(captureRa));
        }
        // ------- This paragraph needs to be commented out ------------

        var ro = ElementRecognition.Get(objectName, captureRa);
        if (searchRect is { } rect)
        {
            var effectiveSearchRect = rect.Intersect(new Rect(0, 0, captureRa.Width, captureRa.Height));
            if (ro.RegionOfInterest != default)
            {
                effectiveSearchRect = effectiveSearchRect.Intersect(ro.RegionOfInterest);
            }

            if (effectiveSearchRect.Width <= 0 || effectiveSearchRect.Height <= 0)
            {
                return false;
            }

            ro = ro.Clone();
            ro.RegionOfInterest = effectiveSearchRect;
        }

        return FindAndClick(captureRa, ro);
    }

    /// <summary>
    /// Click the reduce button
    /// </summary>
    /// <param name="captureRa">Screenshot area of ​​the entire game screen</param>
    /// <param name="searchRect"> Optional local search area, coordinates relative to the entire game screen </param>
    /// <returns></returns>
    public static bool ClickReduceButton(ImageRegion captureRa, Rect? searchRect = null)
        => FindElementAndClick(captureRa, "Keyreduce", searchRect);

    /// <summary>
    /// Click the add button
    /// </summary>
    /// <param name="captureRa">Screenshot area of ​​the entire game screen</param>
    /// <param name="searchRect"> Optional local search area, coordinates relative to the entire game screen </param>
    /// <returns></returns>
    public static bool ClickAddButton(ImageRegion captureRa, Rect? searchRect = null)
        => FindElementAndClick(captureRa, "Keyincrease", searchRect);

    /// <summary>
    /// Click the white confirm button
    /// </summary>
    /// <param name="captureRa">Screenshot area of ​​the entire game screen</param>
    /// <param name="searchRect"> Optional local search area, coordinates relative to the entire game screen </param>
    /// <returns></returns>
    public static bool ClickWhiteConfirmButton(ImageRegion captureRa, Rect? searchRect = null)
        => FindElementAndClick(captureRa, "BtnWhiteConfirm", searchRect);

    /// <summary>
    /// Click the white cancel button
    /// </summary>
    /// <param name="captureRa">Screenshot area of ​​the entire game screen</param>
    /// <param name="searchRect"> Optional local search area, coordinates relative to the entire game screen </param>
    /// <returns></returns>
    public static bool ClickWhiteCancelButton(ImageRegion captureRa, Rect? searchRect = null)
        => FindElementAndClick(captureRa, "BtnWhiteCancel", searchRect);

    /// <summary>
    /// Click the black confirm button
    /// </summary>
    /// <param name="captureRa">Screenshot area of ​​the entire game screen</param>
    /// <param name="searchRect"> Optional local search area, coordinates relative to the entire game screen </param>
    /// <returns></returns>
    public static bool ClickBlackConfirmButton(ImageRegion captureRa, Rect? searchRect = null)
        => FindElementAndClick(captureRa, "BtnBlackConfirm", searchRect);

    /// <summary>
    /// Click the black cancel button
    /// </summary>
    /// <param name="captureRa">Screenshot area of ​​the entire game screen</param>
    /// <param name="searchRect"> Optional local search area, coordinates relative to the entire game screen </param>
    /// <returns></returns>
    public static bool ClickBlackCancelButton(ImageRegion captureRa, Rect? searchRect = null)
        => FindElementAndClick(captureRa, "BtnBlackCancel", searchRect);

    /// <summary>
    /// Click the online confirmation button
    /// </summary>
    /// <param name="captureRa">Screenshot area of ​​the entire game screen</param>
    /// <param name="searchRect"> Optional local search area, coordinates relative to the entire game screen </param>
    /// <returns></returns>
    public static bool ClickOnlineYesButton(ImageRegion captureRa, Rect? searchRect = null)
        => FindElementAndClick(captureRa, "BtnOnlineYes", searchRect);

    /// <summary>
    /// Click the Online Cancel button
    /// </summary>
    /// <param name="captureRa">Screenshot area of ​​the entire game screen</param>
    /// <param name="searchRect"> Optional local search area, coordinates relative to the entire game screen </param>
    /// <returns></returns>
    public static bool ClickOnlineNoButton(ImageRegion captureRa, Rect? searchRect = null)
        => FindElementAndClick(captureRa, "BtnOnlineNo", searchRect);

    /// <summary>
    /// Click the confirmation button (first click the confirmation button with a white background)
    /// </summary>
    /// <param name="captureRa">Screenshot area of ​​the entire game screen</param>
    /// <param name="searchRect"> Optional local search area, coordinates relative to the entire game screen </param>
    /// <returns></returns>
    public static bool ClickConfirmButton(ImageRegion captureRa, Rect? searchRect = null)
    {
        return ClickBlackConfirmButton(captureRa, searchRect) || ClickWhiteConfirmButton(captureRa, searchRect) || ClickOnlineYesButton(captureRa, searchRect);
    }

    /// <summary>
    /// Click the Cancel button (first click the Confirm button with a white background)
    /// </summary>
    /// <param name="captureRa">Screenshot area of ​​the entire game screen</param>
    /// <param name="searchRect"> Optional local search area, coordinates relative to the entire game screen </param>
    /// <returns></returns>
    public static bool ClickCancelButton(ImageRegion captureRa, Rect? searchRect = null)
    {
        return ClickBlackCancelButton(captureRa, searchRect) || ClickWhiteCancelButton(captureRa, searchRect) || ClickOnlineNoButton(captureRa, searchRect);
    }

    /// <summary>
    /// Find the interaction button
    /// </summary>
    /// <param name="captureRa"></param>
    /// <param name="text"></param>
    /// <returns></returns>
    public static bool FindF(ImageRegion captureRa, params string[] text)
    {
        using var ra = captureRa.Find(AutoPickAssets.Get(captureRa, Config.AutoPickConfig.PickKey).PickRo);
        if (ra.IsExist())
        {
            if (text.Length == 0)
            {
                return true;
            }

            var scale = captureRa.GetAssetScale();
            var config = Config.AutoPickConfig;
            var textRect = new Rect(ra.X + (int)(config.ItemTextLeftOffset * scale), ra.Y,
                (int)((config.ItemTextRightOffset - config.ItemTextLeftOffset) * scale), ra.Height);

            var textRa = captureRa.DeriveCrop(textRect);
            var list = textRa.FindMulti(RecognitionObject.OcrThis);

            foreach (var item in list)
            {
                // All matches are considered successful
                var success = true;
                foreach (var t in text)
                {
                    if (!Regex.IsMatch(item.Text, t))
                    {
                        success = false;
                    }
                }
                return success;
            }
        }

        return false;
    }

    /// <summary>
    /// Find the interaction button and click
    /// </summary>
    /// <param name="captureRa"></param>
    /// <param name="text"></param>
    /// <returns></returns>
    public static bool FindFAndPress(ImageRegion captureRa, params string[] text)
    {
        if (FindF(captureRa, text))
        {
            InputHub.Foreground.Keyboard.KeyPress(AutoPickAssets.Get(captureRa, Config.AutoPickConfig.PickKey).PickVk);
            return true;
        }

        return false;
    }

    public static bool FindFAndPress(ImageRegion captureRa, IKeyboardInput keyboard, params string[] text)
    {
        if (FindF(captureRa, text))
        {
            keyboard.KeyPress(AutoPickAssets.Get(captureRa, Config.AutoPickConfig.PickKey).PickVk);
            return true;
        }

        return false;
    }
}
