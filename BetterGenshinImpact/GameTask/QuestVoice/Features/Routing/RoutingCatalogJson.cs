// Ported from QuestVoice 1fc59d9c; retains Genshin Impact business algorithm, see QuestVoiceSessionFactory for host adaptation.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Routing;

namespace BetterGenshinImpact.GameTask.QuestVoice.Features.Routing;

/// <summary>RoutingCatalogJson: Genshin Impact automatic dubbing business type. </summary>
internal static class RoutingCatalogJson
{
    /// <summary>Parse and reject unknown, missing, or duplicate configuration fields. </summary>
    public static RoutingCatalog Parse(JsonElement root, string directory, bool serverSidePaths = false)
    {
        Object(root, "Catalog", ["Version", "Game", "ProtagonistId", "PlayerNames", "NarratorVoiceId",
            "FallbackVoiceId", "MissingVoicePolicy", "Speakers", "Voices"]);
        var version = Required(root, "Version", "Version");
        if (version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var number))
            throw RoutingPath.Invalid("Version", "Integer required.");
        var policy = MissingVoicePolicy.Fallback;
        if (root.TryGetProperty("MissingVoicePolicy", out _))
        {
            var text = String(root, "MissingVoicePolicy", "MissingVoicePolicy");
            policy = text switch
            {
                "Fallback" => MissingVoicePolicy.Fallback,
                "Fail" => MissingVoicePolicy.Fail,
                _ => throw RoutingPath.Invalid("MissingVoicePolicy", "Expected Fallback or Fail.")
            };
        }
        var speakers = Array(root, "Speakers", "Speakers").Select((item, index) => Speaker(item, $"Speakers[{index}]"));
        var voices = Array(root, "Voices", "Voices").Select((item, index) => Voice(item, directory, $"Voices[{index}]", serverSidePaths, number));
        return new(number, String(root, "Game", "Game"), Optional(root, "ProtagonistId", "ProtagonistId"),
            Strings(root, "PlayerNames", "PlayerNames"), Optional(root, "NarratorVoiceId", "NarratorVoiceId"),
            Optional(root, "FallbackVoiceId", "FallbackVoiceId"), policy, speakers, voices);
    }

    /// <summary>Speaker: Execute the corresponding verification or calculation steps in RoutingCatalogJson. </summary>
    private static SpeakerDefinition Speaker(JsonElement element, string field)
    {
        Object(element, field, ["Id", "Names", "Aliases", "Corrections", "VoiceId"]);
        return new(String(element, "Id", field + ".Id"), Strings(element, "Names", field + ".Names"),
            Strings(element, "Aliases", field + ".Aliases"), Strings(element, "Corrections", field + ".Corrections"),
            Optional(element, "VoiceId", field + ".VoiceId"));
    }

    /// <summary>Voice: Execute the corresponding verification or calculation steps in RoutingCatalogJson. </summary>
    private static RoutingVoice Voice(JsonElement element, string directory, string field, bool serverSidePaths, int version)
    {
        string[] legacyFields = ["Id", "Name", "GptWeightsPath", "SovitsWeightsPath", "ReferenceAudioPath",
            "PromptText", "RequestedEmotion", "ReferenceEmotion"];
        Object(element, field, version == 2 ? [.. legacyFields, "ProviderId", "InstanceId", "ProviderVoiceId"] : legacyFields);
        var provider = version == 2 ? Optional(element, "ProviderId", field + ".ProviderId") ?? "gpt-sovits" : "gpt-sovits";
        var instance = version == 2 ? Optional(element, "InstanceId", field + ".InstanceId") : null;
        var hasAssets = Tts.TtsProviderRegistry.GetInfo(provider).Capabilities.VoiceAssets;
        var remote = instance is null ? serverSidePaths : instance == "remote";
        string PathField(string key)
        {
            if (!hasAssets) return "";
            var value = String(element, key, field + "." + key);
            if (remote) return value;
            // Version 1 still strictly uses relative paths; version 2 allows the editor to choose local absolute paths.
            return version == 2 && Path.IsPathFullyQualified(value) ? Path.GetFullPath(value)
                : RoutingPath.Resolve(value, directory, field + "." + key);
        }
        return new(String(element, "Id", field + ".Id"), String(element, "Name", field + ".Name"),
            PathField("GptWeightsPath"), PathField("SovitsWeightsPath"), PathField("ReferenceAudioPath"),
            hasAssets ? String(element, "PromptText", field + ".PromptText") : "", Optional(element, "RequestedEmotion", field + ".RequestedEmotion"),
            Optional(element, "ReferenceEmotion", field + ".ReferenceEmotion"), provider, instance,
            version == 2 ? Optional(element, "ProviderVoiceId", field + ".ProviderVoiceId") : null);
    }

    /// <summary>Object: Execute the corresponding verification or calculation steps in RoutingCatalogJson. </summary>
    private static void Object(JsonElement element, string field, string[] allowed)
    {
        if (element.ValueKind != JsonValueKind.Object) throw RoutingPath.Invalid(field, "Object required.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!seen.Add(property.Name)) throw RoutingPath.Invalid(field + "." + property.Name, "Duplicate JSON field.");
            if (!allowed.Contains(property.Name, StringComparer.Ordinal))
                throw RoutingPath.Invalid(field + "." + property.Name, "Unknown JSON field.");
        }
    }

    /// <summary>Required: Execute the corresponding verification or calculation steps in RoutingCatalogJson. </summary>
    private static JsonElement Required(JsonElement element, string key, string field) =>
        element.TryGetProperty(key, out var value) ? value : throw RoutingPath.Invalid(field, "Required field is missing.");

    /// <summary>String: Execute the corresponding verification or calculation steps in RoutingCatalogJson. </summary>
    private static string String(JsonElement element, string key, string field)
    {
        var value = Required(element, key, field);
        if (value.ValueKind != JsonValueKind.String) throw RoutingPath.Invalid(field, "String required.");
        var text = value.GetString()!;
        RoutingCatalogValidation.Text(text, field);
        return text;
    }

    /// <summary>Optional: Execute the corresponding verification or calculation steps in RoutingCatalogJson. </summary>
    private static string? Optional(JsonElement element, string key, string field) =>
        !element.TryGetProperty(key, out var value) || value.ValueKind == JsonValueKind.Null ? null : String(element, key, field);

    /// <summary>Array: Execute the corresponding verification or calculation steps in RoutingCatalogJson. </summary>
    private static JsonElement.ArrayEnumerator Array(JsonElement element, string key, string field)
    {
        var value = Required(element, key, field);
        if (value.ValueKind != JsonValueKind.Array) throw RoutingPath.Invalid(field, "Array required.");
        return value.EnumerateArray();
    }

    /// <summary>Strings: Execute the corresponding verification or calculation steps in RoutingCatalogJson. </summary>
    private static IEnumerable<string> Strings(JsonElement element, string key, string field)
    {
        foreach (var value in Array(element, key, field))
        {
            if (value.ValueKind != JsonValueKind.String) throw RoutingPath.Invalid(field, "Each entry must be a string.");
            var text = value.GetString()!;
            RoutingCatalogValidation.Text(text, field);
            yield return text;
        }
    }
}
