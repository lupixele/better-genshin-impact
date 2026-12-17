using BetterGenshinImpact.GameTask.I18n;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.AutoDomain.Model;
using BetterGenshinImpact.GameTask.AutoDomain.TrainingGuide;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.Common.Resin;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.Helpers;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using Wpf.Ui.Violeta.Controls;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.AutoDomain;

// Secret realm scanning, entrance selection, inventory reading and resin planning of the cultivation guide.
public partial class AutoDomainTask
{
    private bool _guidePlanning;
    private bool _guideRewardResolutionUnsupported;
    private bool GuideRewardRecognitionEnabled =>
        _taskParam.TrainingGuideRewardRecognitionEnabled && !_guideRewardResolutionUnsupported;

    private void CheckGuideRewardResolution()
    {
        _guideRewardResolutionUnsupported = false;
        if (!_guidePlanning || !GuideRewardRecognitionEnabled) return;
        using var capture = _runtime.CaptureToRectArea();
        if (capture.Width == 1920 && capture.Height == 1080) return;
        if (!_taskParam.TrainingGuideRewardFailureBudgetEnabled)
            throw new InvalidOperationException($"Training plan: The current screenshot resolution {capture.Width}×{capture.Height} does not support reward recognition, and the fixed budget is not enabled; please use 1920×1080 or higher 16:9 resolution and try again");

        // It only affects this run and does not modify user configuration or task parameters.
        _guideRewardResolutionUnsupported = true;
        Logger.LogWarning("Training plan: The current screenshot resolution is {Width}×{Height}. Reward recognition is not supported. This task is executed according to the initial budget. Please manually verify the inventory.",
            capture.Width, capture.Height);
    }
    private readonly Dictionary<TrainingGuideEntry, double> _guideEntryPositions = new();
    private enum GuideNextAction { Continue, Stop, AdvancePlan }
    private GuideNextAction _guideNextAction;
    private string? _guideScannedDomain;
    private readonly List<(TrainingGuideEntry Entry, int Difficulty, string Key)> _guidePendingEntries = new();
    private readonly HashSet<string> _guideDomainsWithObservedDemand = new();
    private int _guideRounds;
    private int _guideRoundResin;
    /// <summary>Resin inventory snapshot after receiving the award in the latest training plan, used to estimate the remaining combinations. </summary>
    private ResinStatus? _guideResinStatus;
    private IReadOnlyDictionary<string, int>? _guideRoundRewards;
    private string? _guideLevelKey;
    private TrainingGuideFamilyPlan? _guideActivePlan;
    private readonly Dictionary<string, TrainingGuideFamilyPlan> _guidePlans = new();
    private readonly HashSet<string> _guideProcessedLevels = new();
    private readonly HashSet<string> _guideProcessedDomains = new();
    private List<string>? _guideDomainCandidates;
    /// <summary>The custom training target for this run; parsed by parameters in Initialize, null means the in-game training plan will be used. </summary>
    private Dictionary<TrainingGuideMaterial, int>? _guideCustomTargets;
    private readonly HashSet<string> _guideUnavailableFamilies = new();
    private sealed class GuideDomainCompleteException : Exception { }


    private int GuideReservePercent => TrainingGuideRunCalculator.ResolveCraftingBonusReservePercent(
        _taskParam.TrainingGuideRunPreference, _taskParam.TrainingGuideCraftingBonusReservePercent);

    private void ResetTrainingGuideState()
    {
        _guideRounds = 0;
        _guideDifficultyCaps.Clear();
        _guideEntryLayout = null;
        _guideResinStatus = null;
        _guideDomainsWithObservedDemand.Clear();
        _guideDomainName = null;
        _guideActivePlan = null;
        _guideProcessedLevels.Clear();
        _guideProcessedDomains.Clear();
        _guideUnavailableFamilies.Clear();
        _guideDomainCandidates = null;
        _guidePlans.Clear();
        ClearGuideEntryQueue();
        _guideNextAction = GuideNextAction.Continue;
    }

    private async Task RunTrainingGuidePlan()
    {
        while (_guideRounds < _taskParam.DomainRoundNum)
        {
            _ct.ThrowIfCancellationRequested();
            if (_guideDomainName == null)
            {
                _guideDomainName = await FindNextGuideDomain();
                if (_guideDomainName == null)
                {
                    if (_guideUnavailableFamilies.Count > 0)
                    {
                        Logger.LogWarning("The custom training goals have not been completed. The following material entrances are not open or recognized. The task is stopped: {Families}",
                            string.Join("、", _guideUnavailableFamilies.Select(FormatGuideFamily)));
                        // The goals are not all completed and settlement cannot be completed by swiping.
                        _stopReason = ResinStopReason.NoUsableOption;
                        return;
                    }
                    // The training plan has been completed; when an alternative secret realm is configured, the reason for the end will be updated by the award receiving process of the alternative secret realm.
                    _stopReason = ResinStopReason.TargetReached;
                    await RunGuideFallback();
                    return;
                }
            }
            _guideNextAction = GuideNextAction.Continue;
            try { await DoDomain(); }
            catch (GuideDomainCompleteException)
            {
                _guideProcessedDomains.Add(_guideDomainName);
                Logger.LogInformation("Training plan: {Domain} There is currently no entry to be executed; advanced materials that have not been displayed will not be counted towards this goal.", _guideDomainName);
                _guideDomainName = null;
                _guideActivePlan = null;
                ClearGuideEntryQueue();
                await new ReturnMainUiTask(_runtime).Start(_ct);
                continue;
            }
            // The mission ends when the resin is insufficient and the times are exhausted, and the next secret realm or alternative secret realm will not be switched.
            if (_guideNextAction is GuideNextAction.Continue or GuideNextAction.Stop) return;
            if (!await Bv.WaitForMainUi(_runtime, _ct, 30))
                throw new InvalidOperationException("After exiting the secret realm, return to the main interface without confirmation and stop re-entering.");
            await _runtime.Delay(800, _ct);
            if (_guideNextAction == GuideNextAction.AdvancePlan)
            {
                _guidePendingEntries.RemoveAll(e => _guideProcessedLevels.Contains(e.Key));
                if (_guideScannedDomain == _guideDomainName && _guidePendingEntries.Count == 0)
                {
                    Logger.LogInformation("Training plan: {Domain} All cached entries have been executed and will not be re-entered for review.", _guideDomainName);
                    _guideProcessedDomains.Add(_guideDomainName!);
                    _guideDomainName = null;
                    _guideActivePlan = null;
                    _guideLevelKey = null;
                    ClearGuideEntryQueue();
                    continue;
                }
                Logger.LogInformation("Training plan: Switch the remaining targets in the same secret realm, and there are {Count} entrances left", _guidePendingEntries.Count);
            }
            // The next round starts again from the normal entry of DoDomain -> TpDomain -> EnterDomain.
            // Keep the budget, completion record and candidate cache; only let the new screen re-establish the entrance coordinates and selected state.
            Logger.LogInformation("Training plan: The issue has been confirmed. The next round will be re-transmitted to {Domain} and the entrance will be re-selected.", _guideDomainName);
        }
    }

    private void ClearGuideEntryQueue()
    {
        _guideScannedDomain = null;
        _guidePendingEntries.Clear();
    }

    private async Task<string?> FindNextGuideDomain()
    {
        if (_guideDomainCandidates == null)
        {
            _guideDomainCandidates = _guideCustomTargets == null ? await ScanGuideDomains() :
                _guideCustomTargets.Keys.Select(m => TrainingGuideEntryCatalog.Entries.Single(e =>
                    e.Family == m.Family && e.IsWeapon == m.IsWeapon).Domain).Distinct().ToList();
            if (_guideCustomTargets != null)
                Logger.LogInformation("Custom cultivation plan (target inventory): {Targets}; skip promotion guide pre-reading",
                    string.Join("、", _guideCustomTargets.Select(p => $"{p.Key.Name}={p.Value}")));
        }
        var next = _guideDomainCandidates.FirstOrDefault(name => !_guideProcessedDomains.Contains(name));
        if (next != null) Logger.LogInformation("Training plan: Select {Domain} from this cache", next);
        return next;
    }

    /// <summary>
    /// Read-only scan the improvement guide, and return to the consecrated secret realm (the secret realm where the recommended holy relics of the character development plan are located) from top to bottom in the list; do not enter the material planning, and return to the main interface after the end.
    /// During the consecration transfer period, the stamina supply plan "follows the cultivation plan" and selects a secret realm; when the upgrade guide prompts that there are no training materials or there is no consecration secret realm in the list, the empty list will be returned.
    /// </summary>
    /// <param name="ct">Cancel token. </param>
    /// <returns>Consecrated secret realm names, in order of the ascension guide list. </returns>
    /// <exception cref="InvalidOperationException">Promotion guide page or list recognition failed. </exception>
    public async Task<IReadOnlyList<string>> ScanTrainingGuideArtifactDomainsAsync(CancellationToken ct)
    {
        _ct = ct;
        var artifactDomains = new List<string>();
        await ScanGuideDomains(artifactDomains: artifactDomains);
        Logger.LogInformation("Ascension Guide: Holy Relic Secret Realm {Domains}", artifactDomains.Count == 0 ? "none" : string.Join("、", artifactDomains));
        return artifactDomains;
    }

    /// <summary>
    /// Scan the material secret realm in the improvement guide and return the candidates that can enter the material planning in list order.
    /// </summary>
    /// <param name="firstOnly">Stop after finding the first material secret. </param>
    /// <param name="artifactDomains">Collect the consecrated secrets in list order when needed; do not collect when null. </param>
    /// <returns>Material secret realm candidate. </returns>
    private async Task<List<string>> ScanGuideDomains(bool firstOnly = false, List<string>? artifactDomains = null)
    {
        await OpenTrainingGuide();
        bool noTargets;
        using (var initial = _runtime.CaptureToRectArea())
        {
            // Lift the untargeted hint area in the center right of the guide, scaled to 1920×1080.
            using var empty = initial.Find(RecognitionObject.Ocr(initial.Width * (880d / 1920),
                initial.Height * (470d / 1080), initial.Width * (600d / 1920), initial.Height * (100d / 1080)));
            var text = string.Concat(empty.Text.Where(c => !char.IsWhiteSpace(c)));
            noTargets = text.Contains("There are currently no training materials available.", StringComparison.Ordinal);
            TrainingGuideDiagnostics.Detail("Candidate Secret Realm Test: No target prompt OCR [{Text}] before rolling, confirmed no target {NoTargets}", empty.Text, noTargets);
            if (!noTargets)
                _runtime.GameRegion1080PPosMove((int)(initial.Width * .52), (int)(initial.Height * .45));
        }
        if (noTargets)
        {
            Logger.LogInformation("Improvement Guide: Currently there are no culture materials available, skip list scanning");
            await new ReturnMainUiTask(_runtime).Start(_ct);
            return new List<string>();
        }
        // Here you only scroll the list of secret realm names, and do not drag or click on the reward materials in the adventure certificate.
        for (var i = 0; i < 20; i++) { InputHub.Foreground.Mouse.VerticalScroll(1); await _runtime.Delay(70, _ct); }
        await _runtime.Delay(500, _ct);
        var previous = new List<(string Name, int Y)>();
        using var previousListImage = new Mat();
        var confirmingBottom = false;
        var domains = new List<string>();
        var seen = new HashSet<string>();
        // Zhouben and the Secret Realm of Holy Relics can be used as evidence of successful page identification, but they cannot enter the material cultivation plan.
        var matcher = new TrainingGuideDomainMatcher(MapLazyAssets.Get().ScenesDic.Values
            .SelectMany(scene => scene.Points)
            .Where(point => point.Type is "BlessDomain" or "ForgeryDomain" or "MasteryDomain" or "TrounceDomain")
            .Select(point => point.Name).OfType<string>().Where(name => !string.IsNullOrWhiteSpace(name)),
            NormalizeGuideDomainName);
        for (var page = 0; page < 20; page++)
        {
            using var capture = _runtime.CaptureToRectArea();
            var rows = capture.FindMulti(RecognitionObject.Ocr(capture.Width * .39, capture.Height * .28,
                capture.Width * .18, capture.Height * .46));
            var current = new List<(string Name, int Y)>();
            var recognizedDomain = false;
            var countBefore = domains.Count;
            using var listImage = new Mat(capture.SrcMat, new Rect(
                (int)(capture.Width * .39), (int)(capture.Height * .28),
                (int)(capture.Width * .18), (int)(capture.Height * .46)));
            try
            {
                TrainingGuideDiagnostics.Detail("Candidate Secret Realm Test: The {Pass}th screenshot, a total of {Count} lines of OCR", page + 1, rows.Count);
                foreach (var row in rows.OrderBy(r => r.Y))
                {
                    var match = matcher.Match(row.Text);
                    TrainingGuideDiagnostics.Detail("Candidate secret test: original text [{Raw}], standardized [{Normalized}], position ({X},{Y}), matching [{Name}], result: {Result}",
                        row.Text, NormalizeGuideDomainName(row.Text), row.X, row.Y,
                        match?.Name ?? "No unique match",
                        match == null ? "Not a candidate" : !match.Value.Supported ? "Material planning is not supported" :
                        seen.Contains(match.Value.Name) ? "duplicate candidate" : "Add candidate");
                    if (match == null) continue;
                    recognizedDomain = true;
                    if (match.Value.Supported) current.Add((match.Value.Name, row.Y));
                    if (!seen.Add(match.Value.Name)) continue;
                    if (match.Value.Supported)
                    {
                        domains.Add(match.Value.Name);
                        if (firstOnly) break;
                    }
                    // The consecrated secret realm does not enter the material planning; when needed, it is collected in the order of the list for the consecrated transfer selection of the physical strength plan.
                    else if (artifactDomains != null && IsBlessDomain(match.Value.Name)) artifactDomains.Add(match.Value.Name);
                    else Logger.LogInformation("Training Plan: Ignore goals that do not support material planning {Domain}", match.Value.Name);
                }
            }
            finally { foreach (var row in rows) row.Dispose(); }
            if (firstOnly && domains.Count > 0)
            {
                await new ReturnMainUiTask(_runtime).Start(_ct);
                Logger.LogInformation("Improvement Guide: Select the first material secret realm {Domain} and do not continue scanning", domains[0]);
                return domains;
            }
            // Only the material secret realms are compared; garbled icons, regional text and weekly names are not involved in position judgment.
            var tolerance = Math.Max(1, (int)Math.Round(capture.Height * 8d / 1080));
            var stable = current.Count > 0 && current.Count == previous.Count &&
                current.Zip(previous, (a, b) => a.Name == b.Name && Math.Abs(a.Y - b.Y) <= tolerance).All(equal => equal);
            if (current.Count == 0 && previous.Count == 0 && !previousListImage.Empty())
            {
                // When there is no material book, use the list image to confirm whether to stop moving. Do not treat two empty OCRs as the end.
                stable = listImage.Size() == previousListImage.Size() &&
                    Cv2.Norm(listImage, previousListImage, NormTypes.L1) /
                    (listImage.Total() * listImage.Channels()) <= 1d;
            }
            stable &= domains.Count == countBefore;
            TrainingGuideDiagnostics.Detail("Candidate Secret Realm Test: The {Pass} recognition is completed, the position is stable {Stable}, the rolling stop review is {Confirming}, and the cumulative candidates are: {Domains}",
                    page + 1, stable, confirmingBottom, domains.Count == 0 ? "(null)" : string.Join("、", domains));
            if (stable && confirmingBottom)
            {
                if (current.Count == 0 && !recognizedDomain)
                {
                    using var empty = capture.Find(RecognitionObject.Ocr(capture.Width * .38, capture.Height * .25,
                        capture.Width * .45, capture.Height * .5));
                    TrainingGuideDiagnostics.Detail("Candidate Secret Realm Test: No target prompt review OCR【{Text}】", empty.Text);
                    if (!(empty.Text.Contains("None yet") || empty.Text.Contains("No") || empty.Text.Contains("Completed")))
                        throw new InvalidOperationException("The upgrade guide did not recognize the secret realm, nor confirmed that there was no target prompt; it stopped, and OCR failure cannot be regarded as target completion.");
                }
                await new ReturnMainUiTask(_runtime).Start(_ct);
                // When scanning the holy relic secret realm in a read-only manner, the caller outputs the results and does not prompt "cache candidate"
                if (artifactDomains == null)
                    Logger.LogInformation("Training plan: First scan cache {Count} candidate secret realms: {Domains}", domains.Count, string.Join("、", domains));
                return domains;
            }
            previous = current;
            listImage.CopyTo(previousListImage);
            confirmingBottom = stable;
            if (confirmingBottom)
            {
                TrainingGuideDiagnostics.Detail("Candidate Secret Realm Test: Suspicious to the end, stop scrolling and wait 800 milliseconds before reviewing");
                await _runtime.Delay(800, _ct);
                continue;
            }
            // Roll three times for the first time to avoid the title effect, and eight times per round after that; OCR after each batch is completed.
            var scrollSteps = page == 0 ? 3 : 8;
            for (var step = 0; step < scrollSteps; step++)
            {
                InputHub.Foreground.Mouse.VerticalScroll(-1);
                await _runtime.Delay(60, _ct);
            }
            await _runtime.Delay(600, _ct);
        }
        throw new InvalidOperationException("Boost guide name scan reaches cap, stops to avoid missing targets");
    }

    /// <summary> Determine whether the secret realm is a consecrated secret realm (a sacred relic secret realm). </summary>
    /// <param name="name">The name of the secret place. </param>
    /// Returns true when <returns> is a consecrated secret realm. </returns>
    private static bool IsBlessDomain(string name)
        => MapLazyAssets.Get().DomainPositionMap.TryGetValue(name, out var position) && position.Type == "BlessDomain";

    private async Task RunGuideFallback()
    {
        var name = _taskParam.TrainingGuideFallbackDomainName;
        if (string.IsNullOrWhiteSpace(name))
        {
            Logger.LogInformation("Training plan: no more goals, no alternative secret realm configured, ended");
            return;
        }
        if (name == TrainingGuideOption || !MapLazyAssets.Get().DomainPositionMap.ContainsKey(name))
            throw new InvalidOperationException("The alternative secret realm for the training plan is invalid and the manual secret realm must be selected.");
        var originalName = _taskParam.DomainName;
        var originalSelection = _taskParam.SundaySelectedValue;
        var originalRounds = _taskParam.DomainRoundNum;
        _guidePlanning = false;
        _guideDomainName = null;
        _guideActivePlan = null;
        try
        {
            _taskParam.DomainName = name;
            _taskParam.SundaySelectedValue = _taskParam.TrainingGuideFallbackSundaySelectedValue;
            _taskParam.DomainRoundNum = Math.Max(0, originalRounds - _guideRounds);
            if (_taskParam.DomainRoundNum > 0)
            {
                Logger.LogInformation("Training plan: switch to alternative secret realm {Domain}", name);
                await DoDomain();
            }
        }
        finally
        {
            _guidePlanning = true;
            _taskParam.DomainName = originalName;
            _taskParam.SundaySelectedValue = originalSelection;
            _taskParam.DomainRoundNum = originalRounds;
        }
    }

    // Select the entrance with cultivation requirements; read the inventory and establish a brushing plan when enabling count calculation.
    private async Task SelectTrainingGuideLevel(bool allOpen)
    {
        var candidates = _taskParam.TrainingGuideLowARAdaptationEnabled
            ? await PrepareGuideEntriesForLowAR(allOpen)
            : await PrepareGuideEntries(allOpen);
        if (!_guidePlanning)
        {
            foreach (var entry in candidates)
            {
                await SelectGuideEntry(entry, 4);
                if (await HasGuideEntryDemand(entry)) return;
            }
            throw new InvalidOperationException("Improvement Guide: No required roles are identified at all entrances, so stop challenging.");
        }
        // When you have completed the first scan of the entire secret realm, you can directly select the remaining plans and do not need to check the entrance again.
        if (_guideScannedDomain == _guideDomainName)
        {
            _guidePendingEntries.RemoveAll(e => _guideProcessedLevels.Contains(e.Key));
            if (_guidePendingEntries.Count == 0) throw new GuideDomainCompleteException();
            if (_guidePendingEntries.Any(e => !candidates.Contains(e.Entry)))
                throw new InvalidOperationException("The planned entrance is not in the current open list, stop using the old plan");
            await ActivateGuideEntry(_guidePendingEntries[0]);
            return;
        }
        var availableEntries = candidates.ToHashSet();
        var planned = new List<(TrainingGuideEntry Entry, int Difficulty, string Key)>();
        foreach (var entry in candidates)
        {
            if (_guideCustomTargets != null && !_guideCustomTargets.Keys.Any(m => m.Family == entry.Family && m.IsWeapon == entry.IsWeapon)) continue;
            var difficulty = _taskParam.TrainingGuideLowARAdaptationEnabled
                ? _guideDifficultyCaps.GetValueOrDefault(entry.IsWeapon, 4) : 4;
            var key = $"{entry.Domain}:{entry.Family}:{difficulty}";
            if (_guideProcessedLevels.Contains(key)) continue;
            difficulty = await SelectGuideEntry(entry, difficulty);
            key = $"{entry.Domain}:{entry.Family}:{difficulty}";
            if (_guideProcessedLevels.Contains(key)) continue;
            var materials = await ReadEntryMaterials(entry, difficulty);
            if (materials.Count == 0) continue;
            if (!_guidePlans.TryGetValue(key, out var plan)) _guidePlans[key] = plan = new(materials, difficulty);
            else if (GuideRewardRecognitionEnabled) plan.Refresh(materials);
            var remaining = RemainingGuideResin(plan);
            if (remaining == null) throw new InvalidOperationException($"{entry.Entry}: There is a lack of inventory among the identified materials, and the brushing cannot be started.");
            ReportGuidePlan(entry.Entry, plan, remaining.Value, atEntry: true);
            if (remaining == 0) _guideProcessedLevels.Add(key);
            else planned.Add((entry, difficulty, key));
        }
        if (_guideCustomTargets != null)
        {
            var requestedEntries = TrainingGuideEntryCatalog.Entries.Where(e => e.Domain == _guideDomainName &&
                _guideCustomTargets.Keys.Any(m => m.Family == e.Family && m.IsWeapon == e.IsWeapon)).ToArray();
            foreach (var available in availableEntries) _guideUnavailableFamilies.Remove(available.Family);
            foreach (var unavailable in requestedEntries.Where(e => !availableEntries.Contains(e)))
            {
                _guideUnavailableFamilies.Add(unavailable.Family);
                Logger.LogWarning("自定义培养目标：{Domain}/{Entry} 未开放或入口未识别，本次跳过", unavailable.Domain, unavailable.Entry);
            }
        }
        if (planned.Count == 0 && _guideCustomTargets == null &&
            !_guideDomainsWithObservedDemand.Contains(_guideDomainName!))
            throw new InvalidOperationException($"{_guideDomainName}: All candidate entrances have not confirmed the required roles, and the training task has been stopped. Please check the in-game training plan; the candidate cache will not be refreshed, and the candidate secret realm will not be entered.");
        if (planned.Count == 0) throw new GuideDomainCompleteException();
        _guideScannedDomain = _guideDomainName;
        _guidePendingEntries.Clear();
        _guidePendingEntries.AddRange(planned);
        await ActivateGuideEntry(_guidePendingEntries[0]);
    }

    private async Task ActivateGuideEntry((TrainingGuideEntry Entry, int Difficulty, string Key) selected)
    {
        var actualDifficulty = await SelectGuideEntry(selected.Entry, selected.Difficulty);
        if (actualDifficulty != selected.Difficulty)
            throw new InvalidOperationException("Available difficulty changes before starting challenge, old resin budget stopped being used");
        _guideLevelKey = selected.Key;
        _guideActivePlan = _guidePlans[selected.Key];
    }

    private async Task<TrainingGuideEntry[]> PrepareGuideEntries(bool allOpen)
    {
        _guideEntryPositions.Clear();
        if (allOpen)
        {
            using (var screen = _runtime.CaptureToRectArea())
                _runtime.GameRegion1080PPosMove(
                    (int)(screen.Width * .25), (int)(screen.Height * .5));
            await _runtime.Delay(100, _ct);
            for (var i = 0; i < 37; i++)
            {
                InputHub.Foreground.Mouse.VerticalScroll(-1);
                await _runtime.Delay(60, _ct);
            }
            await _runtime.Delay(400, _ct);
        }
        // The portal name is used to associate the material family, and the click position is determined by the open mode.
        TrainingGuideEntry[] candidates;
        using (var capture = _runtime.CaptureToRectArea())
        {
            var rows = capture.FindMulti(RecognitionObject.Ocr(0, capture.Height * .12,
                capture.Width * .47, capture.Height * .84));
            try
            {
                candidates = rows.OrderBy(r => r.Y)
                    .Select(r => TrainingGuideEntryCatalog.Find(_guideDomainName!, r.Text))
                    .Where(e => e != null).Select(e => e!).TakeLast(allOpen ? 3 : 1).ToArray();
            }
            finally { foreach (var row in rows) row.Dispose(); }
        }
        if (candidates.Length != (allOpen ? 3 : 1) || candidates.Distinct().Count() != candidates.Length)
            throw new InvalidOperationException("Improvement Guide: The material entrance name of the current secret realm is not recognized");
        for (var i = 0; i < candidates.Length; i++)
            _guideEntryPositions[candidates[i]] = allOpen ? .70 + i * .10 : 520d / 1080;
        return candidates;
    }

    private async Task<int> SelectGuideEntry(TrainingGuideEntry entry, int difficulty)
    {
        if (_taskParam.TrainingGuideLowARAdaptationEnabled)
            return await SelectGuideEntryForLowAR(entry, difficulty);
        await ClickGuideEntry(entry);
        return 4;
    }

    private async Task ClickGuideEntry(TrainingGuideEntry entry)
    {
        using var screen = _runtime.CaptureToRectArea();
        var y = _guideEntryPositions[entry];
        screen.ClickTo(screen.Width * .25, screen.Height * y);
        TrainingGuideDiagnostics.Detail("Cultivation entrance fixed position selection: {Entry}, X=25%, Y={Y:P1}", entry.Entry, y);
        await _runtime.Delay(700, _ct);
    }

    private static Rect FindGuideRewardBand(BetterGenshinImpact.GameTask.Model.Area.ImageRegion capture)
    {
        var texts = capture.FindMulti(RecognitionObject.Ocr(capture.Width * .48, capture.Height * .35, capture.Width * .5, capture.Height * .4));
        Rect band;
        try
        {
            var label = texts.FirstOrDefault(r => r.Text.Contains("possible rewards"));
            if (label == null) throw new InvalidOperationException("The entrance to the secret realm does not recognize the area where rewards may be obtained.");
            // Start at the bottom of the header, preserving the icon border and avoiding fixed offsets cutting off the top or bottom outline.
            var top = label.Y + label.Height + (int)(capture.Height * .006);
            if (top < 0 || top >= capture.Height)
                throw new InvalidOperationException("There is no valid screenshot area under the reward title. Stop scanning this entrance.");
            // The bonus area contains the icon and the required character bar below; the additional height is scaled by 12px at 1080P.
            var height = Math.Min((int)(capture.Height * .145) +
                (int)Math.Ceiling(capture.Height * (12d / 1080)), capture.Height - top);
            band = new Rect((int)(capture.Width * .475), top, (int)(capture.Width * .48), height);
            TrainingGuideDiagnostics.Detail("Secret realm material icon area positioning: screen {Width}x{Height}, title ({X},{Y},{W},{H}), crop {Band}",
                capture.Width, capture.Height, label.X, label.Y, label.Width, label.Height, band);
        }
        finally { foreach (var text in texts) text.Dispose(); }
        return band;
    }

    private async Task<bool> HasGuideEntryDemand(TrainingGuideEntry entry)
    {
        using var capture = _runtime.CaptureToRectArea();
        var band = FindGuideRewardBand(capture);
        using var strip = new Mat(capture.SrcMat, band);
        return await TrainingGuideDemandReader.ReadAsync(entry.Entry, strip, band, _ct);
    }

    private async Task<List<TrainingGuideMaterialReading>> ReadEntryMaterials(TrainingGuideEntry entry, int difficulty)
    {
        var level = entry.Entry;
        using var capture = _runtime.CaptureToRectArea();
        var band = FindGuideRewardBand(capture);
        using var strip = new Mat(capture.SrcMat, band);
        if (_guideCustomTargets == null)
        {
            if (!await TrainingGuideDemandReader.ReadAsync(entry.Entry, strip, band, _ct))
            {
                Logger.LogInformation("Training plan: {Level} The required role is not recognized in a single frame, skip this entry", entry.Entry);
                return new List<TrainingGuideMaterialReading>();
            }
            _guideDomainsWithObservedDemand.Add(_guideDomainName!);
        }
        var recognitionId = $"icons-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}";
        var locationDetails = new System.Text.StringBuilder();
        Action<string>? logLocation = !TrainingGuideDiagnostics.Enabled ? null : message => locationDetails.AppendLine(message);
        Action<Mat, string>? saveLocation = !TrainingGuideDiagnostics.Enabled ? null :
            (image, stage) => TrainingGuideDiagnostics.Save(image, stage, recognitionId);
        if (TrainingGuideDiagnostics.Enabled)
        {
            locationDetails.AppendLine($"entrance={level};Full screen ={capture.Width}x{capture.Height};Bonus area ={band}；以下矩形/边界坐标均相对奖励区域");
            TrainingGuideDiagnostics.Save(strip, "strip", recognitionId);
        }
        IReadOnlyList<Rect> icons;
        try
        {
            icons = TrainingGuideEntryMaterialIconLocator.FindIcons(strip, capture.Height / 1080d, logLocation, saveLocation);
        }
        finally
        {
            if (TrainingGuideDiagnostics.Enabled)
                TrainingGuideDiagnostics.LogIconLocation(recognitionId, locationDetails.ToString());
        }
        if (icons.Count == 0)
        {
            TrainingGuideDiagnostics.Save(strip, "entry-material-icons", recognitionId);
            throw new InvalidOperationException("The reward icon was not recognized at the entrance to the secret realm and the click has been stopped." + TrainingGuideDiagnostics.TroubleshootingHint);
        }
        var materials = new List<TrainingGuideMaterialReading>();
        var identified = new List<(Rect Icon, TrainingGuideMaterial Material)>();
        // The entire entrance shares the model session. First confirm the family to which the material belongs before opening any material pop-up window.
        using (var recognizer = ItemIconRecognizerFactory.CreateConfigured())
        {
            // The first two items are fixed universal rewards; the third item checks the favorability experience first, and if there is no match, the material will be recognized normally.
            TrainingGuideDiagnostics.Detail("Training icon scan {Level}: Skip the first two general rewards and start verification from the third one", level);
            for (var index = 2; index < icons.Count; index++)
            {
                _ct.ThrowIfCancellationRequested();
                var rect = icons[index];
                using var crop = new Mat(strip, rect);
                using var bgr = new Mat();
                if (crop.Channels() == 4) Cv2.CvtColor(crop, bgr, ColorConversionCodes.BGRA2BGR);
                else crop.CopyTo(bgr);
                using var normalized = new Mat();
                Cv2.Resize(bgr, normalized, new Size(125, 125), 0, 0, InterpolationFlags.Cubic);
                if (index == 2 && TrainingGuideFriendshipIcon.Matches(normalized, Logger, recognitionId, level))
                {
                    if (TrainingGuideDiagnostics.Enabled)
                        TrainingGuideDiagnostics.Save(normalized, "friendship-3", recognitionId);
                    continue;
                }
                var name = recognizer.Recognize(normalized);
                var material = name == null ? null : TrainingGuideMaterialCatalog.Find(name);
                if (TrainingGuideDiagnostics.Enabled)
                    TrainingGuideDiagnostics.Save(normalized, $"material-{index + 1}", recognitionId);
                TrainingGuideDiagnostics.LogIconMatch(name,
                    recognitionId, level, index + 1);
                TrainingGuideDiagnostics.Detail("Training icon recognition {Level}, position {Index}: {Name}", level, index + 1, name ?? "Not recognized");
                if (material != null)
                {
                    identified.Add((rect, material));
                    continue;
                }
                // Unidentified and non-cultivated rewards only record identification results; missing cultivation materials are intercepted by the level integrity check below.
                TrainingGuideDiagnostics.Detail("Scanning of culture icon {Level}, position {Index}: not confirmed as culture material, not included in demand, continue scanning", level, index + 1);
            }
        }
        // Rewards are arranged by level from high to low, but low difficulty does not require displaying all levels of the family.
        var tiersByPosition = identified.OrderBy(x => x.Icon.X).Select(x => x.Material.Tier).ToArray();
        var tiersInOrder = tiersByPosition.SequenceEqual(tiersByPosition.OrderByDescending(tier => tier));
        var family = identified.FirstOrDefault().Material;
        // Skipped icons may contain materials that failed to be recognized, and all levels that will drop for that difficulty must be confirmed.
        var expectedTiers = family == null ? Array.Empty<int>() :
            TrainingGuideDropExpectations.Per20(family.IsWeapon, difficulty)
                .Select((drop, tier) => (drop, tier)).Where(x => x.drop > 0).Select(x => x.tier).ToArray();
        var tiersComplete = tiersByPosition.OrderBy(tier => tier).SequenceEqual(expectedTiers);
        if (family == null ||
            identified.Any(x => x.Material.Family != family.Family || x.Material.IsWeapon != family.IsWeapon) ||
            identified.Select(x => x.Material.Tier).Distinct().Count() != identified.Count ||
            !tiersInOrder ||
            !tiersComplete ||
            (family.Family != entry.Family || family.IsWeapon != entry.IsWeapon))
        {
            TrainingGuideDiagnostics.Save(capture.SrcMat, "capture", recognitionId);
            TrainingGuideDiagnostics.Save(strip, "strip", recognitionId);
            TrainingGuideDiagnostics.AppendOcrIssue(recognitionId,
                $"entrance={level};Difficulty ={difficulty}; Number of icons ={icons.Count};recognized={string.Join("、", identified.Select(x => x.Material.Name))};horizontal level={string.Join(",", tiersByPosition)}; expected level ={string.Join(",", expectedTiers)}；结果=家族不一致/等级缺失或顺序异常/与入口冲突");
            throw new InvalidOperationException($"{level}: Icon recognition has not confirmed the material family or level sequence, stop scanning this portal.");
        }
        // The icon family confirms the entrance before filtering, and the pop-up window is not read for non-target entrances.
        if (_guideCustomTargets != null &&
            !_guideCustomTargets.Keys.Any(m => m.Family == entry.Family && m.IsWeapon == entry.IsWeapon)) return materials;
        foreach (var (icon, expected) in identified)
        {
            capture.ClickTo(band.X + icon.X + icon.Width / 2, band.Y + icon.Y + icon.Height / 2);
            await _runtime.Delay(600, _ct);
            TrainingGuideMaterialReading? reading;
            try
            {
                reading = await new TrainingGuidePopupRecognizer(_runtime, Logger, _ct).ReadStable(expected, entry);
            }
            finally
            {
                if (!_ct.IsCancellationRequested)
                {
                    using (var popup = _runtime.CaptureToRectArea()) popup.ClickTo(popup.Width * .94, popup.Height * .40);
                    await _runtime.Delay(400, _ct);
                }
            }
            if (reading == null)
            {
                throw new InvalidOperationException("The inventory of secret materials failed to be identified and stopped to avoid incorrect retrieval." + TrainingGuideDiagnostics.TroubleshootingHint);
            }
            if (_guideCustomTargets != null)
            {
                var required = _guideCustomTargets.GetValueOrDefault(reading.Material);
                reading = reading with { Required = required, IsTarget = required > 0 };
            }
            materials.Add(reading);
        }
        if (!materials.Any(m => m.IsTarget))
            Logger.LogInformation("Training plan: The materials displayed in the current difficulty level have no training requirements");
        if (materials.Select(m => m.Material.Family).Distinct().Count() != 1)
            throw new InvalidOperationException("The reward materials cannot be classified into the same material family, and planning is stopped.");
        return materials;
    }

    private static string FormatGuideFamily(string family) =>
        family.StartsWith("「", StringComparison.Ordinal) && family.EndsWith("」", StringComparison.Ordinal)
            ? family : $"「{family}」";

    private static string DescribeGuideInventory(TrainingGuideFamilyPlan plan) =>
        string.Join("、", plan.Materials.OrderByDescending(m => m.Material.Tier)
            .Select(m => $"{m.Stock}/{(m.IsTarget ? m.Required.ToString() : "-")}"));

    private void ReportGuidePlan(string level, TrainingGuideFamilyPlan plan, int remaining, bool atEntry = false)
    {
        var materials = string.Join("、", plan.Materials.Select(m =>
            $"{m.Material.Name} {m.Stock}/{(m.IsTarget ? m.Required.ToString() : "-")}"));
        var inventoryLabel = !GuideRewardRecognitionEnabled || plan.HasMissingRewards
            ? "库存快照/目标（预算模式，不代表当前库存）" : "库存/目标";
        Logger.LogInformation("Cultivation materials ({InventoryLabel}) {Level}, difficulty {Difficulty}: {Materials}", inventoryLabel, level, plan.Difficulty, materials);
        var allocation = atEntry ? string.Empty : DescribeGuideResinAllocation(remaining);
        if (atEntry)
            Logger.LogInformation("培养树脂规划 {Level}：当前进度 {Spent}/{Total}体；合成预留 {Reserve}%",
                level, plan.KnownResinSpent, (long)plan.KnownResinSpent + remaining, GuideReservePercent);
        else
            Logger.LogInformation("培养树脂规划 {Level}：当前进度 {Spent}/{Total}体；{Allocation}；合成预留 {Reserve}%",
                level, plan.KnownResinSpent, (long)plan.KnownResinSpent + remaining, allocation, GuideReservePercent);
        var message = $"Training plan · {level}\n" +
            $"Material ({inventoryLabel}): {materials}\n" +
            $"resin progress{plan.KnownResinSpent}/{(long)plan.KnownResinSpent + remaining}Body\n" +
            allocation;
        if (!GuideRewardRecognitionEnabled || plan.HasMissingRewards)
        {
            var reason = _guideRewardResolutionUnsupported ? "The current resolution does not support training reward recognition" : !GuideRewardRecognitionEnabled
                ? "Training reward recognition is not enabled" : "Reward not reliably identified";
            message = $"{reason}, this material is obtained according to the initial estimated physical strength \n" +
                $"resin progress{plan.KnownResinSpent}/{(long)plan.KnownResinSpent + remaining}Body\n" +
                allocation;
        }
        if (remaining == 0)
        {
            var family = FormatGuideFamily(plan.Materials[0].Material.Family);
            message = plan.KnownResinSpent > 0 && (!GuideRewardRecognitionEnabled || plan.HasMissingRewards)
                ? $"Training plan: {family} has been brushed according to the budget {plan.KnownResinSpent}, please manually verify the inventory"
                : $"Training plan:{family}已满足需求（含可合成），库存/目标（高→低）：{DescribeGuideInventory(plan)}";
        }
        UIDispatcherHelper.BeginInvoke(() => Toast.Information(message.TrimEnd()));
    }

    /// <summary>Choose the consumption for this round based on the remaining demand and available inventory: 60 is concentrated resin, 40/20 is pure resin; 0 means there is no available combination. </summary>
    /// <param name="remaining">Estimated resin remaining in the current material. </param>
    /// <param name="condensed">The number of available concentrated resins. </param>
    /// <param name="original">Usable Original Resin Points. </param>
    /// <param name="allow40">Whether the original resin level setting allows 40 points. </param>
    /// <returns>The number of resin points consumed this round. </returns>
    private static int SelectGuideResinAmount(int remaining, int condensed, int original, bool allow40 = true) =>
        remaining <= 0 ? 0 : condensed > 0 && (remaining >= 60 || original < 20) ? 60 :
        allow40 && original >= 40 && remaining >= 40 ? 40 : original >= 20 ? 20 : 0;

    /// <summary>Describe the resin combination expected to be used to complete the remaining requirements, used for logs and notifications. </summary>
    /// <param name="remaining">Estimated resin remaining in the current material. </param>
    /// <returns>User-oriented combination instructions. </returns>
    private string DescribeGuideResinAllocation(int remaining)
    {
        if (remaining <= 0) return "The current material plan has been implemented";
        var usage = _taskParam.ResinUsage;
        if (usage.Mode == ResinUsageMode.PerType)
        {
            // Separately designated: Allocate the remaining times of each type according to a fixed order of use; Condensed, Moment, and Fragile are calculated at 60 units each time
            var counts = _selector.RemainingCounts;
            if (counts.Original > 0 && usage.OriginalTier == OriginalResinTier.Default)
                return "指定额度包含未指定档位的原粹树脂，20/40体用量待领奖确认";
            var originalPerClaim = usage.OriginalTier == OriginalResinTier.Only20 ? 20 : 40;
            var allowances = ResinKinds.InOrder.Select(kind => new TrainingGuideResinAllowance(
                ResinUsageText.DisplayName(kind), kind == ResinKind.Original ? originalPerClaim : 60,
                Math.Max(0, counts[kind]))).ToArray();
            var plan = TrainingGuideResinPlanner.Allocate(new[] { remaining }, allowances);
            return "Estimated according to the specified amount:" + string.Join("、", plan.Uses) +
                (plan.UncoveredResin > 0 ? $";The quota is still short of {plan.UncoveredResin}" : "");
        }
        if (_guideResinStatus == null) return "Read the resin inventory when the number of combinations is waiting to be claimed.";
        // Brushing until exhausted or specified times: only the allowed concentrated and original resin will be counted
        var condensed = usage.Allowed.Condensed ? _guideResinStatus.CondensedResinCount : 0;
        var original = usage.Allowed.Original ? _guideResinStatus.OriginalResinCount : 0;
        var allow40 = usage.OriginalTier != OriginalResinTier.Only20;
        var shortage = remaining;
        var usesByAmount = new Dictionary<int, int> { [60] = 0, [40] = 0, [20] = 0 };
        while (shortage > 0)
        {
            var amount = SelectGuideResinAmount(shortage, condensed, original, allow40);
            if (amount == 0) break;
            usesByAmount[amount]++;
            if (amount == 60) condensed--; else original -= amount;
            shortage -= amount;
        }
        var uses = string.Join("、", new[] { 60, 40, 20 }.Where(n => usesByAmount[n] > 0)
            .Select(n => $"{n}body{usesByAmount[n]}Second-rate"));
        return (uses.Length == 0 ? "No resin available yet" : "expected" + uses) +
            (shortage > 0 ? $";Resin still lacks {shortage}body" : shortage < 0 ? $"(Estimated to exceed {-shortage}body)" : "");
    }

    /// <summary>
    /// When the brush reaches exhaustion or the specified number of times, select the resin and original grades among the candidates according to the remaining requirements of the training plan and collect them; when they are designated separately, the main process will collect them according to the settings.
    /// When the concentrated and original resins are not available, the allowed transient and fragile resins are used in a fixed order.
    /// </summary>
    /// <param name="candidates">The selector is given the current round of candidates by setting. </param>
    /// <param name="status">The resin inventory in the top column before receiving the prize will not be modified. </param>
    /// <returns>The resin used and the actual points of originality are returned when successfully claimed; if there is no available combination or null is returned if the claim fails. </returns>
    private async Task<(ResinKind Kind, int OriginalSpent)?> UseTrainingGuideResin(IReadOnlyList<ResinKind> candidates,
        ResinStatus status)
    {
        var remaining = _guideActivePlan == null ? null : RemainingGuideResin(_guideActivePlan);
        if (remaining == null || remaining <= 0)
            throw new InvalidOperationException("The remaining requirements of the cultivation plan are invalid. Stop collecting to avoid erroneous consumption of resin.");

        // 1. Select consumption for this round based on remaining demand
        _guideResinStatus = new ResinStatus
        {
            CondensedResinCount = status.CondensedResinCount,
            OriginalResinCount = status.OriginalResinCount
        };
        var condensed = candidates.Contains(ResinKind.Condensed) ? status.CondensedResinCount : 0;
        var original = candidates.Contains(ResinKind.Original) ? status.OriginalResinCount : 0;
        var amount = SelectGuideResinAmount(remaining.Value, condensed, original,
            _taskParam.ResinUsage.OriginalTier != OriginalResinTier.Only20);
        ResinKind kind;
        if (amount == 60) kind = ResinKind.Condensed;
        else if (amount > 0) kind = ResinKind.Original;
        else
        {
            var fallback = candidates.Where(k => k is ResinKind.Transient or ResinKind.Fragile)
                .Cast<ResinKind?>().FirstOrDefault();
            if (fallback == null) return null;
            kind = fallback.Value;
            amount = 60;
        }
        Logger.LogInformation("Culture resin combination: {Allocation}", DescribeGuideResinAllocation(remaining.Value));
        Logger.LogInformation("Training plan: It is estimated that there are {Remaining}bodies left, and {Amount}bodies{Resin} will be selected in this round.",
            remaining, amount, ResinUsageText.DisplayName(kind));

        // 2. Non-original resin can be obtained directly, and each time is worth 60 pieces.
        if (kind != ResinKind.Original)
        {
            using var capture = _runtime.CaptureToRectArea();
            var (used, _) = ResinRewardPrompt.PressUseResin(_runtime, capture, kind, Logger, "training plan", _ct,
                _taskParam.GameCultureInfo);
            if (!used) return null;
            _guideRoundResin = 60;
            if (kind == ResinKind.Condensed) _guideResinStatus.CondensedResinCount--;
            return (kind, 0);
        }

        // 3. First switch the original resin to the target gear
        if (!ResinRewardPrompt.SwitchOriginalTier(_runtime, amount, Logger, "training plan", _ct)) return null;
        await _runtime.Delay(400, _ct);
        // Take a screenshot again after switching files, and only verify the row of the original resin. You cannot use the old screenshot or the default 20-body accounting.
        using var screen = _runtime.CaptureToRectArea();
        var texts = screen.FindMulti(RecognitionObject.Ocr(screen.Width * .25, screen.Height * .2, screen.Width * .5, screen.Height * .6));
        try
        {
            var cost = ReadGuideOriginalCost(texts);
            if (cost != amount)
            {
                Logger.LogWarning("Cultivation plan: Unconfirmed that the original resin has been switched to {Amount} body, and collection has been stopped; identification consumption: {Cost}",
                    amount, cost?.ToString() ?? "Not confirmed");
                return null;
            }
            var (success, spent) = ResinRewardPrompt.PressUseResin(_runtime, texts, ResinKind.Original, Logger, "training plan", _ct,
                _taskParam.GameCultureInfo);
            if (!success) return null;
            _guideRoundResin = amount;
            _guideResinStatus.OriginalResinCount -= amount;
            return (ResinKind.Original, spent);
        }
        finally { foreach (var text in texts) text.Dispose(); }
    }

    /// <summary>Read the unique consumption level displayed in the original resin row in the prize-receiving pop-up window. </summary>
    /// <param name="regions">Pop-up OCR results. </param>
    /// <returns>20 or 40; returns null if no original resin row is found or if both levels appear simultaneously. </returns>
    private int? ReadGuideOriginalCost(IReadOnlyList<Region> regions)
    {
        var pattern = ResinRewardPrompt.ResolveResinNamePattern(ResinKind.Original, GameTextService.Instance,
            _taskParam.GameCultureInfo);
        var name = regions.FirstOrDefault(r => Regex.IsMatch(r.Text, pattern));
        if (name == null) return null;
        // The same as the click to receive the award, the text is spliced ​​according to the same line, and it is compatible with the case where OCR separates the name and consumption amount.
        var line = string.Concat(regions.Where(r => ResinRewardPrompt.IsHeightOverlap(r, name))
            .OrderBy(r => r.X).Select(r => r.Text));
        var amounts = Regex.Matches(line, @"(?<!\d)(20|40)(?!\d)").Select(m => int.Parse(m.Value)).Distinct().ToArray();
        return amounts.Length == 1 ? amounts[0] : null;
    }

    private int? RemainingGuideResin(TrainingGuideFamilyPlan plan)
    {
        // The original budget is fixed when you first enter the pre-reading, and you cannot use the changed inventory to calculate backwards after missing rewards.
        var budgetRemaining = plan.RemainingInitialResin(GuideReservePercent);
        return !GuideRewardRecognitionEnabled || plan.HasMissingRewards
            ? budgetRemaining : plan.RemainingResin(GuideReservePercent);
    }

    private bool UpdateGuideAfterReward(bool resinExhausted)
    {
        if (!_guidePlanning || _guideActivePlan == null) return false;
        _guideRounds++;
        var useRewards = GuideRewardRecognitionEnabled;
        if (_guideRoundResin <= 0)
            throw new InvalidOperationException("Training plan: The resin consumption of this round has not been confirmed, the budget cannot be reliably deducted, and the task has been stopped.");
        if (!useRewards || _guideActivePlan.HasMissingRewards)
        {
            // The budget mode deducts the budget based on actual consumption, and rewards are summarized by the main process.
            _guideActivePlan.RecordResinSpent(_guideRoundResin);
        }
        else if (!_guideActivePlan.ApplyRewards(_guideRoundRewards, _guideRoundResin))
        {
            if (!_taskParam.TrainingGuideRewardFailureBudgetEnabled)
                throw new InvalidOperationException("Training plan: Reward identification failed, fixed budget was not enabled, and the task was ended.");
            _guideActivePlan.MarkRewardsMissing();
            Logger.LogError("Training plan: This round of rewards has not been reliably identified, and {Family} will be withdrawn conservatively according to the budget in the future.", FormatGuideFamily(_guideActivePlan.Materials[0].Material.Family));
        }
        var remaining = RemainingGuideResin(_guideActivePlan);
        if (remaining == null)
            throw new InvalidOperationException("Cultivation plan: The remaining resin budget cannot be confirmed, and the task is stopped.");
        if (!useRewards || _guideActivePlan.HasMissingRewards)
            Logger.LogInformation("Training plan: Executed according to the initial budget, this round consumes {Spent}body, and the remaining amount is estimated to be {Remaining}body", _guideRoundResin, remaining);
        if (remaining == 0 && _guideLevelKey != null) _guideProcessedLevels.Add(_guideLevelKey);
        ReportGuidePlan(_guideLevelKey ?? "Current level", _guideActivePlan, remaining.Value);
        if (remaining == 0)
        {
            if (!useRewards || _guideActivePlan.HasMissingRewards)
                Logger.LogWarning("Training plan: {Family} has been brushed according to the budget {Spent}, please manually verify the inventory", FormatGuideFamily(_guideActivePlan.Materials[0].Material.Family), _guideActivePlan.KnownResinSpent);
            else
                Logger.LogInformation("培养计划：{Family}已满足需求（含可合成），库存/目标（高→低）：{Inventory}", FormatGuideFamily(_guideActivePlan.Materials[0].Material.Family), DescribeGuideInventory(_guideActivePlan));
        }
        var limitReached = _guideRounds >= _taskParam.DomainRoundNum;
        var change = remaining == 0;
        _guideNextAction = resinExhausted || limitReached ? GuideNextAction.Stop :
            remaining == 0 ? GuideNextAction.AdvancePlan : GuideNextAction.Continue;
        return change || limitReached;
    }
}
