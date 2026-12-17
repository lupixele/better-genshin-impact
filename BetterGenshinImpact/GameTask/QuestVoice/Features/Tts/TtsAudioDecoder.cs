using System;
using System.IO;
using System.Threading;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;
using NAudio.Wave;

namespace BetterGenshinImpact.GameTask.QuestVoice.Features.Tts;

/// <summary>Normalize explicitly declared encodings to bounded PCM16 WAV before entering existing players. </summary>
public sealed class TtsAudioDecoder
{
    /// <summary>Limit compressed audio and decoded data to avoid abnormal responses from running out of memory. </summary>
    public const int MaxEncodedBytes = 16 * 1024 * 1024, MaxDecodedBytes = 64 * 1024 * 1024;

    /// <summary>Do not guess JSON or MP3 as PCM; must be received in full and decoded explicitly. </summary>
    public WavAudio Decode(byte[] bytes, TtsAudioEncoding encoding, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (bytes.Length == 0 || bytes.Length > MaxEncodedBytes) throw Invalid("The audio is empty or exceeds the size limit.");
        if (encoding == TtsAudioEncoding.Pcm16Wav) return new WavProcessor().ValidateCompletedResponse(bytes);
        if (encoding != TtsAudioEncoding.Mp3) throw Invalid("Unsupported audio encoding.");
        try
        {
            using var input = new MemoryStream(bytes, writable: false);
            using var reader = new Mp3FileReader(input);
            using var output = new MemoryStream();
            using (var writer = new WaveFileWriter(output, reader.WaveFormat))
            {
                var block = new byte[16384];
                int count;
                while ((count = reader.Read(block, 0, block.Length)) != 0)
                {
                    token.ThrowIfCancellationRequested();
                    if (output.Length + count > MaxDecodedBytes) throw Invalid("Decoded audio exceeds size limit.");
                    writer.Write(block, 0, count);
                }
                writer.Flush();
            }
            return new WavProcessor().ValidateCompletedResponse(output.ToArray());
        }
        catch (OperationCanceledException) { throw; }
        catch (VoiceException) { throw; }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        { throw new VoiceException(VoiceErrorCode.InvalidAudio, "MP3 audio decoding failed.", false, exception); }
    }
    /// <summary>Format failure is a response error and the GPT backend status is not inferred. </summary>
    private static VoiceException Invalid(string detail) => new(VoiceErrorCode.InvalidAudio, detail);
}
