using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Continuous;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Audio;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Continuous;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Ocr;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Tts;
using Serilog;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Diagnostics;

namespace BetterGenshinImpact.GameTask.QuestVoice;

/// <summary>The owner of a round pipeline resource, first drains the core, and then releases OCR/audio and temporary files for this round. </summary>
public sealed class QuestVoiceSession(ContinuousFrameSession frames, ContinuousVoiceSession voice,
    ITtsProvider engine, QuestVoiceOcrEngine ocr, WasapiAudioPlayer player, string scratch) : IQuestVoiceSession
{
    /// <summary>Subscribe to sequenced recognition events. </summary>
    public event Action<ContinuousFrameEvent>? FrameEvent { add => frames.Event += value; remove => frames.Event -= value; }
    /// <summary>Subscribe to dubbing and playback events. </summary>
    public event Action<ContinuousVoiceEvent>? VoiceEvent { add => voice.Event += value; remove => voice.Event -= value; }
    /// <summary>Start two bounded pumps. </summary>
    public Task StartAsync(CancellationToken token) => frames.StartAsync(token);
    /// <summary>The original frame stability determination, OCR and candidate release follow the source project. </summary>
    public Task ObserveAsync(long sequence, TimeSpan at, ReadOnlyMemory<byte> bytes, CancellationToken token, bool dialogueExitConfirmed = false)
        => frames.ObserveAsync(sequence, at, bytes, token, dialogueExitConfirmed);
    /// <summary>Stop immediately cancels playback and drains the HTTP response that was sent. </summary>
    public Task StopAsync() => frames.StopAsync();
    /// <summary>Close HTTP in transit when the application exits, and stop it normally without using it. </summary>
    public void AbortBackend() => engine.Shutdown();
    /// <summary>All dependencies are released after their last consumer completes. </summary>
    public async ValueTask DisposeAsync()
    {
        try { await frames.DisposeAsync().ConfigureAwait(false); }
        finally
        {
            try { await voice.DisposeAsync().ConfigureAwait(false); }
            finally
            {
                player.Dispose();
                ocr.Dispose();
                engine.Dispose();
                // Scratch is only created by the factory with a fixed cache root and a random GUID, and cannot come from external configuration.
                try { if (Directory.Exists(scratch)) Directory.Delete(scratch, recursive: true); }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                { QuestVoiceLog.Diagnostic.Warning(exception, "QuestVoice session cache cleanup failed: {Directory}", scratch); }
            }
        }
    }
}
