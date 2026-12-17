// Ported from QuestVoice 1fc59d9c; retains Genshin Impact business algorithm, see QuestVoiceSessionFactory for host adaptation.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Configuration;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Continuous;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Ocr;
namespace BetterGenshinImpact.GameTask.QuestVoice.Features.Continuous;
/// <summary>FrameGateDecision: Genshin Impact’s automatic dubbing business type. </summary>
public sealed record FrameGateDecision(bool Invalidate, bool Leave, bool Recognize, string Reason);
/// <summary>DialogueFrameGate: Genshin Impact’s automatic dubbing business type. </summary>
public sealed class DialogueFrameGate
{
    /// <summary>The configuration snapshot used by the current instance. </summary>
    private readonly ContinuousSettings _settings;
    /// <summary>Anchored ink signature for stability comparison. </summary>
    private ContinuousFrameSignature? _anchor;
    /// <summary>The most recently accepted monotonic frame number. </summary>
    private long _lastSequence = -1;
    /// <summary>Save the current round status or configuration corresponding to _lastAt, _anchorAt, _absentAt, _lastOcrAt and not reuse across sessions. </summary>
    private TimeSpan? _lastAt, _anchorAt, _absentAt, _lastOcrAt;
    /// <summary>The number of frames in which the current anchor signature appears continuously. </summary>
    private int _frames;
    /// <summary> Marks whether the leaving dialogue notification has been issued this round. </summary>
    private bool _left;
    /// <summary>The continuous starting point and frame number of positive evidence on the main interface; missing dialogue is not regarded as exit evidence. </summary>
    private TimeSpan? _exitAt;
    /// <summary>The number of times the main interface has been observed continuously with no dialogue selected. </summary>
    private int _exitFrames;
    /// <summary>Bounded grace for persistent uncertainty scenarios, with clear distinction between timeout reasons and trusted exits. </summary>
    private const int UncertainSceneTimeoutMilliseconds = 30_000;
    /// <summary>Stable: The configuration, identity, or status value of the current business object. </summary>
    public bool Stable { get; private set; }
    /// <summary>Establish the business dependencies and initial state of DialogueFrameGate. </summary>
    public DialogueFrameGate(ContinuousSettings settings) { ContinuousSettingsLoader.Validate(settings); _settings = settings; }
    /// <summary> Judge changing, stabilizing, reviewing and leaving dialogue for monotonic arriving frames. </summary>
    public FrameGateDecision Observe(ContinuousFrameSnapshot frame, ContinuousFrameInspection inspection)
    {
        if (frame.Sequence <= _lastSequence || frame.ObservedAt <= _lastAt)
            throw new ArgumentException("Frame sequence and nonnegative observation times must strictly increase.");
        var gap = _lastAt is { } last && (frame.ObservedAt - last).TotalMilliseconds > _settings.MaximumObservationGapMilliseconds;
        _lastSequence = frame.Sequence; _lastAt = frame.ObservedAt;
        if (gap) { Reset(); _absentAt = null; }
        if (inspection.Selection.Decision.Kind != SceneDecisionKind.Selected || inspection.Signature is null)
        {
            var invalidate = _anchor is not null || gap;
            ResetStability(); _absentAt ??= frame.ObservedAt;
            if (frame.DialogueExitConfirmed)
            { _exitAt ??= frame.ObservedAt; _exitFrames++; }
            else { _exitAt = null; _exitFrames = 0; }
            var confirmed = frame.DialogueExitConfirmed && _exitFrames >= _settings.MinimumStableFrames
                && (frame.ObservedAt - _exitAt!.Value).TotalMilliseconds >= _settings.LeaveDialogueMilliseconds;
            var expired = (frame.ObservedAt - _absentAt.Value).TotalMilliseconds >= UncertainSceneTimeoutMilliseconds;
            var leave = !_left && (confirmed || expired);
            if (leave) _left = true;
            return new(invalidate || leave, leave, false, leave ? confirmed ? "ConfirmedMainUiExit" : "UncertainSceneTimeout"
                : gap ? "ObservationGap" : "NoSelectedDialogue");
        }
        _absentAt = null; _left = false; _exitAt = null; _exitFrames = 0;
        var changed = _anchor is null || _anchor.Identity != inspection.Signature.Identity
            || Difference(_anchor, inspection.Signature) > _settings.SignatureDifferenceThreshold;
        if (changed)
        {
            _anchor = inspection.Signature; _anchorAt = frame.ObservedAt; _frames = 1; _lastOcrAt = null; Stable = false;
        }
        else _frames++;
        Stable = _frames >= _settings.MinimumStableFrames && (frame.ObservedAt - _anchorAt!.Value).TotalMilliseconds >= _settings.StableMilliseconds;
        var recognize = Stable && (_lastOcrAt is null || (frame.ObservedAt - _lastOcrAt.Value).TotalMilliseconds >= _settings.RecheckMilliseconds);
        if (recognize) _lastOcrAt = frame.ObservedAt;
        return new(changed || gap, false, recognize, gap ? "ObservationGap" : changed ? "VisualChange" : recognize ? "StableOrRecheck" : "StabilizingOrUnchanged");
    }
    /// <summary>Reset visual anchor point and stable state. </summary>
    public void Reset() { ResetStability(); _exitAt = null; _exitFrames = 0; }
    /// <summary>When not selected, only the text stability is reset, and the continuous credible exit evidence is maintained solely by Observe. </summary>
    private void ResetStability() { _anchor = null; _anchorAt = null; _frames = 0; _lastOcrAt = null; Stable = false; }
    /// <summary>Calculate signature difference based on actual ink usage. </summary>
    public static double Difference(ContinuousFrameSignature first, ContinuousFrameSignature second)
    {
        if (first.Identity != second.Identity || first.Regions.Count != second.Regions.Count) return 1;
        var maximum = 0d;
        for (var roi = 0; roi < first.Regions.Count; roi++)
        {
            var a = first.Regions[roi]; var b = second.Regions[roi];
            if (a.Count != b.Count) return 1;
            long changed = 0, ink = 0;
            for (var i = 0; i < a.Count; i++) { changed += Math.Abs((long)a[i] - b[i]); ink += Math.Max(a[i], b[i]); }
            maximum = Math.Max(maximum, ink == 0 ? 0 : (double)changed / ink);
        }
        return maximum;
    }
}
