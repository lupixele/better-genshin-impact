// Ported from QuestVoice 1fc59d9c; retains Genshin Impact business algorithm, see QuestVoiceSessionFactory for host adaptation.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Audio;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;
using NAudio.Wave;
using NAudio;
using System.Runtime.InteropServices;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Diagnostics;
namespace BetterGenshinImpact.GameTask.QuestVoice.Features.Audio;
/// <summary>WasapiAudioPlayer: Genshin Impact’s automatic dubbing business type. </summary>
public sealed class WasapiAudioPlayer(Func<IWavePlayer> outputFactory) : IStreamingAudioPlayer, IDisposable
{
    /// <summary>A synchronization lock that protects session state. </summary>
    private readonly object _gate = new();
    /// <summary>The current WASAPI shared output device. </summary>
    private IWavePlayer? _output;

    /// <summary>Continuously reading the same PCM source during the lifetime of an output device. </summary>
    public Task PlayStreamingAsync(StreamingPcmAudio source, CancellationToken cancellationToken)
        => Task.Run(async () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var reader = source.CreateReader();
                using var output = outputFactory();
                var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                output.PlaybackStopped += (_, args) =>
                {
                    if (args.Exception is null) finished.TrySetResult();
                    else finished.TrySetException(args.Exception);
                };
                output.Init(reader);
                using var registration = cancellationToken.Register(Stop);
                try
                {
                    lock (_gate)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        _output = output; output.Play();
                    }
                    await finished.Task.ConfigureAwait(false);
                    cancellationToken.ThrowIfCancellationRequested();
                }
                finally { lock (_gate) _output = null; }
            }
            catch (Exception exception) when (exception is COMException or InvalidOperationException
                or ArgumentException or FormatException or IOException or MmException)
            {
                throw new VoiceException(VoiceErrorCode.PlaybackDevice, "WASAPI streaming failed:" + exception.Message, false, exception);
            }
            finally
            {
                QuestVoiceLog.Diagnostic.Information("End of streaming source={SourceId} underruns={Underruns} insertedSilenceBytes={SilenceBytes}",
                    source.Id, source.UnderrunEpisodes, source.UnderrunSilenceBytes);
            }
        }, cancellationToken);

    /// <summary>Play the full WAV in a worker thread using the default shared output, which can be canceled and waits for actual completion. </summary>
    public Task PlayAsync(byte[] wav, CancellationToken cancellationToken) => Task.Run(async () =>
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            using var memory = new MemoryStream(wav, writable: false);
            using var reader = new WaveFileReader(memory);
            // NAudio's default constructor opens the system default render endpoint in
            // shared mode. Construction on this worker avoids a UI synchronization context.
            using var output = outputFactory();
            var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            output.PlaybackStopped += (_, args) =>
            {
                if (args.Exception is null) finished.TrySetResult();
                else finished.TrySetException(args.Exception);
            };
            output.Init(reader);
            using var registration = cancellationToken.Register(Stop);
            try
            {
                lock (_gate)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    _output = output;
                    output.Play();
                }
                await finished.Task.ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
            }
            finally
            {
                lock (_gate) _output = null;
            }
        }
        catch (Exception exception) when (exception is COMException or InvalidOperationException
            or ArgumentException or FormatException or IOException or MmException)
        {
            throw new VoiceException(VoiceErrorCode.PlaybackDevice, "WASAPI playback failed, please check the default output device:" + exception.Message, false, exception);
        }
    }, cancellationToken);

    /// <summary>Requests the current output device to stop. </summary>
    public void Stop()
    {
        lock (_gate) _output?.Stop();
    }
    /// <summary>Release local resources owned by this instance. </summary>
    public void Dispose() => Stop();
}
