// Ported from QuestVoice 1fc59d9c; retains Genshin Impact business algorithm, see QuestVoiceSessionFactory for host adaptation.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;

namespace BetterGenshinImpact.GameTask.QuestVoice.Core.Continuous;

/// <summary>ContinuousVoiceEventKind: Genshin Impact’s automatic dubbing business type. </summary>
public enum ContinuousVoiceEventKind
{
    Started, Invalidated, CandidateOffered, RoutingStarted, Routed, Duplicate,
    SynthesisStarted, SynthesisDraining, SynthesisCompleted, Saving, AudioReady,
    Discarded, PlaybackStarted, StopRequested, PlaybackStopFailed, PlaybackCompleted, CandidateFailed,
    LeftDialogue, Completing, Stopping, Completed
}

/// <summary>Elapsed is monotonic session time; StopRequested never implies playback exited.</summary>
public sealed record ContinuousVoiceEvent(long Sequence, TimeSpan Elapsed, ContinuousVoiceEventKind Kind,
    long Revision, long Epoch, long? SourceSequence, ContinuousVoiceWork? Work = null,
    string? Detail = null, VoiceErrorCode? Error = null, bool PlaybackSucceeded = false, bool BackendUnknown = false);
