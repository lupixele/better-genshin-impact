using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.GameTask.Model;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.Helpers;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System;
using BetterGenshinImpact.GameTask.AutoPick;

namespace BetterGenshinImpact.GameTask.AutoDomain.Model;

public class ResinStatus
{
    /// <summary>
    /// Original resin (1 self-returning body)
    /// </summary>
    public int OriginalResinCount { get; set; } = 0;

    /// <summary>
    /// Concentrated Resin (60)
    /// </summary>
    public int CondensedResinCount { get; set; } = 0;

    public static ResinStatus RecogniseFromRegion(ImageRegion region, ISystemInfo systemInfo, IOcrService ocrService)
    {
        var status = new ResinStatus();

        // 1. Original resin
        var assetScale = systemInfo.AssetScale;
        var originalResinTopIconRa = new RecognitionObject
        {
            Name = "OriginalResinTopIcon",
            RecognitionType = RecognitionTypes.TemplateMatch,
            TemplateImageMat = GameTaskManager.LoadAssetImage("AutoFight", "original_resin_top_icon.png", systemInfo),
            DrawOnWindow = false
        }.InitTemplate();
        using ImageRegion crop1 = region.DeriveCrop(new Rect((int)(1300 * assetScale), (int)(25 * assetScale), (int)(160 * assetScale), (int)(50 * assetScale)));   // The difference in the number of digits results in a wide horizontal area
        //Cv2.ImShow("test", crop1.SrcMat);
        //Cv2.WaitKey();
        var originalResinRes = crop1.Find(originalResinTopIconRa);
        if (originalResinRes.IsEmpty())
        {
            throw new Exception("Original resin icon not found");
        }

        var originalResinCountRect = new Rect(crop1.X + originalResinRes.Right + (int)(25 * assetScale), (int)(37 * assetScale), (int)(110 * assetScale)/* Consider the longest "200/200" */, (int)(24 * assetScale));
        using ImageRegion originalResinCountRegion = region.DeriveCrop(originalResinCountRect);
        string cnt1 = ocrService.OcrWithoutDetector(originalResinCountRegion.SrcMat);
        var match = System.Text.RegularExpressions.Regex.Match(cnt1, @"(\d+)\s*[/17]\s*(2|20|200)");
        if (match.Success)
        {
            var numericPart = match.Groups[1].Value;
            status.OriginalResinCount = StringUtils.TryExtractPositiveInt(numericPart, 0);
        }

        // 2. Concentrated resin
        int startX = crop1.X + originalResinRes.Left - (int)(180 * assetScale); // Counting from the position of the original resin icon
        var condensedResinTopIconRa = new RecognitionObject
        {
            Name = "CondensedResinTopIcon",
            RecognitionType = RecognitionTypes.TemplateMatch,
            TemplateImageMat = GameTaskManager.LoadAssetImage("AutoFight", "condensed_resin_top_icon.png", systemInfo),
            DrawOnWindow = false
        }.InitTemplate();
        using ImageRegion crop2 = region.DeriveCrop(new Rect(startX, (int)(25 * assetScale), (int)(90 * assetScale), (int)(50 * assetScale)));
        var condensedResinRes = crop2.Find(condensedResinTopIconRa);
        if (condensedResinRes.IsExist())
        {
            // Find the position of icon + 25 ~ the position of icon + 45 is the number of concentrated resin, the number is 20 wide
            var condensedResinCountRect = new Rect(crop2.X + condensedResinRes.Right + (int)(20 * assetScale), crop2.Y + condensedResinRes.Y, (int)(30 * assetScale), condensedResinRes.Height);
            using ImageRegion countRegion = region.DeriveCrop(condensedResinCountRect);
            using Mat threshold = countRegion.CacheGreyMat.Threshold(180, 255, ThresholdTypes.Binary);
            using Mat bitwiseNot = new Mat();
            Cv2.BitwiseNot(threshold, bitwiseNot);
            //Cv2.ImShow("bitwise", bitwise);
            //Cv2.WaitKey();
            string cnt40 = ocrService.OcrWithoutDetector(bitwiseNot);
            status.CondensedResinCount = StringUtils.TryExtractPositiveInt(cnt40, 0);
        }

        return status;
    }

    public void Print(ILogger logger)
    {
        // The top bar only identifies raw and condensed items; Moment and Fragile have no inventory that can be read here.
        logger.LogInformation("Original resin: {Cnt1}, concentrated resin: {Cnt2}",
            OriginalResinCount, CondensedResinCount);
    }
}