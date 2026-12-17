// Ported from QuestVoice 1fc59d9c; retains Genshin Impact business algorithm, see QuestVoiceSessionFactory for host adaptation.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Configuration;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Routing;
using Serilog;

namespace BetterGenshinImpact.GameTask.QuestVoice.Features.Routing;

/// <summary>VoiceRoutingService: Genshin Impact’s automatic dubbing service type. </summary>
public sealed class VoiceRoutingService(SpeakerCatalogLoader loader, SpeakerRouter router, ILogger? logger = null) : IVoiceRoutingService
{
    /// <summary>Protect this round directory cache. </summary>
    private readonly object _cacheGate = new();
    /// <summary>The directory that has been read and verified this round; the modification will take effect the next time dubbing is started, and the disk will no longer be read every sentence. </summary>
    private Task<RoutingCatalogSnapshot>? _snapshot;
    /// <summary>Cache the corresponding directory path and path interpretation method. </summary>
    private RoutingSettings? _snapshotSettings;

    /// <summary>Click to accept the name to analyze the character and actual voice, and keep the reason behind it. </summary>
    public async Task<VoiceRoutingResult> ResolveAsync(VoiceRoutingRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var snapshot = await LoadOnceAsync(request.Settings, cancellationToken).ConfigureAwait(false);
        var catalog = snapshot.Catalog;
        var speaker = router.Route(request.Input, catalog);
        cancellationToken.ThrowIfCancellationRequested();
        string? fallbackReason = null;
        RoutingVoice? voice = null;
        // An ordinary unknown NPC deliberately selects the generic voice under either policy.
        if (speaker.Layer == RoutingLayer.Fallback) fallbackReason = speaker.Reason;
        else if (speaker.VoiceId is null)
            fallbackReason = speaker.Reason == "ProtagonistNotConfigured" ? speaker.Reason
                : speaker.Layer == RoutingLayer.Narrator ? "NarratorVoiceNotConfigured" : "VoiceNotBound";
        else
        {
            voice = Find(catalog, speaker.VoiceId);
            var unavailable = await RoutingVoiceAssets.UnavailableAsync(voice, cancellationToken, request.Settings.ServerSidePaths).ConfigureAwait(false);
            if (unavailable is not null) fallbackReason = "VoiceAssetsUnavailable: " + unavailable;
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (fallbackReason is not null)
        {
            if (speaker.Layer != RoutingLayer.Fallback && catalog.MissingVoicePolicy == MissingVoicePolicy.Fail)
                throw RoutingPath.Invalid($"Catalog '{snapshot.CatalogPath}' / {speaker.CanonicalId}", fallbackReason);
            voice = catalog.FallbackVoiceId is null ? RoutingVoiceAssets.Legacy(request.FallbackVoice) : Find(catalog, catalog.FallbackVoiceId);
            var unavailable = await RoutingVoiceAssets.UnavailableAsync(voice, cancellationToken, request.Settings.ServerSidePaths).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (unavailable is not null)
                throw RoutingPath.Invalid($"Catalog '{snapshot.CatalogPath}' / FallbackVoice '{voice.Id}'", unavailable);
        }
        var binding = RoutingVoiceAssets.Snapshot(voice!);
        var canonicalName = catalog.Speakers.FirstOrDefault(candidate =>
            RoutingCatalogValidation.Same(candidate.Id, speaker.CanonicalId))?.Names[0];
        var result = new VoiceRoutingResult(request.Input, speaker, snapshot.CatalogSha256, speaker.VoiceId,
            voice!.Id, binding, voice.RequestedEmotion, fallbackReason, canonicalName);
        logger?.Information("SpeakerRouted {Layer} {CanonicalId} {RequestedVoiceId} {VoiceId} {FallbackReason} {CatalogSha256}",
            speaker.Layer, speaker.CanonicalId, speaker.VoiceId, voice.Id, fallbackReason, snapshot.CatalogSha256);
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>The same session only reads the directory once; if the read fails or is canceled, it will be read again next time and the failure result will not be cached. </summary>
    private Task<RoutingCatalogSnapshot> LoadOnceAsync(RoutingSettings settings, CancellationToken cancellationToken)
    {
        lock (_cacheGate)
        {
            if (_snapshot is { IsFaulted: false, IsCanceled: false } cached && _snapshotSettings == settings) return cached.WaitAsync(cancellationToken);
            _snapshotSettings = settings;
            // The reading itself is not canceled with a single sentence, so as to avoid interruption and repeated reading of subsequent sentences.
            _snapshot = loader.LoadAsync(settings.CatalogPath, CancellationToken.None, settings.ServerSidePaths);
            return _snapshot.WaitAsync(cancellationToken);
        }
    }

    /// <summary>Find: Execute the corresponding verification or calculation steps in VoiceRoutingService. </summary>
    private static RoutingVoice Find(RoutingCatalog catalog, string id) =>
        catalog.Voices.SingleOrDefault(voice => RoutingCatalogValidation.Same(voice.Id, id))
        ?? throw RoutingPath.Invalid("VoiceId", $"Undefined reference '{id}'.");
}
