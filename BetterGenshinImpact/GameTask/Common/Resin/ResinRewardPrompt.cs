using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.GameTask.I18n;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Service;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.GameTask.Common.Resin;

/// <summary>Line matching, clicks and gear operations in the pop-up window for receiving prizes in Secret Realm, Netherland and Leyline Flower; the leader does not use this process. </summary>
public static class ResinRewardPrompt
{
    /// <summary>Parse the game text matching pattern for the "Use" button. </summary>
    public static string ResolveUseButtonPattern(GameTextService gameText, CultureInfo culture)
        => gameText.Get(GameTextKeys.Common.Use, culture.Name);

    /// <summary>Convert the resin type into a game text key, and then parse the matching string according to the game language. </summary>
    public static string ResolveResinNamePattern(ResinKind kind, GameTextService gameText, CultureInfo culture)
        => gameText.Get(ResinNameKey(kind), culture.Name);

    /// <summary>The game text key corresponding to the resin type. </summary>
    private static string ResinNameKey(ResinKind kind) => kind switch
    {
        ResinKind.Condensed => GameTextKeys.Resin.Condensed,
        ResinKind.Original => GameTextKeys.Resin.Original,
        ResinKind.Transient => GameTextKeys.Resin.Transient,
        ResinKind.Fragile => GameTextKeys.Resin.Fragile,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown resin type")
    };

    /// <summary>Detect clear inventory low prompts; do not treat this prompt as a basis for unavailability of other resin lines. </summary>
    public static bool HasShortageHint(IReadOnlyList<Region> regions, CultureInfo culture,
        GameTextService? gameText = null)
    {
        gameText ??= GameTextService.Instance;
        var insufficient = gameText.Get(GameTextKeys.Resin.Insufficient, culture.Name);
        var replenish = gameText.Get(GameTextKeys.Resin.ReplenishOriginal, culture.Name);
        return regions.Any(region => Regex.IsMatch(region.Text, insufficient) || Regex.IsMatch(region.Text, replenish)
            || (culture.TwoLetterISOLanguageName == "zh" && region.Text.Contains("Replenish", StringComparison.Ordinal)));
    }

    /// <summary>Identify the resin by row and the "Use" button on the right; the original row where only "Supplement" appears is not an eligible option. </summary>
    /// <param name="regionList">Pop-up OCR result, which can include the split name and quantity. </param>
    /// <param name="buttonMinX">Use the smallest abscissa of the right half of the button. </param>
    /// <param name="culture">Game language. </param>
    /// <param name="gameText">Game text service, test the text table that can be injected into the specified directory. </param>
    public static IReadOnlySet<ResinKind> DetectOffered(IReadOnlyList<Region> regionList, double buttonMinX,
        CultureInfo culture, GameTextService? gameText = null)
    {
        gameText ??= GameTextService.Instance;
        return ResinKinds.InOrder.Where(kind => FindUseRow(regionList, kind, buttonMinX, gameText, culture).Button is not null).ToHashSet();
    }

    /// <summary> Matches resin names and peer buttons; peer splicing is also compatible with OCR splitting names and consumption. </summary>
    private static (Region? Button, string Text) FindUseRow(IReadOnlyList<Region> regions, ResinKind kind,
        double buttonMinX, GameTextService gameText, CultureInfo culture)
    {
        var use = ResolveUseButtonPattern(gameText, culture);
        var resin = ResolveResinNamePattern(kind, gameText, culture);
        foreach (var button in regions.Where(region => region.X > buttonMinX && Regex.IsMatch(region.Text, use)))
        {
            var text = string.Concat(regions.Where(region => IsHeightOverlap(region, button)).OrderBy(region => region.X).Select(region => region.Text));
            if (Regex.IsMatch(text, resin)) return (button, text);
        }
        return (null, string.Empty);
    }

    /// <summary>Identify and click the usage button of the specified resin in the full screenshot. </summary>
    /// <returns>Whether the click is successful and the actual points of the original; the points that are not original are 0. </returns>
    public static (bool success, int originalSpent) PressUseResin(GameRuntime runtime, ImageRegion capture,
        ResinKind kind, ILogger logger, string logPrefix, CancellationToken ct, CultureInfo culture)
    {
        var regions = capture.FindMulti(RecognitionObject.Ocr(capture.Width * 0.25, capture.Height * 0.2, capture.Width * 0.5, capture.Height * 0.6));
        return PressUseResin(runtime, regions, kind, logger, logPrefix, ct, culture);
    }

    /// <summary>Click "Use" on the recognized pop-up text; keep the original double-click interval and wait for the game to respond before the caller recognizes the picture. </summary>
    public static (bool success, int originalSpent) PressUseResin(GameRuntime runtime, IReadOnlyList<Region> regions,
        ResinKind kind, ILogger logger, string logPrefix, CancellationToken ct, CultureInfo culture)
    {
        var row = FindUseRow(regions, kind, runtime.SystemInfo.ScaleMax1080PCaptureRect.Width / 2d, GameTextService.Instance, culture);
        if (row.Button is null)
        {
            logger.LogWarning("{LogPrefix}: No key found for {ResinName}", logPrefix, ResinUsageText.DisplayName(kind));
            return (false, 0);
        }
        var spent = GetResinNum(new Region { Text = row.Text }, kind, logger, logPrefix);
        // Solve the problem that the Water Dragon King does not release the left button after pressing it, and then there is no response after subsequent clicks and presses. Use double click.
        row.Button.Click();
        runtime.Sleep(60, ct);
        row.Button.Click();
        runtime.Sleep(60, ct);
        logger.LogInformation("{LogPrefix}: Use {ResinName}, consumption: {Num}", logPrefix, ResinUsageText.DisplayName(kind), kind == ResinKind.Original ? spent : 1);
        return (true, spent);
    }

    /// <summary>Read the original consumption of the same resin; if it cannot be identified, the original logical default of 20 will be used. Other resins will be accounted by the selector according to their quantity. </summary>
    public static int GetResinNum(Region region, ResinKind kind, ILogger logger, string logPrefix)
    {
        if (kind != ResinKind.Original) return 0;
        if (Regex.IsMatch(region.Text, @"(?<!\d)20(?!\d)")) return 20;
        if (Regex.IsMatch(region.Text, @"(?<!\d)40(?!\d)")) return 40;
        logger.LogWarning("{LogPrefix}: The original resin consumption quantity is not recognized, and the default is calculated as 20", logPrefix);
        return 20;
    }

    /// <summary> Determine whether two areas overlap in the vertical direction. </summary>
    public static bool IsHeightOverlap(Region region1, Region region2)
    {
        // Checks whether the regions overlap vertically.
        return region1.Top <= region2.Bottom && region1.Bottom >= region2.Top;
    }

    /// <summary>Reuse the original secret realm template to switch the 20/40 gear; wait at least the original 500 ms retry interval after each click. </summary>
    /// <param name="runtime">This operating environment. </param>
    /// <param name="expectedNum">Target gear, 20 or 40. </param>
    /// <param name="logger">Task log. </param>
    /// <param name="logPrefix">Task name. </param>
    /// <param name="ct">Cancel token. </param>
    public static bool SwitchOriginalTier(GameRuntime runtime, int expectedNum, ILogger logger, string logPrefix, CancellationToken ct)
    {
        var culture = new CultureInfo(ConfigService.Config!.OtherConfig.GameCultureInfoName);
        var pattern = ResolveResinNamePattern(ResinKind.Original, GameTextService.Instance, culture);
        for (var attempt = 0; attempt < 10; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            using var capture = runtime.CaptureToRectArea();
            var regions = capture.FindMulti(RecognitionObject.Ocr(capture.Width * 0.25, capture.Height * 0.2, capture.Width * 0.5, capture.Height * 0.6));
            var name = regions.FirstOrDefault(region => Regex.IsMatch(region.Text, pattern));
            var line = name is null ? string.Empty : string.Concat(regions.Where(region => IsHeightOverlap(region, name)).Select(region => region.Text));
            if (Regex.IsMatch(line, $@"(?<!\d){expectedNum}(?!\d)")) return true;

            // When the button to switch to 20/40 original resin is dark, it cannot be successfully processed.
            using var disabled = capture.Find(RecognitionAssets.Get("AutoDomain", "ResinSwitchBtnNoActive", capture.Width, capture.Height));
            if (disabled.IsExist())
            {
                logger.LogWarning("{LogPrefix}: The original gear button is unavailable, target: {Num}", logPrefix, expectedNum);
                return false;
            }
            // When the button to switch to 20/40 original resin is on, click it and take a screenshot again to check. You cannot use the screen before clicking to confirm the switch.
            using var clickable = capture.Find(RecognitionAssets.Get("AutoDomain", "ResinSwitchBtn", capture.Width, capture.Height));
            if (clickable.IsExist()) clickable.Click();
            runtime.Sleep(500, ct);
        }
        logger.LogWarning("{LogPrefix}: Switching the original resin gear and retry timeout, target: {Num}", logPrefix, expectedNum);
        return false;
    }
}
