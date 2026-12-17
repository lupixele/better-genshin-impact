// Ported from QuestVoice 1fc59d9c; retains Genshin Impact business algorithm, see QuestVoiceSessionFactory for host adaptation.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Text;

namespace BetterGenshinImpact.GameTask.QuestVoice.Core.Continuous;

/// <summary>ContinuousVoiceIdentityKind: Genshin Impact’s automatic dubbing business type. </summary>
public enum ContinuousVoiceIdentityKind { Canonical, UnknownSpeaker, FixedVoice }

/// <summary>Speaker identity fields remain separate, independent of the selected audio voice.
/// Identity equality follows routing's Trim/FormC/OrdinalIgnoreCase rules; dialogue text is not part of this type.</summary>
public sealed record ContinuousVoiceIdentity
{
    /// <summary>Kind: Configuration, identity or status value of the current business object. </summary>
    public ContinuousVoiceIdentityKind Kind { get; }
    /// <summary>CanonicalId: The configuration, identity, or status value of the current business object. </summary>
    public string? CanonicalId { get; }
    /// <summary>Only use names accepted by OCR. </summary>
    public string? AcceptedName { get; }

    /// <summary>Establish the business dependencies and initial state of ContinuousVoiceIdentity. </summary>
    public ContinuousVoiceIdentity(ContinuousVoiceIdentityKind kind, string? canonicalId = null, string? acceptedName = null)
    {
        Kind = kind;
        CanonicalId = Normalize(canonicalId);
        AcceptedName = Normalize(acceptedName);
    }

    /// <summary>Equals: Execute the corresponding verification or calculation steps in ContinuousVoiceIdentity. </summary>
    public bool Equals(ContinuousVoiceIdentity? other) => other is not null && Kind == other.Kind
        && StringComparer.OrdinalIgnoreCase.Equals(CanonicalId, other.CanonicalId)
        && StringComparer.OrdinalIgnoreCase.Equals(AcceptedName, other.AcceptedName);

    /// <summary>GetHashCode: Execute the corresponding verification or calculation steps in ContinuousVoiceIdentity. </summary>
    public override int GetHashCode() => HashCode.Combine(Kind,
        CanonicalId is null ? 0 : StringComparer.OrdinalIgnoreCase.GetHashCode(CanonicalId),
        AcceptedName is null ? 0 : StringComparer.OrdinalIgnoreCase.GetHashCode(AcceptedName));

    /// <summary>Perform normalization and edge margin processing without making fuzzy role guessing. </summary>
    private static string? Normalize(string? value) => value?.Trim().Normalize(NormalizationForm.FormC);
}
