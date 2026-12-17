using System;
using System.Buffers.Binary;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;

namespace BetterGenshinImpact.GameTask.QuestVoice.Features.Tts;

/// <summary>Format description of streaming single-head PCM16 WAV, data=0 means reading to HTTP normal EOF. </summary>
internal sealed record StreamingPcmFormat(int SampleRate, int Channels, long? DataBytes)
{
    /// <summary>The number of bytes in a complete PCM frame. </summary>
    public int BlockAlign => Channels * 2;
}

/// <summary>Parse the local api_v2 protocol by actual bytes and cannot rely on HTTP Read boundaries. </summary>
internal static class StreamingWaveProtocol
{
    /// <summary>Maximum 64KiB metadata, reject format error, header itself is not Ready. </summary>
    public static async Task<StreamingPcmFormat> ReadAsync(Stream body, CancellationToken token, Action? firstByte = null)
    {
        var header = new byte[12]; var first = await body.ReadAsync(header, token).ConfigureAwait(false);
        if (first == 0) throw new EndOfStreamException("Streaming responses have no WAV header.");
        firstByte?.Invoke();
        await body.ReadExactlyAsync(header.AsMemory(first), token).ConfigureAwait(false);
        if (!header.AsSpan(0, 4).SequenceEqual("RIFF"u8) || !header.AsSpan(8, 4).SequenceEqual("WAVE"u8))
            throw Invalid("流式响应缺少RIFF/WAVE头。");
        StreamingPcmFormat? format = null; var consumed = 12;
        while (consumed < 65536)
        {
            var chunk = new byte[8]; await body.ReadExactlyAsync(chunk, token).ConfigureAwait(false); consumed += 8;
            var size = BinaryPrimitives.ReadUInt32LittleEndian(chunk.AsSpan(4));
            if (chunk.AsSpan(0, 4).SequenceEqual("data"u8))
            {
                if (format is null || size % format.BlockAlign != 0) throw Invalid("The format before streaming data is missing or the PCM frame length is incomplete.");
                return format with { DataBytes = size == 0 ? null : size };
            }
            if (size > 65536 - consumed) throw Invalid("Streaming WAV metadata exceeds 64KiB.");
            var bytes = new byte[size + size % 2]; await body.ReadExactlyAsync(bytes, token).ConfigureAwait(false); consumed += bytes.Length;
            if (!chunk.AsSpan(0, 4).SequenceEqual("fmt "u8)) continue;
            if (size < 16 || BinaryPrimitives.ReadInt16LittleEndian(bytes) != 1) throw Invalid("Streaming only supports PCM16.");
            var channels = BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(2));
            var rate = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4));
            var bits = BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(14));
            if (channels is < 1 or > 2 || rate is < 8000 or > 192000 || bits != 16
                || BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(12)) != channels * 2
                || BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(8)) != rate * channels * 2)
                throw Invalid("Invalid streaming PCM sample rate, bit depth or channels.");
            format = new(rate, channels, null);
        }
        throw Invalid("There is no streaming WAV data within 64KiB.");
    }
    /// <summary>Format errors are independent of network outages, allowing recovery after the transfer owner drains them. </summary>
    internal static VoiceException Invalid(string message) => new(VoiceErrorCode.InvalidAudio, message);
}

/// <summary>Retain bytes less than one frame across Read, without losing or playing them ahead of time. </summary>
internal sealed class StreamingPcmAligner(int alignment)
{
    /// <summary>At most one frame minus the tail of one byte. </summary>
    private byte[] _tail = [];
    /// <summary>Only complete PCM frames are returned. </summary>
    public byte[] Push(ReadOnlySpan<byte> bytes)
    {
        var all = new byte[_tail.Length + bytes.Length]; _tail.CopyTo(all, 0); bytes.CopyTo(all.AsSpan(_tail.Length));
        var count = all.Length / alignment * alignment; _tail = all[count..]; return all[..count];
    }
    /// <summary>Normal EOF still has the last byte, so the audio is truncated. </summary>
    public void Complete() { if (_tail.Length != 0) throw StreamingWaveProtocol.Invalid("There is less than one sample frame at the end of the streaming PCM."); }
}

/// <summary>Incompatible duplicate RIFF headers will report an error, and the file header will not be sent to the sound card as PCM. </summary>
internal sealed class StreamingHeaderGuard
{
    /// <summary>Reserves up to 11 bytes across Read and is used to identify 12-byte signatures. </summary>
    private byte[] _tail = [];
    /// <summary>Detect header signatures and return bytes that no longer require cross-block detection. </summary>
    public byte[] Push(ReadOnlySpan<byte> bytes)
    {
        var all = new byte[_tail.Length + bytes.Length]; _tail.CopyTo(all, 0); bytes.CopyTo(all.AsSpan(_tail.Length));
        for (var i = 0; i + 12 <= all.Length; i++)
            if (all.AsSpan(i, 4).SequenceEqual("RIFF"u8) && all.AsSpan(i + 8, 4).SequenceEqual("WAVE"u8))
                throw StreamingWaveProtocol.Invalid("PCM中出现重复RIFF/WAVE头，不支持此流式响应格式。");
        var keep = Math.Min(11, all.Length); _tail = all[^keep..]; return all[..(all.Length - keep)];
    }
    /// <summary>EOF returns the last remaining real PCM byte. </summary>
    public byte[] Complete() { var bytes = _tail; _tail = []; return bytes; }
}
