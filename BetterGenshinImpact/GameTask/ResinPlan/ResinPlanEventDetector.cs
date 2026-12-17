using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using Vanara.PInvoke;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.ResinPlan;

/// <summary>
/// Activity identification of physical plan: Open the activity page (F5), press and hold W to return to the top of the list (new activities are at the top),
/// Use OCR to read the activity list to determine the migration activity, and click on it one by one to read "the number of multiple outputs remaining today";
/// Then switch to the Netherworld War page to determine whether the disorder outbreak period is still ongoing.
/// Only supports Simplified Chinese interface; coordinates are based on 1080P reference canvas, anchored and scaled to the current resolution by <see cref="ReferenceRect"/>. We are not responsible for closing the activity page after the event, and the caller will return to the main interface.
/// </summary>
public sealed class ResinPlanEventDetector
{
    /// <summary>The name used in the log. </summary>
    private const string Name = "Physical planning and activity recognition";

    /// <summary>Keywords for Earth Veins Shifting. </summary>
    private static readonly string[] LeyLineKeywords = ["Earth Veins Shifting"];

    /// <summary>Keywords for Shengcai Yiyong, including the old name Mastery Yiyong. </summary>
    private static readonly string[] MaterialKeywords = ["Materials move in", "Mastery of migration"];

    /// <summary>The keyword of Consecration and Movement; if it appears in the list, it means that the activity exists. </summary>
    private static readonly string[] BlessingKeywords = ["Consecrated Yiyong"];

    /// <summary>Migration activities and their keywords arranged in order of recognition. </summary>
    private static readonly (ResinPlanOverflowEvent Event, string[] Keywords)[] OverflowKeywords =
    [
        (ResinPlanOverflowEvent.LeyLineOverflow, LeyLineKeywords),
        (ResinPlanOverflowEvent.MaterialOverflow, MaterialKeywords),
        (ResinPlanOverflowEvent.BlessingOverflow, BlessingKeywords)
    ];

    /// <summary>Keywords that indicate the remaining double times in the details of the Shift event. </summary>
    private const string RemainingKeyword = "Multiple output";

    /// <summary>Text when the number of doubles for the day has been used up. </summary>
    private const string RemainingUsedUpKeyword = "Used up";

    /// <summary>The number of times in "remaining/upper limit" format, such as 3/3. </summary>
    private static readonly Regex RemainingPattern = new(@"(\d+)\s*[/／]\s*(\d+)", RegexOptions.Compiled);

    /// <summary>The name of Riftland in the event list and details header. </summary>
    private const string StygianKeyword = "Danger in the Underworld";

    /// <summary>Keywords for prompting the disorder outbreak period. </summary>
    private const string BurstKeyword = "Outburst of disorder";

    /// <summary>The text that appears together with the keyword at the end of the disorder outbreak period. </summary>
    private const string BurstEndedKeyword = "ended";

    /// <summary>How long in milliseconds to hold W to return to the top of the list. </summary>
    private const int ScrollToTopMs = 4000;

    /// <summary>The maximum number of times you can press S to search down item by item when you can't see Underworld at the top of the list. </summary>
    private const int MaxStepDown = 15;

    // The following areas are all 1080P reference canvas coordinates, which are converted to the current screenshot by anchoring ReferenceRect and pressing Auto when using it.

    /// <summary>The "Activity List" title area in the upper left corner (1080P). </summary>
    private static readonly Rect MenuTitleRoi = new(125, 142, 113, 28);

    /// <summary>Activity list area on the left (1080P). </summary>
    private static readonly Rect ListRoi = new(195, 201, 296, 654);

    /// <summary>The main title area of ​​event details on the right (1080P). </summary>
    private static readonly Rect DetailTitleRoi = new(1135, 278, 265, 75);

    /// <summary>The "Disorder Outbreak Period" prompt area (1080P) in the middle of the dangerous battle page is consistent with the judgment position of the automatic underworld dangerous battle. </summary>
    private static readonly Rect BurstRoi = new(614, 734, 307, 108);

    /// <summary>The horizontal bar (1080P) where "Today's remaining multiple output times" is located in the details of the Shifting event. </summary>
    private static readonly Rect RemainingRoi = new(1140, 695, 580, 85);

    /// <summary>The operating environment used for this operation. </summary>
    private readonly GameRuntime _runtime;

    /// <summary>Create activity recognition. </summary>
    /// <param name="runtime">The operating environment used for this operation. </param>
    public ResinPlanEventDetector(GameRuntime runtime)
    {
        _runtime = runtime;
    }

    /// <summary>
    /// Identify current open surges of migration activity and disorder outbreaks. Business exceptions are only recorded in the results, and cancellation and the running environment stop throwing them out.
    /// </summary>
    /// <param name="ct">Cancel token. </param>
    /// <returns>Recognition result; when the active page cannot be opened or the list cannot be read, <see cref="ResinPlanEventReport.Recognized"/> is false. </returns>
    public async Task<ResinPlanEventReport> DetectAsync(CancellationToken ct)
    {
        var report = new ResinPlanEventReport();
        try
        {
            // 1. Open the activity page from the main interface
            await new ReturnMainUiTask(_runtime).Start(ct);
            if (!await OpenEventsMenuAsync(ct))
            {
                report.Message = "Unable to open event page.";
                Logger.LogWarning("{Name}：{Message}", Name, report.Message);
                return report;
            }

            // 2. Press and hold W to return to the top of the list, with new activities at the top
            await ScrollToTopAsync(ct);

            // 3. Read the list to determine the migration activity
            List<string> texts;
            using (var ra = _runtime.CaptureToRectArea())
            {
                texts = ra.FindMulti(RecognitionObject.Ocr(ra.ReferenceRoi(ListRoi))).Select(item => item.Text).ToList();
            }

            if (texts.Count == 0)
            {
                report.Message = "No text recognized in the activity list.";
                Logger.LogWarning("{Name}：{Message}", Name, report.Message);
                return report;
            }

            report.Recognized = true;
            Logger.LogInformation("{Name}: Activity list {Items}", Name, string.Join("、", texts));

            // 4. Click on the identified migration activities one by one to read the remaining double times today
            foreach (var (kind, keywords) in OverflowKeywords)
            {
                if (!texts.Any(text => keywords.Any(text.Contains)))
                {
                    continue;
                }

                var status = new ResinPlanOverflowStatus { Event = kind };
                if (await OpenListItemAsync(keywords, ct))
                {
                    (status.RemainingClaims, status.DailyClaims) = await ReadRemainingClaimsAsync(ct);
                }

                report.Overflows.Add(status);
                Logger.LogInformation("{Name}: {Event} Double times remaining today {Remaining}", Name, DisplayName(kind),
                    FormatRemaining(status));
            }

            // 5. Switch to the Netherland Danger page and read the chaos outbreak period prompts.
            report.StygianBurst = await DetectStygianBurstAsync(ct);
            Logger.LogInformation("{Name}: Migration activity {Overflows}; Netherworld crisis disorder outbreak period {Burst}", Name,
                report.Overflows.Count == 0 ? "none" : string.Join("、", report.Overflows.Select(o => DisplayName(o.Event))),
                DisplayName(report.StygianBurst));
            return report;
        }
        catch (Exception e) when (e is not NormalEndException and not OperationCanceledException)
        {
            report.Recognized = false;
            report.Message = e.Message;
            Logger.LogWarning("{Name}: Recognition failed: {Message}", Name, e.Message);
            return report;
        }
    }

    /// <summary>The Chinese name of the migration activity. </summary>
    /// <param name="value">Shifting activities. </param>
    /// <returns>Chinese name. </returns>
    public static string DisplayName(ResinPlanOverflowEvent value) => value switch
    {
        ResinPlanOverflowEvent.LeyLineOverflow => "Earth Veins Shifting",
        ResinPlanOverflowEvent.MaterialOverflow => "Materials move in",
        ResinPlanOverflowEvent.BlessingOverflow => "Consecrated Yiyong",
        _ => value.ToString()
    };

    /// <summary>Chinese description of the state of disorder outbreak. </summary>
    /// <param name="value">Disorder outbreak state. </param>
    /// <returns>Chinese description. </returns>
    public static string DisplayName(StygianBurstState value) => value switch
    {
        StygianBurstState.Active => "in progress",
        StygianBurstState.Ended => "ended",
        StygianBurstState.NotFound => "Not found",
        _ => "Not recognized"
    };

    /// <summary>Press F5 to open the activity page and wait for the "Activity List" to appear in the upper left corner; press it again if it does not open the first time. </summary>
    /// <param name="ct">Cancel token. </param>
    /// <returns>Whether the activity page has been opened. </returns>
    private async Task<bool> OpenEventsMenuAsync(CancellationToken ct)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            InputHub.Foreground.SimulateAction(GIActions.OpenTheEventsMenu);
            // The active page has an opening animation, which is checked every 300 milliseconds, up to about 3 seconds
            for (var i = 0; i < 10; i++)
            {
                await _runtime.Delay(300, ct);
                if (ContainsText(MenuTitleRoi, "Activities at a glance"))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Hold down W to bring the selected item back to the top of the list, release it and wait for the list to stop. </summary>
    /// <param name="ct">Cancel token. </param>
    private async Task ScrollToTopAsync(CancellationToken ct)
    {
        InputHub.Foreground.Keyboard.KeyDown(User32.VK.VK_W);
        try
        {
            await _runtime.Delay(ScrollToTopMs, ct);
        }
        finally
        {
            // Also release the button when canceling to avoid the character moving forward after returning to the main interface.
            InputHub.Foreground.Keyboard.KeyUp(User32.VK.VK_W);
        }

        await _runtime.Delay(500, ct);
    }

    /// <summary>
    /// Click an item containing the keyword in the currently visible activity list, and wait for the details title on the right to switch to the activity.
    /// Take a screenshot again before each click to prevent the coordinates from becoming invalid after the list is scrolled by the previous click.
    /// </summary>
    /// <param name="keywords">Activity name keyword. </param>
    /// <param name="ct">Cancel token. </param>
    /// <returns>Whether you have switched to the details of the event. </returns>
    private async Task<bool> OpenListItemAsync(string[] keywords, CancellationToken ct)
    {
        using (var ra = _runtime.CaptureToRectArea())
        {
            var item = ra.FindMulti(RecognitionObject.Ocr(ra.ReferenceRoi(ListRoi)))
                .FirstOrDefault(region => keywords.Any(region.Text.Contains));
            if (item is null)
            {
                return false;
            }

            item.Click();
        }

        return await WaitDetailTitleAsync(keywords, ct);
    }

    /// <summary>
    /// Read the "number of multiple outputs remaining today" in the details of the migration activity: when "used up" is displayed, it is recorded as 0, and when "remaining/upper limit" is displayed, two numbers are taken.
    /// There is a switching animation for details. If it cannot be read, try again later. If it still cannot be read, null will be returned.
    /// </summary>
    /// <param name="ct">Cancel token. </param>
    /// <returns>Remaining times and daily upper limit; unread values ​​are null. </returns>
    private async Task<(int? Remaining, int? Daily)> ReadRemainingClaimsAsync(CancellationToken ct)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            await _runtime.Delay(300, ct);
            List<string> texts;
            using (var ra = _runtime.CaptureToRectArea())
            {
                texts = ra.FindMulti(RecognitionObject.Ocr(ra.ReferenceRoi(RemainingRoi))).Select(item => item.Text).ToList();
            }

            // The prompt text and number of times may be recognized as two paragraphs, and then judged after merging.
            var joined = string.Concat(texts);
            Logger.LogDebug("{Name}: Remaining double rep area {Texts}", Name, string.Join("、", texts));
            if (!joined.Contains(RemainingKeyword))
            {
                continue;
            }

            if (joined.Contains(RemainingUsedUpKeyword))
            {
                return (0, null);
            }

            if (RemainingPattern.Match(joined) is { Success: true } match)
            {
                return (int.Parse(match.Groups[1].Value), int.Parse(match.Groups[2].Value));
            }
        }

        return (null, null);
    }

    /// <summary>Remaining double times of log text. </summary>
    /// <param name="status">Recognition results of migration activities. </param>
    /// <returns>For example, "3/3", "0 (used up)", "Unrecognized". </returns>
    public static string FormatRemaining(ResinPlanOverflowStatus status) => status switch
    {
        { RemainingClaims: null } => "Not recognized",
        { RemainingClaims: 0, DailyClaims: null } => "0 (used up)",
        { DailyClaims: { } daily } => $"{status.RemainingClaims}/{daily}",
        _ => status.RemainingClaims.ToString()!
    };

    /// <summary>
    /// Switch to the Netherworld War page and read the chaos outbreak prompts. If you don't see Danger in the list, go back to the top of the list and press S to work your way down until the details title is Danger in the Underworld.
    /// </summary>
    /// <param name="ct">Cancel token. </param>
    /// <returns>Disorder outbreak state. </returns>
    private async Task<StygianBurstState> DetectStygianBurstAsync(CancellationToken ct)
    {
        // 1. Switch to the details of the dangerous battle: click directly when the list is visible, otherwise go down one by one from the top
        string[] keywords = [StygianKeyword];
        var opened = await OpenListItemAsync(keywords, ct);
        if (!opened)
        {
            // The selected item may no longer be at the top after clicking on the move activity earlier. Go back to the top first and then search down.
            await ScrollToTopAsync(ct);
        }

        for (var step = 0; !opened && step < MaxStepDown; step++)
        {
            InputHub.Foreground.Keyboard.KeyPress(User32.VK.VK_S);
            await _runtime.Delay(400, ct);
            opened = ContainsText(DetailTitleRoi, keywords);
        }

        if (!opened)
        {
            Logger.LogWarning("{Name}: Underworld is not found in the activity list", Name);
            return StygianBurstState.NotFound;
        }

        // 2. There is a transition animation when switching details. Please wait for a while to read the prompt.
        await _runtime.Delay(500, ct);
        using var ra = _runtime.CaptureToRectArea();
        var texts = ra.FindMulti(RecognitionObject.Ocr(ra.ReferenceRoi(BurstRoi))).Select(item => item.Text).ToList();
        var joined = string.Concat(texts);
        Logger.LogDebug("{Name}: Dangerous battle prompt area {Texts}", Name, string.Join("、", texts));
        if (!joined.Contains(BurstKeyword))
        {
            return StygianBurstState.Unknown;
        }

        return joined.Contains(BurstEndedKeyword) ? StygianBurstState.Ended : StygianBurstState.Active;
    }

    /// <summary>After clicking the list item, wait for the title on the right to change to the specified activity, up to about 3 seconds. </summary>
    /// <param name="keywords">Activity name keyword. </param>
    /// <param name="ct">Cancel token. </param>
    /// <returns>Whether you have switched to the details of the event. </returns>
    private async Task<bool> WaitDetailTitleAsync(string[] keywords, CancellationToken ct)
    {
        for (var i = 0; i < 10; i++)
        {
            await _runtime.Delay(300, ct);
            if (ContainsText(DetailTitleRoi, keywords))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Cut a frame and determine whether the specified area contains any keyword. </summary>
    /// Area under <param name="roi">1080P. </param>
    /// <param name="keywords">Text to find. </param>
    /// <returns>Contains or not. </returns>
    private bool ContainsText(Rect roi, params string[] keywords)
    {
        using var ra = _runtime.CaptureToRectArea();
        return ra.FindMulti(RecognitionObject.Ocr(ra.ReferenceRoi(roi))).Any(item => keywords.Any(item.Text.Contains));
    }
}
