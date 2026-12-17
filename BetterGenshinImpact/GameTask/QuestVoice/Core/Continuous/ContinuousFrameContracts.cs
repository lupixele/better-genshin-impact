// Ported from QuestVoice 1fc59d9c; retains Genshin Impact business algorithm, see QuestVoiceSessionFactory for host adaptation.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Security.Cryptography;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Ocr;

namespace BetterGenshinImpact.GameTask.QuestVoice.Core.Continuous;

/// <summary>Owns a copy. Neither the caller's buffer nor a reopened source file is used downstream.</summary>
public sealed class ContinuousFrameSnapshot
{
    /// A copy of the encoded image owned by the <summary> instance. </summary>
    private readonly byte[] _bytes;
    /// <summary>Sequence: The configuration, identity, or status value of the current business object. </summary>
    public long Sequence { get; }
    /// <summary>ObservedAt: The configuration, identity, or status value of the current business object. </summary>
    public TimeSpan ObservedAt { get; }
    /// <summary>Sha256: The configuration, identity, or status value of the current business object. </summary>
    public string Sha256 { get; }
    /// <summary>The host positively identifies the main interface in the same frame and excludes the dialogue UI; multi-frame confirmation of the access control is still required. </summary>
    public bool DialogueExitConfirmed { get; }
    /// <summary>The frame data has been copied during construction; it is provided in a read-only view and is no longer cloned in full when reading. </summary>
    public ReadOnlyMemory<byte> Bytes => _bytes;
    /// <summary>Establish the business dependencies and initial state of ContinuousFrameSnapshot. </summary>
    public ContinuousFrameSnapshot(long sequence, TimeSpan observedAt, ReadOnlyMemory<byte> bytes, bool dialogueExitConfirmed = false)
    {
        if (sequence < 0) throw new ArgumentOutOfRangeException(nameof(sequence));
        if (observedAt < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(observedAt));
        if (bytes.Length is <= 0 or > 100_000_000)
            throw new ArgumentException("Frame must contain 1..100000000 encoded bytes.", nameof(bytes));
        Sequence = sequence; ObservedAt = observedAt; _bytes = bytes.ToArray(); DialogueExitConfirmed = dialogueExitConfirmed;
        Sha256 = Convert.ToHexString(SHA256.HashData(_bytes)).ToLowerInvariant();
    }
}

/// <summary>Per-ROI grid ink counts; comparison uses occupied ink, not full-screen empty pixels.</summary>
public sealed class ContinuousFrameSignature(string identity, IEnumerable<IEnumerable<int>> regions)
{
    /// <summary>Identity: The configuration, identity, or status value of the current business object. </summary>
    public string Identity { get; } = identity;
    /// <summary>Regions: Configuration, identity, or status value of the current business object. </summary>
    public IReadOnlyList<IReadOnlyList<int>> Regions { get; } = Array.AsReadOnly(regions
        .Select(region => (IReadOnlyList<int>)Array.AsReadOnly(region.ToArray())).ToArray());
}

/// <summary>ContinuousFrameInspection: Genshin Impact’s automatic dubbing business type. </summary>
public sealed record ContinuousFrameInspection(ImageSourceSnapshot Source, SceneSelection Selection,
    ContinuousFrameSignature? Signature);
/// <summary>ContinuousFrameEventKind: Genshin Impact’s automatic dubbing business type. </summary>
public enum ContinuousFrameEventKind
{
    Started, Observed, Invalidated, LeftDialogue, OcrQueued, OcrStarted, OcrCompleted,
    CandidateAccepted, Discarded, Failed, Completing, Completed, Stopping
}
/// <summary>Elapsed is this session's monotonic time. Frame time is caller-observed input time.</summary>
public sealed record ContinuousFrameEvent(long Sequence, TimeSpan Elapsed, ContinuousFrameEventKind Kind,
    long Revision, long Epoch, long? SourceSequence, TimeSpan? ObservedAt, string? ImageSha256,
    string? Detail = null, ContinuousFrameInspection? Inspection = null, ImageOcrResult? Ocr = null, long SemanticGeneration = 0);
/// <summary>ContinuousFrameState: Genshin Impact’s automatic dubbing business type. </summary>
public sealed record ContinuousFrameState(long Revision, long Epoch, bool Stable, bool Completed, bool Stopped, long SemanticGeneration = 0);
/// <summary>IContinuousFrameInspector: Genshin Impact’s automatic dubbing business type. </summary>
public interface IContinuousFrameInspector
{
    /// <summary>Read the scene and measure the ink in the dialogue area. </summary>
    Task<ContinuousFrameInspection> InspectAsync(ContinuousFrameSnapshot frame, CancellationToken cancellationToken);
}
/// <summary>IContinuousFrameRecognizer: Genshin Impact’s automatic dubbing business type. </summary>
public interface IContinuousFrameRecognizer
{
    /// <summary>Perform recognition under unchecked and configured constraints. </summary>
    Task<ImageOcrResult> RecognizeAsync(ContinuousFrameSnapshot frame, ContinuousFrameInspection inspection,
        CancellationToken cancellationToken);
}
