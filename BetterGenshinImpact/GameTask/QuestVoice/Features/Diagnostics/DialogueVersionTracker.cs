using System;

namespace BetterGenshinImpact.GameTask.QuestVoice.Features.Diagnostics;

/// <summary>
/// Track the monotonous progression of dialogue cycles (epochs), visual revisions (revisions), and vocal generations (semanticGeneration).
/// Page status projection and floating summary share this expiration judgment and are not implemented separately. Not thread-safe, locked by the caller.
/// </summary>
public sealed class DialogueVersionTracker
{
    /// <summary>Current dialogue cycle. </summary>
    public long Epoch { get; private set; }
    /// <summary>Current visual version. </summary>
    public long Revision { get; private set; }
    /// <summary>Current voice generation; only advanced when entering a new identity. </summary>
    public long SemanticGeneration { get; private set; }

    /// <summary>The event is older than the currently advanced cycle and visual version. </summary>
    public bool IsStale(long epoch, long revision) => epoch < Epoch || epoch == Epoch && revision < Revision;

    /// <summary>
    /// Advance cycles and visual versions; return false for expired events.
    /// When the period changes or the voice generation increases, <paramref name="newIdentity"/> is true, and the caller clears the candidate tags of the previous identity accordingly.
    /// </summary>
    public bool TryAdvance(long epoch, long revision, long semanticGeneration, out bool newIdentity)
    {
        newIdentity = false;
        if (IsStale(epoch, revision)) return false;
        newIdentity = epoch != Epoch || semanticGeneration > SemanticGeneration;
        if (newIdentity) SemanticGeneration = semanticGeneration;
        Epoch = epoch;
        Revision = revision;
        return true;
    }

    /// <summary>Advance the cycle when leaving dialogue; the visual version may be unknown, and the voice generation will only increase rather than decrease. </summary>
    public bool TryLeave(long epoch, long? revision, long semanticGeneration)
    {
        if (epoch < Epoch) return false;
        Epoch = epoch;
        if (revision is { } visualRevision) Revision = visualRevision;
        SemanticGeneration = Math.Max(SemanticGeneration, semanticGeneration);
        return true;
    }

    /// <summary>New sessions start from zero. </summary>
    public void Reset()
    {
        Epoch = 0;
        Revision = 0;
        SemanticGeneration = 0;
    }
}
