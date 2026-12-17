using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.AutoDomain.TrainingGuide;
using BetterGenshinImpact.GameTask.Common;
using Microsoft.Extensions.Logging;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.AutoDomain;

// Low world level adaptation: Identify entrance layout, verify selected and unlocked status, and select available difficulty.
public partial class AutoDomainTask
{
    private TrainingGuideEntryLayout? _guideEntryLayout;
    private readonly Dictionary<bool, int> _guideDifficultyCaps = new();

    // Identifies the portal layout, providing row numbers for selecting available difficulties by material family.
    private async Task<TrainingGuideEntry[]> PrepareGuideEntriesForLowAR(bool allOpen)
    {
        using (var screen = _runtime.CaptureToRectArea())
            _runtime.GameRegion1080PPosMove((int)(screen.Width * .25), (int)(screen.Height * .5));
        await _runtime.Delay(100, _ct);
        TrainingGuideEntry[] candidates = Array.Empty<TrainingGuideEntry>();
        _guideEntryLayout = null;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            if ((allOpen && attempt == 0) || (!allOpen && attempt == 1))
            {
                for (var i = 0; i < 37; i++) { InputHub.Foreground.Mouse.VerticalScroll(-1); await _runtime.Delay(60, _ct); }
                await _runtime.Delay(600, _ct);
            }
            using var capture = _runtime.CaptureToRectArea();
            var rows = capture.FindMulti(RecognitionObject.Ocr(0, capture.Height * .12, capture.Width * .47, capture.Height * .84));
            var groupingId = $"entry-group-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}";
            try
            {
                var scale = capture.Height / 1080d;
                var rawRows = rows.Select(r => new { Region = r, Entry = TrainingGuideEntryCatalog.Find(_guideDomainName!, r.Text),
                    CenterY = r.Y + r.Height / 2d }).OrderBy(r => r.CenterY).ToArray();
                TrainingGuideDiagnostics.LogEntryVerification(groupingId,
                    $"Group initialization; round ={attempt + 1}/3；限时全开={allOpen};Screen={capture.Width}x{capture.Height};Original OCR=" +
                    string.Join(" | ", rawRows.Select(r => $"[{r.Region.Text}]，区域=({r.Region.X},{r.Region.Y},{r.Region.Width},{r.Region.Height}), center Y={r.CenterY:F1}, match ={r.Entry?.Entry ?? "Not confirmed"}")));
                // Keep the physical header row first. You cannot first delete the row whose name fails to match and then add three rows from above.
                var titleRows = rawRows.Where(r => r.Entry != null || r.Region.Text.Contains("Domain")).ToArray();
                // Duplicate OCR of the same title will only count as one line; conflicting or unrecognized results will be rejected by the verification below.
                var physicalRows = titleRows.Where((r, i) => i == 0 ||
                    r.CenterY - titleRows[i - 1].CenterY > 20 * scale).ToArray();
                var count = allOpen ? 3 : 4;
                var bottomRows = physicalRows.TakeLast(count).ToArray();
                TrainingGuideDiagnostics.LogEntryVerification(groupingId,
                    $"Title OCR number={titleRows.Length}; number of physical lines after deduplication={physicalRows.Length}; bottom line to be verified=" +
                    string.Join(" | ", bottomRows.Select(r => $"[{r.Region.Text}]@{r.CenterY:F1}=>{r.Entry?.Entry ?? "Not confirmed"}")));
                if (bottomRows.Length != count || bottomRows.Any(r => r.Entry == null) ||
                    bottomRows.Zip(bottomRows.Skip(1), (a, b) => b.CenterY - a.CenterY)
                        .Any(gap => gap < 90 * scale || gap > 130 * scale))
                    throw new InvalidOperationException("The continuous entry at the bottom is missing a line, the line spacing is abnormal, or the name is not confirmed, and the top entry cannot be used to fill the space.");
                // Even if the entire title is missed, the group above it cannot be mistaken for the end of the list.
                if (rawRows.Any(r => r.Region.Text.Contains("Recommended") && r.Region.Text.Contains("grade") &&
                    r.CenterY > bottomRows[^1].CenterY + 90 * scale))
                    throw new InvalidOperationException("There are still other entrance instructions below the last title, and it is suspected that the last line of title has been missed.");
                var namedRows = physicalRows.Where(r => r.Entry != null).ToArray();
                // There are only four lines in the normal opening, which must be completely identified to avoid missing the III after the last line as IV.
                if (!allOpen && (namedRows.Length != 4 || namedRows.Select(r => r.Entry).Distinct().Count() != 1 ||
                    namedRows.Any(r => r.Region.Y <= capture.Height * .12 ||
                        r.Region.Y + r.Region.Height >= capture.Height * .96)))
                    throw new InvalidOperationException("Four unconfirmed and complete entrances with the same name are generally open.");
                _guideEntryLayout = new TrainingGuideEntryLayout(namedRows.Select(r =>
                    new TrainingGuideEntryLayout.Row(r.Entry!, r.Region.Y + r.Region.Height / 2d)).ToArray(),
                    allOpen ? 3 : 1, capture.Height / 1080d);
                candidates = _guideEntryLayout.Group;
                TrainingGuideDiagnostics.Detail("Training entrance grouping: {Count} rows for each group, IV at the bottom, line spacing {Pitch:F1}; name order {Names}; Roman numerals do not participate in positioning",
                    candidates.Length, _guideEntryLayout.Pitch, string.Join("、", candidates.Select(e => e.Entry)));
                if (!allOpen && attempt == 0)
                    TrainingGuideDiagnostics.Detail("Training entrance: All four rows are fully visible in normal open mode. Skip scrolling and select difficulty directly by location.");
                break;
            }
            catch (InvalidOperationException e)
            {
                TrainingGuideDiagnostics.Save(capture.SrcMat, "failed-screen", groupingId);
                TrainingGuideDiagnostics.LogEntryVerification(groupingId,
                    $"Grouping failed; reason ={e.Message};Follow-up={(attempt == 2 ? "Stop" : !allOpen && attempt == 0 ? "Check again after scrolling to the bottom" : "Wait and review later")}");
                if (attempt == 2) throw;
            }
            finally { foreach (var row in rows) row.Dispose(); }
            await _runtime.Delay(600, _ct);
        }
        return candidates;
    }

    private sealed record GuideEntryClick(string Text, double CenterY, int Width, int Height, int Index);

    // After the list reaches the bottom, search by the same family level by level; other adjacent family entries cannot be regarded as lower levels.
    private async Task<int> SelectGuideEntryForLowAR(TrainingGuideEntry entry, int difficulty)
    {
        for (; difficulty >= 1; difficulty--)
        {
            var clicked = await ClickGuideEntryForLowAR(entry, difficulty);
            var verificationStarted = System.Diagnostics.Stopwatch.GetTimestamp();
            bool? unlocked = null;
            for (var attempt = 0; attempt < 3; attempt++)
            {
                var captureStartedAt = DateTime.Now;
                var elapsedBeforeCapture = System.Diagnostics.Stopwatch.GetElapsedTime(verificationStarted).TotalMilliseconds;
                using var screen = _runtime.CaptureToRectArea();
                var titles = screen.FindMulti(RecognitionObject.Ocr(0, screen.Height * .12, screen.Width * .47, screen.Height * .84));
                bool selectionConfirmed;
                bool layoutStable;
                var stableAnchors = 0;
                var titleDetails = string.Empty;
                try
                {
                    var entryRows = titles.Where(r => r.Text.Contains("Domain")).Select(r => new
                    {
                        Row = r,
                        NameMatches = TrainingGuideEntryCatalog.Find(entry.Domain, r.Text) == entry,
                        Difficulty = TrainingGuideDropExpectations.ReadDifficulty(r.Text),
                        HighlightRatio = TrainingGuideEntrySelection.HighlightRatio(screen.SrcMat, r.Y, r.Height)
                    }).ToArray();
                    var selectedRows = entryRows.Where(r => r.HighlightRatio >= TrainingGuideEntrySelection.MinimumHighlightRatio).ToArray();
                    var layout = _guideEntryLayout!;
                    var namedRows = entryRows.Select(r => new { Value = r,
                        Entry = TrainingGuideEntryCatalog.Find(entry.Domain, r.Row.Text) })
                        .Where(r => r.Entry != null).Select(r => new TrainingGuideEntryLayout.Row(
                            r.Entry!, r.Value.Row.Y + r.Value.Row.Height / 2d)).ToArray();
                    layoutStable = screen.Width == clicked.Width && screen.Height == clicked.Height &&
                        layout.TryUpdate(namedRows);
                    stableAnchors = layoutStable ? layout.MatchedRows : 0;
                    selectionConfirmed = selectedRows.Length == 1 && selectedRows[0].NameMatches && layoutStable &&
                        layout.IsTarget(new TrainingGuideEntryLayout.Row(entry,
                            selectedRows[0].Row.Y + selectedRows[0].Row.Height / 2d), clicked.Index);
                    titleDetails = string.Join(" | ", entryRows.Select(r =>
                            $"原文=[{r.Row.Text}]，位置=({r.Row.X},{r.Row.Y},{r.Row.Width},{r.Row.Height}), name match ={r.NameMatches}, parsing difficulty ={r.Difficulty}, highlight ratio ={r.HighlightRatio:F4}"));
                }
                finally { foreach (var title in titles) title.Dispose(); }
                using var button = screen.Find(RecognitionObject.Ocr(screen.Width * .48, screen.Height * .80, screen.Width * .5, screen.Height * .18));
                var text = TrainingGuideMaterialCatalog.Normalize(button.Text);
                if (selectionConfirmed)
                {
                    if (text.Contains("adventure level") && text.Contains("Unlock")) unlocked = false;
                    else if (text.Contains(singlePlayerChallengeString)) unlocked = true;
                }
                if (TrainingGuideDiagnostics.Enabled)
                {
                    var captureId = $"entry-check-{captureStartedAt:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}";
                    var message = $"target ={entry.Domain}/{entry.Entry};Target difficulty ={difficulty};Verification round={attempt + 1}/3；截图开始={captureStartedAt:O}; Time consuming after clicking method returns={elapsedBeforeCapture:F0}ms (700ms has been waited in the method); screen ={screen.Width}x{screen.Height}；左侧OCR区域=(0%,12%,47%,84%)；入口行=[{titleDetails}]；点击前原文=[{clicked.Text}]；点击前中心Y={clicked.CenterY:F1};Number of matching lines={stableAnchors};Overall displacement ={_guideEntryLayout!.LastShift:F1}; Bottom line number ={clicked.Index}; List position is stable ={layoutStable}; Confirm difficulty basis = bottom IV grouping and row order; highlight threshold ={TrainingGuideEntrySelection.MinimumHighlightRatio:F2}; Target row selected and confirmed ={selectionConfirmed}；按钮OCR区域=(48%,80%,50%,18%)；按钮原文=[{button.Text}]；按钮标准化=[{text}]；包含冒险等阶={text.Contains("adventure level")};contains unlock={text.Contains("Unlock")}；挑战匹配词=[{singlePlayerChallengeString}]；包含挑战={text.Contains(singlePlayerChallengeString)};result={(unlocked == true ? "Unlocked" : unlocked == false ? "Not unlocked" : "Not confirmed")}";
                    TrainingGuideDiagnostics.LogEntryVerification(captureId, message);
                    TrainingGuideDiagnostics.Save(screen.SrcMat, "screen", captureId);
                }
                if (unlocked != null) break;
                if (!layoutStable && attempt < 2)
                    Logger.LogWarning("The arrangement of the training entrance has not yet been confirmed: {Entry} Difficulty {Difficulty}, waiting for review after stabilization",
                        entry.Entry, difficulty);
                await _runtime.Delay(400, _ct);
            }
            if (unlocked == true) return difficulty;
            if (unlocked == null) throw new InvalidOperationException($"{entry.Entry}: The selected difficulty or challenge button has not been confirmed, and the recognition failure cannot be regarded as not unlocked.");
            _guideDifficultyCaps[entry.IsWeapon] = difficulty - 1;
            Logger.LogInformation("Training plan: {Entry} Difficulty {Difficulty} Not unlocked, similar materials will be checked from a lower level later", entry.Entry, difficulty);
        }
        throw new InvalidOperationException($"{entry.Entry}: All difficulties have not been unlocked, and the training plan has been stopped.");
    }

    private async Task<GuideEntryClick> ClickGuideEntryForLowAR(TrainingGuideEntry entry, int difficulty)
    {
        var layout = _guideEntryLayout ?? throw new InvalidOperationException("Entry group has not been established yet");
        var targetIndex = layout.Index(entry, difficulty);
        var failedFrames = 0;
        var missingTargetFrames = 0;
        var afterUpwardScroll = false;
        for (var page = 0; page < 80; page++)
        {
            using var screen = _runtime.CaptureToRectArea();
            var rows = screen.FindMulti(RecognitionObject.Ocr(0, screen.Height * .12, screen.Width * .47, screen.Height * .84));
            var direction = 0;
            try
            {
                var namedRows = rows.Select(r => new { Region = r, Entry = TrainingGuideEntryCatalog.Find(entry.Domain, r.Text) })
                    .Where(r => r.Entry != null).ToArray();
                if (!layout.TryUpdate(namedRows.Select(r => new TrainingGuideEntryLayout.Row(
                        r.Entry!, r.Region.Y + r.Region.Height / 2d)).ToArray(), afterUpwardScroll))
                {
                    if (++failedFrames >= 3)
                        throw new InvalidOperationException("Entrance arrangement or displacement is unclear, stop to avoid mis-selection difficulty");
                }
                else
                {
                    failedFrames = 0;
                    afterUpwardScroll = false;
                    var target = namedRows.FirstOrDefault(r => layout.IsTarget(
                        new TrainingGuideEntryLayout.Row(r.Entry!, r.Region.Y + r.Region.Height / 2d), targetIndex));
                    if (target != null && target.Region.Y >= screen.Height * .14 &&
                        target.Region.Y + target.Region.Height < screen.Height * .95)
                    {
                        var clicked = new GuideEntryClick(target.Region.Text,
                            target.Region.Y + target.Region.Height / 2d, screen.Width, screen.Height, targetIndex);
                        TrainingGuideDiagnostics.Detail("Sequential positioning of the cultivation entrance: {Entry} Difficulty {Difficulty}, Bottom starting line number {Index}, Center Y {Y:F1}, Overall displacement {Shift:F1}",
                            entry.Entry, difficulty, targetIndex, clicked.CenterY, layout.LastShift);
                        target.Region.Click();
                        await _runtime.Delay(700, _ct);
                        return clicked;
                    }
                    var y = layout.Y(targetIndex);
                    // If you miss a read within the visible range, try again in place. You cannot guess the difficulty by scrolling.
                    if (y < screen.Height * .17) direction = 1;
                    else if (y > screen.Height * .92) direction = -1;
                    else if (++missingTargetFrames >= 3)
                        throw new InvalidOperationException($"{entry.Entry} Difficulty {difficulty}: The target location is visible, but if it is still not confirmed after checking three times in situ, click on the entrance to stop searching.");
                }
            }
            finally { foreach (var row in rows) row.Dispose(); }
            if (direction != 0)
            {
                missingTargetFrames = 0;
                _runtime.GameRegion1080PPosMove((int)(screen.Width * .25), (int)(screen.Height * .5));
                // Normally open entrances have the same name and only roll one space at a time to maintain small displacement tracking; fully open modes can be aligned according to the name cycle.
                var scrollCount = direction > 0 && layout.Group.Length > 1 ? 5 : 1;
                for (var step = 0; step < scrollCount; step++)
                {
                    InputHub.Foreground.Mouse.VerticalScroll(direction);
                    await _runtime.Delay(60, _ct);
                }
                afterUpwardScroll = direction > 0 && scrollCount > 1;
                TrainingGuideDiagnostics.Detail("Training entrance search: scrolling direction {Direction}, this time {Count} grid, wait and re-confirm the entrance arrangement",
                    direction > 0 ? "up" : "down", scrollCount);
            }
            await _runtime.Delay(500, _ct);
        }
        throw new InvalidOperationException($"Not found {entry.Entry} Difficulty {difficulty}, stopped to avoid selecting other material families");
    }

    /// <summary>Create the row number from the bottom IV group; normal opening is tracked by small displacement, and fully open is aligned by the entrance name cycle. </summary>
    private sealed class TrainingGuideEntryLayout
    {
        internal sealed record Row(TrainingGuideEntry Entry, double Y);
        public TrainingGuideEntry[] Group { get; }
        public double Pitch { get; }
        public double BottomY { get; private set; }
        public double LastShift { get; private set; }
        public int MatchedRows { get; private set; }
        private readonly double _tolerance;

        public TrainingGuideEntryLayout(Row[] rows, int groupSize, double scale)
        {
            rows = rows.OrderBy(r => r.Y).ToArray();
            if (rows.Length < Math.Max(3, groupSize))
                throw new InvalidOperationException("Insufficient entrances at the bottom to create difficulty groups");
            _tolerance = 12 * scale;
            var gaps = rows.Zip(rows.Skip(1), (a, b) => b.Y - a.Y)
                .Where(g => g >= 90 * scale && g <= 130 * scale).OrderBy(g => g).ToArray();
            if (gaps.Length < 2) throw new InvalidOperationException("Entry line spacing is not confirmed, stop creating difficulty groups");
            Pitch = gaps[gaps.Length / 2];
            Group = rows.TakeLast(groupSize).Select(r => r.Entry).ToArray();
            if (Group.Distinct().Count() != groupSize)
                throw new InvalidOperationException("The entry group name at the bottom is duplicated, stop creating difficulty groups.");
            BottomY = rows[^1].Y;
            if (!TryUpdate(rows)) throw new InvalidOperationException("The bottom entrance arrangement does not conform to the difficulty grouping, so planning is stopped.");
        }

        public int Index(TrainingGuideEntry entry, int difficulty)
        {
            var member = Array.IndexOf(Group, entry);
            if (member < 0 || difficulty is < 1 or > 4)
                throw new InvalidOperationException("The target does not belong to the current entry group");
            return (4 - difficulty) * Group.Length + Group.Length - 1 - member;
        }

        public double Y(int index) => BottomY - index * Pitch;

        public bool IsTarget(Row row, int index) =>
            row.Entry == Expected(index) && Math.Abs(row.Y - Y(index)) <= _tolerance;

        private TrainingGuideEntry Expected(int index) => Group[Group.Length - 1 - index % Group.Length];

        public bool TryUpdate(IReadOnlyList<Row> rows, bool afterUpwardScroll = false)
        {
            if (afterUpwardScroll && Group.Length > 1)
                return TryUpdateAfterUpwardScroll(rows);
            // The displacement is limited to half a row to prevent adjacent levels with the same name from being regarded as the original row during normal opening.
            // The caller only scrolls one space at a time and takes a screenshot again to confirm before the next scroll.
            var shifts = new List<double>();
            foreach (var row in rows)
            {
                var index = (int)Math.Round((BottomY - row.Y) / Pitch);
                if (index < 0 || index >= Group.Length * 4 || row.Entry != Expected(index)) return false;
                var shift = row.Y - Y(index);
                if (Math.Abs(shift) >= Pitch * .45) return false;
                shifts.Add(shift);
            }
            if (shifts.Count < 2) return false;
            shifts.Sort();
            var movement = shifts[shifts.Count / 2];
            if (shifts.Any(s => Math.Abs(s - movement) > _tolerance)) return false;
            var indices = rows.Select(r => (int)Math.Round((BottomY + movement - r.Y) / Pitch)).ToArray();
            if (indices.Distinct().Count() != indices.Length) return false;
            BottomY += movement;
            LastShift = movement;
            MatchedRows = rows.Count;
            return true;
        }

        private bool TryUpdateAfterUpwardScroll(IReadOnlyList<Row> rows)
        {
            if (rows.Count < 2) return false;
            // Five spaces upward will cross rows; aligned by the three named cycles, allowing forward movement but not across a complete cycle of the same name.
            // Reject if there are multiple alignment results or exceed the range. Five grids cannot be directly regarded as five lines.
            var candidates = new List<double>();
            for (var index = 0; index < Group.Length * 4; index++)
            {
                if (rows[0].Entry != Expected(index)) continue;
                var shift = rows[0].Y - Y(index);
                if (shift < -_tolerance || shift > Pitch * (Group.Length - .5)) continue;
                var indices = rows.Select(r => (int)Math.Round((BottomY + shift - r.Y) / Pitch)).ToArray();
                if (indices.Distinct().Count() != rows.Count) continue;
                if (rows.Where((r, i) => indices[i] < 0 || indices[i] >= Group.Length * 4 ||
                        r.Entry != Expected(indices[i]) ||
                        Math.Abs(r.Y - (Y(indices[i]) + shift)) > _tolerance).Any()) continue;
                var shifts = rows.Select((r, i) => r.Y - Y(indices[i])).OrderBy(s => s).ToArray();
                candidates.Add(shifts[shifts.Length / 2]);
            }
            if (candidates.Count != 1) return false;
            LastShift = candidates[0];
            BottomY += LastShift;
            MatchedRows = rows.Count;
            return true;
        }
    }

    /// <summary> Check the light selected background of the row with the portal title on the left; do not use the lock icon to determine selection. </summary>
    private static class TrainingGuideEntrySelection
    {
        public const double MinimumHighlightRatio = .8;

        public static double HighlightRatio(Mat screen, int titleY, int titleHeight)
        {
            // Take the blank area on the right side of the list and at the same height as the title, avoiding text, locks, and floating logs on the left.
            // The position must be provided by the OCR of the current screenshot, and the coordinates before scrolling cannot be reused.
            var left = (int)(screen.Width * .32);
            var right = (int)(screen.Width * .43);
            if (titleHeight <= 0 || titleY < screen.Height * .12 ||
                titleY + titleHeight > screen.Height * .96 || right <= left)
                return 0;

            using var region = new Mat(screen, new Rect(left, titleY, right - left, titleHeight));
            using var bgr = new Mat();
            if (region.Channels() == 4) Cv2.CvtColor(region, bgr, ColorConversionCodes.BGRA2BGR);
            else if (region.Channels() == 3) region.CopyTo(bgr);
            else return 0;

            var highlighted = 0;
            for (var y = 0; y < bgr.Height; y++)
            for (var x = 0; x < bgr.Width; x++)
            {
                var pixel = bgr.At<Vec3b>(y, x);
                var minimum = Math.Min(pixel.Item0, Math.Min(pixel.Item1, pixel.Item2));
                var maximum = Math.Max(pixel.Item0, Math.Max(pixel.Item1, pixel.Item2));
                // Off-white highlights; ordinary dark blue background and yellow hovering border cannot meet the conditions for large areas of light color.
                if (minimum >= 170 && maximum - minimum <= 75 && pixel.Item2 + 10 >= pixel.Item0)
                    highlighted++;
            }
            return highlighted / (double)(bgr.Width * bgr.Height);
        }
    }
}
