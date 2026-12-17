using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Routing;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;

namespace BetterGenshinImpact.GameTask.QuestVoice.Features.Routing;

/// <summary>Reading, verification and persistence boundaries with concurrency protection for role directories. </summary>
public sealed class RoutingCatalogStore
{
    /// <summary>Read the real directory, retaining a hash of its contents for subsequent conflict detection. </summary>
    public Task<RoutingCatalogSnapshot> LoadAsync(string path, CancellationToken token = default, bool serverSidePaths = false)
        => new SpeakerCatalogLoader().LoadAsync(path, token, serverSidePaths);

    /// <summary> Only structures and references are verified, resource availability is checked by the run and audition portal. </summary>
    public void Validate(RoutingCatalog catalog) => RoutingCatalogValidation.Validate(catalog);

    /// <summary>Whether the target directory file already exists. </summary>
    public bool Exists(string path) => File.Exists(path);

    /// <summary>Read the summary of the existing file to detect external modifications when saving; return empty if the file does not exist. </summary>
    public async Task<string?> ReadSha256Async(string path) => File.Exists(path)
        ? Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(path).ConfigureAwait(false))) : null;

    /// <summary>Only save if the original content still matches, the original file is retained as a backup. </summary>
    public async Task<RoutingCatalogSnapshot> SaveAsync(string path, RoutingCatalog catalog, string? expectedSha256,
        CancellationToken token = default, bool serverSidePaths = false)
    {
        token.ThrowIfCancellationRequested();
        Validate(catalog);
        path = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(path)!;
        var bytes = Serialize(catalog, directory, serverSidePaths);
        // Before touching the target file, verify the serialization results with the same production parser.
        using (var document = JsonDocument.Parse(bytes))
            RoutingCatalogValidation.Validate(RoutingCatalogJson.Parse(document.RootElement, directory, serverSidePaths));
        Directory.CreateDirectory(directory);
        var temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            await using var saveLock = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            // The original file opened prohibits external writing and allows this atomic replacement; the summary rejects stale drafts.
            await using var original = File.Exists(path)
                ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete) : null;
            var actual = original is null ? null : Convert.ToHexString(await SHA256.HashDataAsync(original, token).ConfigureAwait(false));
            if (!string.Equals(actual, expectedSha256, StringComparison.OrdinalIgnoreCase))
                throw RoutingPath.Invalid("Catalog", "The file has been modified by other operations, or the export target already exists. Please reload and verify before saving.");
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                4096, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await output.WriteAsync(bytes, token).ConfigureAwait(false);
                await output.FlushAsync(token).ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested();
            if (original is null) File.Move(temporary, path, overwrite: false);
            else File.Replace(temporary, path, path + ".bak", ignoreMetadataErrors: true);
            // Cancellations are no longer reported after submission, the caller must get the valid version just saved.
            return await LoadAsync(path, CancellationToken.None, serverSidePaths).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new VoiceException(VoiceErrorCode.Configuration, "Failed to save role directory (file occupied or insufficient permissions):" + exception.Message,
                innerException: exception);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    /// <summary>Upgraded to version 2; local assets are relocated along with the export directory, and server assets are not converted to local paths. </summary>
    private static byte[] Serialize(RoutingCatalog catalog, string directory, bool serverSidePaths)
    {
        var voices = catalog.Voices.Select(voice =>
        {
            var remote = voice.InstanceId is null ? serverSidePaths : voice.InstanceId == "remote";
            var assets = Tts.TtsProviderRegistry.GetInfo(voice.ProviderId).Capabilities.VoiceAssets;
            string? Asset(string value) => !assets ? null : remote ? value
                : Path.GetRelativePath(directory, Path.GetFullPath(value, directory)).Replace('\\', '/');
            return new
            {
                voice.Id, voice.Name, voice.ProviderId, voice.InstanceId, voice.ProviderVoiceId,
                GptWeightsPath = Asset(voice.GptWeightsPath), SovitsWeightsPath = Asset(voice.SovitsWeightsPath),
                ReferenceAudioPath = Asset(voice.ReferenceAudioPath), PromptText = assets ? voice.PromptText : null,
                voice.RequestedEmotion, voice.ReferenceEmotion
            };
        });
        return JsonSerializer.SerializeToUtf8Bytes(new
        {
            Version = 2, catalog.Game, catalog.ProtagonistId, catalog.PlayerNames, catalog.NarratorVoiceId,
            catalog.FallbackVoiceId, MissingVoicePolicy = catalog.MissingVoicePolicy.ToString(), catalog.Speakers, Voices = voices
        }, new JsonSerializerOptions { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull });
    }
}
