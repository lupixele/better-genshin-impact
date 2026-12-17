// Ported from QuestVoice 1fc59d9c; retains Genshin Impact business algorithm, see QuestVoiceSessionFactory for host adaptation.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Routing;

namespace BetterGenshinImpact.GameTask.QuestVoice.Features.Routing;

/// <summary>RoutingCatalogValidation: Genshin Impact automatic dubbing business type. </summary>
internal static class RoutingCatalogValidation
{
    /// <summary>Perform normalization and edge margin processing without making fuzzy role guessing. </summary>
    public static string Normalize(string value, string field)
    {
        try { return value.Trim().Normalize(NormalizationForm.FormC); }
        catch (ArgumentException) { throw RoutingPath.Invalid(field, "Invalid Unicode text."); }
    }

    /// <summary>Same: Execute the corresponding verification or calculation steps in RoutingCatalogValidation. </summary>
    public static bool Same(string left, string right) =>
        StringComparer.OrdinalIgnoreCase.Equals(Normalize(left, "Name"), Normalize(right, "Name"));

    /// <summary>Text: Execute the corresponding verification or calculation steps in RoutingCatalogValidation. </summary>
    public static string Text(string? value, string field)
    {
        if (string.IsNullOrWhiteSpace(value)) throw RoutingPath.Invalid(field, "Nonempty text is required.");
        return Normalize(value, field);
    }

    /// <summary>Verify the boundaries, references and parameter relationships of the configuration. </summary>
    public static void Validate(RoutingCatalog catalog)
    {
        if (catalog.Version is not (1 or 2)) throw RoutingPath.Invalid("Version", "Expected version 1 or 2.");
        if (catalog.Game != "genshin") throw RoutingPath.Invalid("Game", "Expected genshin.");
        if (!Enum.IsDefined(catalog.MissingVoicePolicy))
            throw RoutingPath.Invalid("MissingVoicePolicy", "Expected Fallback or Fail.");
        var speakerIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var voiceIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var players = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in catalog.PlayerNames) Add(players, name, "PlayerNames");
        for (var index = 0; index < catalog.Voices.Count; index++)
        {
            var field = $"Voices[{index}]";
            var voice = catalog.Voices[index] ?? throw RoutingPath.Invalid(field, "Voice object is required.");
            Add(voiceIds, voice.Id, field + ".Id");
            if (Same(voice.Id, RoutingCatalog.ConfiguredVoiceId))
                throw RoutingPath.Invalid(field + ".Id", "The configured voice ID is reserved.");
            Text(voice.Name, field + ".Name");
            var capabilities = Tts.TtsProviderRegistry.GetInfo(voice.ProviderId).Capabilities;
            if (voice.InstanceId is not (null or "local" or "remote") || (!capabilities.ServerConnection && voice.InstanceId == "remote"))
                throw RoutingPath.Invalid(field + ".InstanceId", "Unknown or unavailable service instance.");
            if (catalog.Version == 1 && (voice.ProviderId != "gpt-sovits" || voice.InstanceId is not null || voice.ProviderVoiceId is not null))
                throw RoutingPath.Invalid(field, "Provider references require version 2.");
            if (capabilities.VoiceAssets)
            {
                Text(voice.GptWeightsPath, field + ".GptWeightsPath");
                Text(voice.SovitsWeightsPath, field + ".SovitsWeightsPath");
                Text(voice.ReferenceAudioPath, field + ".ReferenceAudioPath");
                Text(voice.PromptText, field + ".PromptText");
            }
            else Text(voice.ProviderVoiceId, field + ".ProviderVoiceId");
            if (voice.RequestedEmotion is not null) Text(voice.RequestedEmotion, field + ".RequestedEmotion");
            if (voice.ReferenceEmotion is not null) Text(voice.ReferenceEmotion, field + ".ReferenceEmotion");
        }
        for (var index = 0; index < catalog.Speakers.Count; index++)
        {
            var field = $"Speakers[{index}]";
            var speaker = catalog.Speakers[index] ?? throw RoutingPath.Invalid(field, "Speaker object is required.");
            Add(speakerIds, speaker.Id, field + ".Id");
            if (new[] { "protagonist", "narrator", "default_npc" }.Any(id => Same(speaker.Id, id)))
                throw RoutingPath.Invalid(field + ".Id", "This speaker identity is reserved.");
            if (speaker.Names.Count == 0) throw RoutingPath.Invalid(field + ".Names", "At least one name is required.");
            foreach (var name in speaker.Names) Add(labels, name, field + ".Names");
            foreach (var name in speaker.Aliases) Add(labels, name, field + ".Aliases");
            foreach (var name in speaker.Corrections) Add(labels, name, field + ".Corrections");
            Reference(voiceIds, speaker.VoiceId, field + ".VoiceId");
        }
        Reference(speakerIds, catalog.ProtagonistId, "ProtagonistId");
        // The new version of the management directory refuses nicknames to preempt other roles; the existing routing priorities of the old version remain compatible.
        if (catalog.Version >= 2)
            foreach (var player in catalog.PlayerNames)
                foreach (var speaker in catalog.Speakers)
                    if ((catalog.ProtagonistId is null || !Same(speaker.Id, catalog.ProtagonistId))
                        && speaker.Names.Concat(speaker.Aliases).Concat(speaker.Corrections).Any(name => Same(name, player)))
                        throw RoutingPath.Invalid("PlayerNames", $"Player nickname '{player}' conflicts with character '{speaker.Id}' identifying name.");
        Reference(voiceIds, catalog.NarratorVoiceId, "NarratorVoiceId");
        Reference(voiceIds, catalog.FallbackVoiceId, "FallbackVoiceId");
    }

    /// <summary>Add: Execute the corresponding verification or calculation steps in RoutingCatalogValidation. </summary>
    private static void Add(HashSet<string> set, string? value, string field)
    {
        if (!set.Add(Text(value, field))) throw RoutingPath.Invalid(field, "Duplicate or ambiguous normalized value.");
    }

    /// <summary>Reference: Execute the corresponding verification or calculation steps in RoutingCatalogValidation. </summary>
    private static void Reference(HashSet<string> ids, string? id, string field)
    {
        if (id is not null && !ids.Contains(Text(id, field)))
            throw RoutingPath.Invalid(field, $"Undefined reference '{id}'.");
    }
}
