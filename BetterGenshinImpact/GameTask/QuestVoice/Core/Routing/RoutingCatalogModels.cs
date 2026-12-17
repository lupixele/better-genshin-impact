// Ported from QuestVoice 1fc59d9c; retains Genshin Impact business algorithm, see QuestVoiceSessionFactory for host adaptation.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
namespace BetterGenshinImpact.GameTask.QuestVoice.Core.Routing;

/// <summary>MissingVoicePolicy: Genshin Impact’s automatic dubbing business type. </summary>
public enum MissingVoicePolicy { Fallback, Fail }

/// <summary>RoutingCatalog: Genshin Impact automatic dubbing business type. </summary>
public sealed class RoutingCatalog(int version, string game, string? protagonistId,
    IEnumerable<string> playerNames, string? narratorVoiceId, string? fallbackVoiceId,
    MissingVoicePolicy missingVoicePolicy, IEnumerable<SpeakerDefinition> speakers, IEnumerable<RoutingVoice> voices)
{
    /// <summary>Save the current round status or configuration corresponding to ConfiguredVoiceId and do not reuse it across sessions. </summary>
    public const string ConfiguredVoiceId = "configured";
    /// <summary>Version: The configuration, identity, or status value of the current business object. </summary>
    public int Version { get; } = version;
    /// <summary>Game: The configuration, identity, or status value of the current business object. </summary>
    public string Game { get; } = game;
    /// <summary>ProtagonistId: The configuration, identity or status value of the current business object. </summary>
    public string? ProtagonistId { get; } = protagonistId;
    /// <summary>PlayerNames: Configuration, identity, or status value of the current business object. </summary>
    public IReadOnlyList<string> PlayerNames { get; } = Array.AsReadOnly(playerNames.ToArray());
    /// <summary>NarratorVoiceId: The configuration, identity or status value of the current business object. </summary>
    public string? NarratorVoiceId { get; } = narratorVoiceId;
    /// <summary>FallbackVoiceId: The configuration, identity or status value of the current business object. </summary>
    public string? FallbackVoiceId { get; } = fallbackVoiceId;
    /// <summary>MissingVoicePolicy: Configuration, identity or status value of the current business object. </summary>
    public MissingVoicePolicy MissingVoicePolicy { get; } = missingVoicePolicy;
    /// <summary>Speakers: Configuration, identity, or status value of the current business object. </summary>
    public IReadOnlyList<SpeakerDefinition> Speakers { get; } = Array.AsReadOnly(speakers.ToArray());
    /// <summary>Voices: Configuration, identity or status value of the current business object. </summary>
    public IReadOnlyList<RoutingVoice> Voices { get; } = Array.AsReadOnly(voices.ToArray());
}

/// <summary>SpeakerDefinition: Genshin Impact’s automatic dubbing business type. </summary>
public sealed class SpeakerDefinition(string id, IEnumerable<string> names, IEnumerable<string> aliases,
    IEnumerable<string> corrections, string? voiceId)
{
    /// <summary>Id: Configuration, identity or status value of the current business object. </summary>
    public string Id { get; } = id;
    /// <summary>Names: Configuration, identity, or status value of the current business object. </summary>
    public IReadOnlyList<string> Names { get; } = Array.AsReadOnly(names.ToArray());
    /// <summary>Aliases: The configuration, identity, or status value of the current business object. </summary>
    public IReadOnlyList<string> Aliases { get; } = Array.AsReadOnly(aliases.ToArray());
    /// <summary>Corrections: Configuration, identity, or status value of the current business object. </summary>
    public IReadOnlyList<string> Corrections { get; } = Array.AsReadOnly(corrections.ToArray());
    /// <summary>VoiceId: Configuration, identity or status value of the current business object. </summary>
    public string? VoiceId { get; } = voiceId;
}

/// <summary>RoutingVoice: Genshin Impact’s automatic dubbing business type. </summary>
public sealed record RoutingVoice(string Id, string Name, string GptWeightsPath, string SovitsWeightsPath,
    string ReferenceAudioPath, string PromptText, string? RequestedEmotion = null, string? ReferenceEmotion = null,
    string ProviderId = "gpt-sovits", string? InstanceId = null, string? ProviderVoiceId = null);

/// <summary>RoutingCatalogSnapshot: Genshin Impact’s automatic dubbing business type. </summary>
public sealed record RoutingCatalogSnapshot(RoutingCatalog Catalog, string CatalogSha256, string CatalogPath);
