// Ported from QuestVoice 1fc59d9c; retains Genshin Impact business algorithm, see QuestVoiceSessionFactory for host adaptation.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Routing;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;

namespace BetterGenshinImpact.GameTask.QuestVoice.Core.Continuous;

/// <summary>ContinuousDialogueCandidate: Genshin Impact’s automatic dubbing business type. </summary>
public sealed record ContinuousDialogueCandidate(long Revision, long Epoch, long SourceSequence,
    TimeSpan ObservedAt, string ImageSha256, string LayoutId, string? AcceptedName,
    SpeakerNameStatus NameStatus, string Dialogue, long? SemanticGeneration = null, long DialogueOccurrence = 0)
{
    /// <summary> Semantic generations for voice ownership; old direct calls for Revision compatibility. </summary>
    public long Generation => SemanticGeneration ?? Revision;
}

/// <summary>ContinuousVoiceWork: Genshin Impact’s automatic dubbing business type. </summary>
public sealed record ContinuousVoiceWork(ContinuousDialogueCandidate Candidate, ContinuousVoiceIdentity? Identity = null,
    VoiceRoutingResult? Routing = null, string? ArtifactPath = null);

/// <summary>ContinuousVoiceSnapshot: Genshin Impact’s automatic dubbing business type. </summary>
public sealed record ContinuousVoiceSnapshot(bool Started, bool Accepting, bool Stopping, bool Completed,
    long Revision, long Epoch, ContinuousVoiceWork? Pending, ContinuousVoiceWork? Synthesizing,
    ContinuousVoiceWork? Ready, ContinuousVoiceWork? Playing, bool BackendUnknown,
    VoiceErrorCode? Error, string? ErrorDetail, int ObservationCount);

/// <summary>A single-use session. Cancellation of a wait does not abandon owned work.</summary>
public interface IContinuousVoiceSession : IAsyncDisposable
{
    /// <summary>Read the current immutable state snapshot. </summary>
    ContinuousVoiceSnapshot Snapshot { get; }
    /// <summary>Ordered synchronous notifications. Reentrant notifications queue behind the current
    /// notification. Handlers may call lifecycle methods and asynchronously await their returned tasks.</summary>
    event Action<ContinuousVoiceEvent>? Event;
    /// <summary>Starts the single-use session at Revision=0, Epoch=0. The token cancels this start only.</summary>
    Task StartAsync(CancellationToken cancellationToken = default);
    /// <summary>Requires a greater semantic generation. Discards only unplayed work; current playback continues.</summary>
    void Invalidate(long revision);
    /// <summary>Accepts at most one candidate per current semantic generation and epoch; stale/repeated offers are discarded.</summary>
    void Offer(ContinuousDialogueCandidate candidate);
    /// <summary>Only read and parse the name and actual voice route, no HTTP is sent; the caller has the ability to wait and review the frame version after returning.
    /// When true is returned, the current semantics already owns the same sentence, and the candidate still retains the originally accepted image source. </summary>
    Task<bool> MatchesCurrentDialogueAsync(ContinuousDialogueCandidate candidate, CancellationToken cancellationToken = default);
    /// <summary>Increments Epoch, invalidates work, stops playback and waits for its actual exit.
    /// Issued synthesis drains in the background and remains owned until Complete/Stop/Dispose.</summary>
    Task LeaveDialogueAsync(long revision);
    /// <summary>Hold before inspecting new visual evidence; release after revision decisions.</summary>
    IDisposable BeginObservation();
    /// <summary>Closes input, drains the latest valid candidate, and waits for natural playback end.</summary>
    Task CompleteAsync(CancellationToken cancellationToken = default);
    /// <summary>Closes input, requests immediate playback stop, and drains both pumps. The token
    /// cancels only the caller's wait; Dispose still waits for actual completion.</summary>
    Task StopAsync(CancellationToken cancellationToken = default);
}
