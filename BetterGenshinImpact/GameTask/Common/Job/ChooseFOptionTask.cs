using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Input;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.GameTask.AutoPick;
using BetterGenshinImpact.GameTask.AutoPick.Assets;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Model.Assets;
using BetterGenshinImpact.GameTask.Runtime;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.Common.Job;

/// <summary>
/// Specify text via wheel selection among multiple F interaction options in the Big World.
/// The caller should ensure that no other tasks or users send game input at the same time during the task.
/// </summary>
public class ChooseFOptionTask
{
    private const int RecognitionRetryCount = 5;
    private const int RetryMouseMoveDistance = 400;
    private static readonly SemaphoreSlim SelectionLock = new(1, 1);
    private readonly ILogger<ChooseFOptionTask> _logger = App.GetLogger<ChooseFOptionTask>();

    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Configure root
    /// </summary>
    private readonly AllConfig _config;

    public string Name => "Select Specify F Interaction Options";

    /// <summary>
    /// Create an F interactive option selection task
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    /// <param name="config">Configure root </param>
    public ChooseFOptionTask(GameRuntime runtime, AllConfig config)
    {
        _runtime = runtime;
        _config = config;
    }

    /// <summary>
    /// Identify visible candidates around F, going back from top to bottom by Y coordinate.
    /// The return value only contains the screenshot coordinates and text, does not hold the screenshot, and is not used for mouse clicks.
    /// </summary>
    public List<Region> RecognizeOption(ImageRegion region, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(region);
        ct.ThrowIfCancellationRequested();
        var assets = AutoPickAssets.Get(region, _config.AutoPickConfig.PickKey);
        using var pick = region.Find(assets.PickRo);
        if (pick.IsEmpty())
        {
            _logger.LogWarning("F option recognition: Interaction key not found");
            return [];
        }

        return RecognizeOption(region, pick, ct);
    }

    /// <summary>
    /// Exactly match the target text; scroll according to the candidate number difference if necessary, and re-confirm with OCR before pressing the interactive key.
    /// Returning true means that the target text has been confirmed and the keystroke has been sent, but it does not mean that the subsequent interface has been opened successfully.
    /// If the target is not found, the positioning is ambiguous, or the review fails, false is returned and the interaction key is not pressed.
    /// </summary>
    public async Task<bool> SingleSelectText(string option, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(option);
        var expected = NormalizeText(option);
        var runner = RunnerContext.Instance;
        await SelectionLock.WaitAsync(ct);
        try
        {
            runner.StopAutoPick();
            try
            {
                _logger.LogInformation("F option selection: The target is {Text}", option);
                await _runtime.Delay(100, ct);
                int clicks;
                var runtimeDpiScale = _runtime.SystemInfo.DpiScale;
                var dpiScale = float.IsFinite(runtimeDpiScale) && runtimeDpiScale > 0
                    ? runtimeDpiScale
                    : 1f;
                // MoveMouseBy uses the physical movement amount, where 400 is the logical distance and needs to be scaled according to the current DPI.
                var retryMouseMoveDistance = Math.Max(1, (int)Math.Round(RetryMouseMoveDistance * dpiScale));
                for (var completedRetryCount = 0;; completedRetryCount++)
                {
                    using (var region = _runtime.CaptureToRectArea())
                    {
                        var assets = AutoPickAssets.Get(region, _config.AutoPickConfig.PickKey);
                        using var pick = region.Find(assets.PickRo);
                        if (pick.IsEmpty())
                        {
                            _logger.LogWarning("F option selection: No interaction key found, stop selecting {Text}", option);
                            return false;
                        }

                        var current = RecognizeCurrentOption(region, pick, ct);
                        _logger.LogInformation("F option selection: current text {Current}, target text {Expected}", current, expected);
                        if (current == expected)
                        {
                            ct.ThrowIfCancellationRequested();
                            await _runtime.Delay(60, ct);
                            InputHub.Foreground.Keyboard.KeyDown(assets.PickVk);
                            try
                            {
                                await _runtime.Delay(60, ct);
                            }
                            finally
                            {
                                InputHub.Foreground.Keyboard.KeyUp(assets.PickVk);
                            }
                            await _runtime.Delay(60, ct);
                            _logger.LogInformation("F option selection: confirmed and pressed {Key}, option {Text}", assets.PickVk, current);
                            return true;
                        }

                        var candidates = RecognizeOption(region, pick, ct);
                        var scrollClicks = GetScrollClicks(candidates, pick.ToRect(), expected);
                        if (scrollClicks.HasValue && scrollClicks.Value != 0)
                        {
                            clicks = scrollClicks.Value;
                            break;
                        }

                        if (completedRetryCount >= RecognitionRetryCount)
                        {
                            _logger.LogWarning(
                                "F option selection: After retrying {RetryCount} times, if the target does not exist, the position is ambiguous, or the text of the current line is inconsistent, cancel the selection {Text}",
                                RecognitionRetryCount, option);
                            return false;
                        }

                        _logger.LogWarning(
                            "F选项选择：目标不存在、位置有歧义或当前行文本不一致，鼠标向右移动 {Distance} 后进行第 {RetryIndex}/{RetryCount} 次重试，目标 {Text}",
                            retryMouseMoveDistance, completedRetryCount + 1, RecognitionRetryCount, option);
                    }

                    ct.ThrowIfCancellationRequested();
                    await _runtime.Delay(60, ct);
                    InputHub.Foreground.Mouse.MoveMouseBy(retryMouseMoveDistance, 0);
                    await _runtime.Delay(60, ct);
                    // There is a delay in game processing input and screenshot source refresh, wait until it stabilizes before performing the next recognition.
                    await _runtime.Delay(200, ct);
                }

                _logger.LogInformation("F option selection: scroll {Count} squares toward {Direction}, target {Text}",
                    clicks > 0 ? "Up" : "Down", Math.Abs(clicks), option);
                for (var i = 0; i < Math.Abs(clicks); i++)
                {
                    ct.ThrowIfCancellationRequested();
                    // Each wheel input retains the interval before and after to avoid loss of continuous input at low frame rates.
                    await _runtime.Delay(60, ct);
                    InputHub.Foreground.Mouse.VerticalScroll(Math.Sign(clicks));
                    await _runtime.Delay(60, ct);
                }

                await _runtime.Delay(200, ct);
                using var confirmation = _runtime.CaptureToRectArea();
                var confirmationAssets = AutoPickAssets.Get(confirmation, _config.AutoPickConfig.PickKey);
                using var confirmationPick = confirmation.Find(confirmationAssets.PickRo);
                if (confirmationPick.IsEmpty())
                {
                    _logger.LogWarning("F option selection: interaction keys disappear after scrolling and no keystrokes are sent");
                    return false;
                }

                var confirmedText = RecognizeCurrentOption(confirmation, confirmationPick, ct);
                if (confirmedText != expected)
                {
                    _logger.LogWarning("F option selection: review failed after scrolling, current {Current}, expected {Expected}, no keystrokes are sent",
                        confirmedText, expected);
                    return false;
                }

                ct.ThrowIfCancellationRequested();
                await _runtime.Delay(60, ct);
                InputHub.Foreground.Keyboard.KeyDown(confirmationAssets.PickVk);
                try
                {
                    await _runtime.Delay(60, ct);
                }
                finally
                {
                    InputHub.Foreground.Keyboard.KeyUp(confirmationAssets.PickVk);
                }
                await _runtime.Delay(60, ct);
                _logger.LogInformation("F option selection: Review passed, {Key} pressed, option {Text}", confirmationAssets.PickVk, confirmedText);
                return true;
            }
            finally
            {
                runner.ResumeAutoPick();
            }
        }
        finally
        {
            SelectionLock.Release();
        }
    }

    private List<Region> RecognizeOption(ImageRegion region, Region pick, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var config = _config.AutoPickConfig;
        var rect = GetCandidateRect(CaptureSize.From(region), pick.ToRect(),
            config.ItemTextLeftOffset, config.ItemTextRightOffset);
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            _logger.LogWarning("F option recognition: Invalid candidate area {Rect}", rect);
            return [];
        }

        var results = region.FindMulti(RecognitionObject.Ocr(rect));
        try
        {
            ct.ThrowIfCancellationRequested();
            var candidates = MergeCandidateRows(results);
            _logger.LogInformation("F option identification: Found {Count} candidates: {Options}",candidates.Count,
                string.Join("；", candidates.Select((item, index) => $"{index + 1}. {item.Text} (Y={item.Y})")));
            return candidates;
        }
        finally
        {
            foreach (var result in results)
            {
                result.Dispose();
            }
        }
    }

    private string RecognizeCurrentOption(ImageRegion region, Region pick, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var config = _config.AutoPickConfig;
        var scale = CaptureSize.From(region).AssetScale;
        var rect = new Rect(pick.X + (int)(config.ItemTextLeftOffset * scale), pick.Y,
            (int)((config.ItemTextRightOffset - config.ItemTextLeftOffset) * scale), pick.Height);
        // The current line must be completely located in the screenshot, and the incomplete text after cropping cannot be used to confirm the interaction.
        if (rect.Width <= 0 || rect.Height <= 0 || rect.X < 0 || rect.Y < 0
            || rect.Right > region.Width || rect.Bottom > region.Height)
        {
            _logger.LogWarning("F option recognition: The current option text area is out of bounds {Rect}", rect);
            return string.Empty;
        }

        using var gradient = new Mat(region.CacheGreyMat, new Rect(rect.X, rect.Y, rect.Width, Math.Min(rect.Height, 3)));
        using var sobel = gradient.Sobel(MatType.CV_32F, 1, 0);
        if (sobel.Mean().Val0 < -3)
        {
            _logger.LogWarning("F option recognition: The current line is in the picking animation, skip confirmation");
            return string.Empty;
        }

        string text;
        using (var textMat = new Mat(region.SrcMat, rect))
        {
            var bounds = TextRectExtractor.GetTextBoundingRect(textMat);
            if (bounds.X < 20 && bounds.Width > 5 && bounds.Height > 5)
            {
                using var textOnly = new Mat(textMat, new Rect(0, 0, Math.Min(bounds.Right + 5, textMat.Width), textMat.Height));
                text = OcrFactory.Paddle.OcrWithoutDetector(textOnly);
            }
            else
            {
                text = OcrFactory.Paddle.Ocr(textMat);
            }
        }

        ct.ThrowIfCancellationRequested();
        return NormalizeText(text);
    }

    internal static Rect GetCandidateRect(CaptureSize size, Rect pick, int leftOffset, int rightOffset)
    {
        var scale = size.AssetScale;
        var textLeft = pick.X + (int)(leftOffset * scale);
        var left = Math.Clamp(textLeft, 0, size.Width);
        var right = Math.Clamp(textLeft + (int)((rightOffset - leftOffset) * scale), 0, size.Width);
        var top = Math.Clamp(pick.Top - (int)(500 * scale), 0, size.Height);
        var bottom = Math.Clamp(size.Height - (int)(220 * scale), 0, size.Height);
        return new Rect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }

    internal static List<Region> MergeCandidateRows(IEnumerable<Region> results)
    {
        var rows = new List<List<Region>>();
        foreach (var item in results.Where(r => r.Width > 0 && r.Height > 0 && NormalizeText(r.Text).Length > 0)
                     .OrderBy(r => r.Y).ThenBy(r => r.X))
        {
            // Multiple OCR boxes on the same line are only counted as one candidate to avoid the number of scroll wheel steps being amplified by text fragments.
            var row = rows.FirstOrDefault(group => group.Any(other =>
                Math.Min(other.Bottom, item.Bottom) - Math.Max(other.Top, item.Top)
                > Math.Min(other.Height, item.Height) / 2d));
            if (row is null)
            {
                rows.Add([item]);
            }
            else
            {
                row.Add(item);
            }
        }

        return rows.Select(row => new Region
        {
            X = row.Min(r => r.X),
            Y = row.Min(r => r.Y),
            Width = row.Max(r => r.Right) - row.Min(r => r.X),
            Height = row.Max(r => r.Bottom) - row.Min(r => r.Y),
            Text = NormalizeText(string.Concat(row.OrderBy(r => r.X).Select(r => r.Text)))
        }).OrderBy(r => r.Y).ToList();
    }

    internal static int? GetScrollClicks(IReadOnlyList<Region> candidates, Rect pick, string expected)
    {
        var targetIndices = Enumerable.Range(0, candidates.Count)
            .Where(i => NormalizeText(candidates[i].Text) == NormalizeText(expected)).ToList();
        var currentIndices = Enumerable.Range(0, candidates.Count)
            .Where(i => candidates[i].Top < pick.Bottom && candidates[i].Bottom > pick.Top).ToList();
        if (targetIndices.Count != 1 || currentIndices.Count != 1)
        {
            return null;
        }

        // Candidates are sorted in ascending Y order; negative wheel values ​​are sent when the target is below.
        return currentIndices[0] - targetIndices[0];
    }

    internal static string NormalizeText(string text)
    {
        return string.Concat(text.Where(c => !char.IsWhiteSpace(c)))
            .Replace('【', '「').Replace('[', '「').Replace('】', '」').Replace(']', '」');
    }
}
