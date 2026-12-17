using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Configuration;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Routing;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Audio;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Continuous;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Ocr;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Routing;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Tts;
using NAudio.Wave;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.Core.Recognition.ONNX;
using Serilog;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Diagnostics;
using Newtonsoft.Json;

namespace BetterGenshinImpact.GameTask.QuestVoice;

/// <summary>Convert BetterGI persistence configuration into the original business core snapshot, without relying on WinUI or source repository. </summary>
public sealed class QuestVoiceSessionFactory(QuestVoiceConfig config, string programDirectory,
    OcrFactory? ocr = null, InferenceRuntimeService? runtime = null) : IQuestVoiceSessionFactory
{
    /// <summary>Global OCR factory, automatic dubbing uses its model and inference settings directly; only component tests can be empty. </summary>
    private readonly OcrFactory? _ocr = ocr;
    /// <summary>Global inference runtime, used for diagnostics to display OCR actual devices; only component tests can be empty. </summary>
    private readonly InferenceRuntimeService? _runtime = runtime;
    /// <summary>Inherit the proven stability window and differential parameters of the source project. </summary>
    public static ContinuousSettings ContinuousDefaults { get; } = new(350, 3, 1500, 600, 2000, 256, 32, .01);
    /// <summary>Each Create generates an independent counter, and Service only observes the current running session. </summary>
    public QuestVoiceMetrics Metrics { get; private set; } = new();
    /// <summary>The directory where deployment and diagnostic resources are located. </summary>
    public string ConfigurationDirectory => Path.Combine(programDirectory, "User", "QuestVoice");
    /// <summary>The manager reads the actual selected directory, independent of the current process working directory. </summary>
    public string RoutingCatalogPath => Resolve(config.RoutingCatalogPath);
    /// <summary>Historical GPT profiles for unspecified instances are interpreted according to the user's original local/remote selection. </summary>
    public bool RoutingServerSidePaths => config.UseRemoteService;
    /// <summary>Serialize the first resource deployment to avoid concurrent checking and reading half of the sample. </summary>
    private readonly SemaphoreSlim _resourceGate = new(1, 1);
    /// <summary>The normalized path set this time does not depend on the process working directory. </summary>
    private string Resolve(string path) => Path.GetFullPath(path, programDirectory);
    /// <summary>Fall back to GPT-SoVITS when the old configuration still references the removed engine to avoid being unable to start after upgrade. </summary>
    private string SelectedProviderId => TtsProviderRegistry.IsRegistered(config.ProviderId) ? config.ProviderId : "gpt-sovits";

    /// <summary>Only creates missing examples and does not overwrite user-edited external mappings or layouts. </summary>
    public async Task EnsureResourcesAsync(CancellationToken token)
    {
        await _resourceGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(ConfigurationDirectory);
            foreach (var (resource, name) in new[] { ("auto-scene.json", "auto-scene.json"), ("routing.example.json", "routing.json") })
            {
                var path = Path.Combine(ConfigurationDirectory, name);
                if (File.Exists(path)) continue;
                await using var input = typeof(QuestVoiceSessionFactory).Assembly.GetManifestResourceStream(
                    "BetterGenshinImpact.Resources.QuestVoice." + resource)
                    ?? throw new InvalidOperationException("Missing embedded QuestVoice layout resources:" + resource);
                var temporary = path + ".seed-" + Guid.NewGuid().ToString("N");
                try
                {
                    await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                        4096, FileOptions.Asynchronous))
                        await input.CopyToAsync(output, token).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    try { File.Move(temporary, path, overwrite: false); }
                    catch (IOException) when (File.Exists(path)) { /* Another instance has been deployed and is not overwritten. */ }
                }
                finally { if (File.Exists(temporary)) File.Delete(temporary); }
            }
        }
        finally { _resourceGate.Release(); }
    }

    /// <summary>Verifies addresses, samples, files, and route references; does not claim to have connected to TTS or run OCR. </summary>
    public async Task<QuestVoiceValidation> ValidateAsync(CancellationToken token)
    {
        var errors = new List<string>();
        var routingSummary = "Fixed voices; all characters use default NPC voices.";
        try
        {
            token.ThrowIfCancellationRequested();
            await EnsureResourcesAsync(token).ConfigureAwait(false);
            var settings = CreateTtsSettings();
            var capabilities = TtsProviderRegistry.GetInfo(settings.Provider!.ProviderId).Capabilities;
            if (config.SampleIntervalMilliseconds is < 50 or > 500)
                errors.Add("The capture sampling interval must be 50 to 500 milliseconds.");

            // Immutable snapshots are created on startup, and configurations can be edited on the fly without changing the sound or layout of a round.
            var voice = settings.Voice;
            // OCR directly uses BetterGI's global OCR model settings, and does not require users to prepare model files; only the dubbing's own acceptance threshold is retained here.
            var ocr = new OcrSettings();
            var scene = new SceneSettings(Path.Combine(ConfigurationDirectory, "auto-scene.json"));
            await new SceneCatalog().LoadAsync(scene.CatalogPath, token).ConfigureAwait(false);
            RoutingSettings? routing = null;
            if (config.RoutingEnabled)
            {
                var selectedRouting = new RoutingSettings(RoutingCatalogPath, RoutingServerSidePaths);
                var catalog = (await new SpeakerCatalogLoader().LoadAsync(selectedRouting.CatalogPath, token, selectedRouting.ServerSidePaths).ConfigureAwait(false)).Catalog;
                // The old catalog continues to maintain the original fixed sound semantics under the normal engine; universal mapping is explicitly enabled after saving and upgrading.
                if (capabilities.VoiceAssets || catalog.Version >= 2) routing = selectedRouting;
                // Protagonists and nicknames are interpreted directly by the original router; a read-only summary is provided here.
                routingSummary = $"Role{catalog.Speakers.Count}item, voice{catalog.Voices.Count}item; traveler:{catalog.ProtagonistId ?? "not specified"}；"
                    + $"Nick name:{string.Join("、", catalog.PlayerNames)}；NPC：{catalog.FallbackVoiceId ?? voice.Name}";
                if (routing is not null && catalog.FallbackVoiceId is null && capabilities.VoiceAssets) CheckVoice(voice, errors);
                foreach (var binding in routing is null ? Array.Empty<RoutingVoice>() : catalog.Voices)
                {
                    // Provider parameters and resources are verified separately; ordinary sounds do not read GPT weights.
                    try { CreateVoiceSettings(binding); }
                    catch (Exception exception) { errors.Add($"Voice {binding.Id}: {exception.Message}"); }
                    var reason = await RoutingVoiceAssets.UnavailableAsync(binding, token, selectedRouting.ServerSidePaths).ConfigureAwait(false);
                    if (reason is not null && (catalog.MissingVoicePolicy == MissingVoicePolicy.Fail
                        || string.Equals(binding.Id, catalog.FallbackVoiceId, StringComparison.OrdinalIgnoreCase)))
                        errors.Add($"Voice {binding.Id}: {reason}");
                }
            }
            else if (capabilities.VoiceAssets) CheckVoice(voice, errors);
            else routingSummary = "Character routing is turned off and the current engine default voice lines are used.";
            settings = settings with { Ocr = ocr, Scene = scene, Routing = routing };
            if (routing is not null) settings = settings with { Protocol = settings.Protocol! with
                { StreamingMode = config.StreamingEnabled, StreamPlayback = config.StreamingEnabled } };
            return new(errors.Count == 0, errors.Count == 0
                ? "File and routing verification passed; OCR inference, back-end synthesis and audio output need to be verified by actual operation."
                : string.Join(Environment.NewLine, errors), routingSummary, settings);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            errors.Add(exception.Message);
            return new(false, string.Join(Environment.NewLine, errors), routingSummary, null);
        }
    }

    /// <summary>Only constructs TTS snapshots, testing speech does not require an OCR model or screenshot environment. </summary>
    public AppSettings CreateTtsSettings(bool validateProvider = true)
    {
        var providerId = SelectedProviderId;
        return CreateTtsSettings(providerId,
            (ExtraConfig(providerId)?.UseRemote ?? config.UseRemoteService) && TtsProviderRegistry.GetInfo(providerId).Capabilities.ServerConnection ? "remote" : "local",
            ExtraConfig(providerId)?.VoiceId ?? "", validateProvider);
    }

    /// <summary>The old default voice snapshot of the specified engine on the settings page, using the production path and instance analysis, does not change the global engine. </summary>
    public AppSettings CreateProviderSettings(string providerId, bool validateProvider = true) => CreateTtsSettings(providerId,
        TtsProviderRegistry.GetInfo(providerId).Capabilities.ServerConnection && (ExtraConfig(providerId)?.UseRemote ?? config.UseRemoteService) ? "remote" : "local",
        ExtraConfig(providerId)?.VoiceId ?? "", validateProvider);

    /// <summary>Resource draft validation uses a relative path baseline that is consistent with the runtime. </summary>
    public string ProgramDirectory => programDirectory;

    /// <summary>Read the independent configuration of the newly added engine; GPT-SoVITS uses the top-level field and returns empty. </summary>
    public QuestVoiceEngineConfig? ExtraConfig(string providerId)
    {
        // The default entries are completed by QuestVoiceConfig when the configuration is loaded. Here, only the configuration is read and the configuration is not modified.
        return config.ExtraProviders.GetValueOrDefault(providerId);
    }

    /// <summary>Constructs a snapshot of an explicit Provider/instance without overwriting user configuration or the path to another instance. </summary>
    private AppSettings CreateTtsSettings(string providerId, string instanceId, string providerVoiceId, bool validateProvider,
        VoiceBinding? binding = null)
    {
        var info = TtsProviderRegistry.GetInfo(providerId);
        if (instanceId is not ("local" or "remote") || (!info.Capabilities.ServerConnection && instanceId == "remote"))
            throw new VoiceException(VoiceErrorCode.Configuration, "The selected voice references an unconfigured service instance:" + instanceId);
        var remote = info.Capabilities.ServerConnection && instanceId == "remote";
        var extra = ExtraConfig(providerId);
        var address = extra is null ? remote ? config.RemoteServiceUrl : config.ServiceUrl
            : remote ? extra.RemoteUrl : extra.LocalUrl;
        if (!Uri.TryCreate(address?.Trim(), UriKind.Absolute, out var endpoint))
            throw new VoiceException(VoiceErrorCode.Configuration, "请填写有效的 HTTP/HTTPS 服务地址。");
        endpoint = new Uri(endpoint.AbsoluteUri.TrimEnd('/') + "/");
        var voice = !info.Capabilities.VoiceAssets ? new VoiceSettings(info.DisplayName, "", "", "", "")
            : binding is not null ? new VoiceSettings(binding.Name, binding.GptWeightsPath, binding.SovitsWeightsPath,
                binding.References.FirstOrDefault()?.Path ?? "", binding.References.FirstOrDefault()?.PromptText ?? "", ServerSidePaths: remote)
            : new VoiceSettings(config.VoiceName,
            remote ? config.RemoteGptWeightsPath.Trim() : ResolveOptional(config.GptWeightsPath),
            remote ? config.RemoteSovitsWeightsPath.Trim() : ResolveOptional(config.SovitsWeightsPath),
            remote ? config.RemoteReferenceAudioPath.Trim() : ResolveOptional(config.ReferenceAudioPath),
            remote ? config.RemotePromptText : config.PromptText, ServerSidePaths: remote);
        // Assetless providers do not resolve legacy paths at all (including legacy values ​​that are not supported by the client platform).
        var streaming = info.Capabilities.Streaming && config.StreamingEnabled;
        var providerReference = new TtsProviderSettings(info.Id, remote ? "remote" : "local", providerVoiceId);
        voice = voice with { Provider = providerReference };
        var settings = new AppSettings(programDirectory, endpoint,
            new(config.ConnectTimeoutSeconds, config.RequestTimeoutSeconds, config.SynthesisTimeoutSeconds), voice,
            new(ConfigurationDirectory),
            Protocol: new(StreamingMode: streaming, StreamPlayback: streaming),
            Provider: providerReference,
            Extra: extra is null ? null : new(extra.Language, extra.Model, extra.Format, extra.ApiKey, extra.Rate, extra.Pitch));
        using var provider = TtsProviderRegistry.Create(info.Id);
        if (validateProvider) provider.Validate(settings);
        return settings;
    }

    /// <summary>Specify profile instances and sound snapshots for runtime and listening reuse. </summary>
    public AppSettings CreateVoiceSettings(RoutingVoice profile, bool validateProvider = true)
        => ResolveVoiceSettings(RoutingVoiceAssets.Snapshot(profile), validateProvider);

    /// <summary>Bindings only carry sound references and assets; connections, timeouts, languages, etc. continue to come from instance settings. </summary>
    private AppSettings ResolveVoiceSettings(VoiceBinding binding, bool validateProvider = true)
    {
        var reference = binding.Provider;
        var providerId = reference?.ProviderId ?? SelectedProviderId;
        var capabilities = TtsProviderRegistry.GetInfo(providerId).Capabilities;
        var instance = string.IsNullOrWhiteSpace(reference?.InstanceId)
            ? capabilities.ServerConnection && (ExtraConfig(providerId)?.UseRemote ?? config.UseRemoteService) ? "remote" : "local" : reference.InstanceId;
        var settings = CreateTtsSettings(providerId, instance!, reference?.VoiceId ?? ExtraConfig(providerId)?.VoiceId ?? "", validateProvider, binding);
        if (!capabilities.VoiceAssets) return settings;
        var audio = binding.References.FirstOrDefault();
        return settings with { Voice = settings.Voice with
        {
            Name = binding.Name, GptWeightsPath = binding.GptWeightsPath, SovitsWeightsPath = binding.SovitsWeightsPath,
            ReferenceAudioPath = audio?.Path ?? "", PromptText = audio?.PromptText ?? "", ReferenceEmotion = audio?.Emotion
        } };
    }

    /// <summary> Create a dispatcher after cloning the startup configuration. UI editing will not change the address or instance during runtime. </summary>
    public ITtsProvider CreateRoutingProvider()
    {
        var frozenConfig = JsonConvert.DeserializeObject<QuestVoiceConfig>(JsonConvert.SerializeObject(config))!;
        var frozen = new QuestVoiceSessionFactory(frozenConfig, programDirectory);
        return new RoutedTtsProvider(binding => frozen.ResolveVoiceSettings(binding), TtsProviderRegistry.GetInfo(frozen.SelectedProviderId));
    }

    /// <summary>Empty paths are left as missing to avoid treating the program directory as a file. </summary>
    private string ResolveOptional(string? path) => string.IsNullOrWhiteSpace(path) ? "" : Resolve(path.Trim());
    /// <summary>Readable and non-empty are static verifications, and the model format is further verified during actual inference. </summary>
    private static void CheckFile(string path, string label, ICollection<string> errors)
    {
        try
        {
            using var file = File.OpenRead(path);
            if (file.Length == 0) errors.Add(label + "Is empty:" + path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        { errors.Add($"{label} is missing or unreadable: {path} ({exception.Message})"); }
    }
    /// <summary>There must be a complete set of native assets available. </summary>
    private static void CheckVoice(VoiceSettings voice, ICollection<string> errors)
    {
        foreach (var (path, label) in new[] { (voice.GptWeightsPath, "GPT weight"),
                     (voice.SovitsWeightsPath, "SoVITS weight"), (voice.ReferenceAudioPath, "Reference audio") })
        {
            if (!voice.ServerSidePaths) CheckFile(path, label, errors);
            else if (string.IsNullOrWhiteSpace(path)) errors.Add(label + "Server path cannot be empty.");
        }
        if (string.IsNullOrWhiteSpace(voice.Name) || string.IsNullOrWhiteSpace(voice.PromptText))
            errors.Add("Please fill in the default voice name and the verbatim original text of the reference audio.");
    }

    /// <summary>Resources are owned by sessions. When partial creation fails, the created resources will be released immediately. </summary>
    public async Task<IQuestVoiceSession> CreateAsync(CancellationToken token)
    {
        var validation = await ValidateAsync(token).ConfigureAwait(false);
        if (!validation.IsValid || validation.Settings is null) throw new InvalidOperationException(validation.Detail);
        // Use global OCR directly: the model follows "OCR Configuration" and game language, and the device follows "Hardware Acceleration"; there is no need to create another model or select another device here.
        var globalOcr = _ocr ?? throw new InvalidOperationException("Global OCR not available: The OCR service has not been initialized.");
        var inferenceRuntime = _runtime ?? throw new InvalidOperationException("Global OCR not available: The inference runtime has not been initialized.");
        var scratch = Path.Combine(ConfigurationDirectory, "cache", Guid.NewGuid().ToString("N"));
        var settings = validation.Settings with { Output = new(Path.Combine(scratch, "audio")) };
        var engine = settings.Routing is not null ? CreateRoutingProvider() : TtsProviderRegistry.Create(settings.Provider!.ProviderId);
        var metrics = Metrics = new QuestVoiceMetrics();
        var ocr = new QuestVoiceOcrEngine(globalOcr, inferenceRuntime, metrics);
        var player = new WasapiAudioPlayer(() => new WasapiOut());
        try
        {
            var catalog = new SceneCatalog();
            var selector = new GenshinSceneSelector(catalog);
            var images = new ImageOcrService(new ImagePreprocessor(), ocr, metrics);
            var logger = QuestVoiceLog.Diagnostic.ForContext("SourceContext", "QuestVoice");
            var routing = new VoiceRoutingService(new SpeakerCatalogLoader(), new SpeakerRouter(), logger);
            var voice = new ContinuousVoiceSession(settings, engine, new WavProcessor(), new AudioArtifactStore(), player, routing, logger);
            var frames = new ContinuousFrameSession(ContinuousDefaults,
                new ContinuousFrameInspector(ContinuousDefaults, settings.Scene!, catalog, selector),
                new ContinuousFrameRecognizer(images, settings), voice, logger, metrics);
            return new QuestVoiceSession(frames, voice, engine, ocr, player, scratch);
        }
        catch { player.Dispose(); ocr.Dispose(); engine.Dispose(); throw; }
    }
}
