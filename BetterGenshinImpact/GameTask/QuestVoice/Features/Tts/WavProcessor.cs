// Ported from QuestVoice 1fc59d9c; retains Genshin Impact business algorithm, see QuestVoiceSessionFactory for host adaptation.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;
using System.Buffers.Binary;
namespace BetterGenshinImpact.GameTask.QuestVoice.Features.Tts;
/// <summary>WavProcessor: Genshin Impact automatic dubbing business type. </summary>
public sealed class WavProcessor : IWavProcessor
{
    // Only the transport's successful EOF path may call this method. A partial stream is
    // indistinguishable from a shorter completed stream when the header declares data=0.
    public WavAudio ValidateCompletedResponse(byte[] bytes)
    {
        if (bytes.Length < 44 || !bytes.AsSpan(0, 4).SequenceEqual("RIFF"u8)
            || !bytes.AsSpan(8, 4).SequenceEqual("WAVE"u8)) throw Invalid("Missing WAV header.");
        var riffSize = Read32(bytes, 4);
        var offset = 12;
        var rate = 0;
        var channels = 0;
        var alignment = 0;
        var dataOffset = -1;
        var dataLength = 0;
        var lengthOffset = 0;
        while (offset <= bytes.Length - 8)
        {
            var size = Read32(bytes, offset + 4);
            if (bytes.AsSpan(offset, 4).SequenceEqual("fmt "u8))
            {
                if (size < 16 || size > bytes.Length - offset - 8) throw Invalid("Corrupted format block.");
                if (Read16(bytes, offset + 8) != 1 || Read16(bytes, offset + 22) != 16)
                    throw Invalid("Only PCM16 WAV is supported.");
                channels = Read16(bytes, offset + 10);
                var declaredRate = Read32(bytes, offset + 12);
                if (declaredRate is < 8000 or > 192000) throw Invalid("Invalid sample rate.");
                rate = (int)declaredRate;
                alignment = Read16(bytes, offset + 20);
                if (channels is < 1 or > 2 || rate is < 8000 or > 192000
                    || alignment != channels * 2 || Read32(bytes, offset + 16) != rate * alignment)
                    throw Invalid("Invalid sample rate, channel, or frame format.");
            }
            else if (bytes.AsSpan(offset, 4).SequenceEqual("data"u8))
            {
                dataOffset = offset + 8;
                lengthOffset = offset + 4;
                var remaining = bytes.Length - dataOffset;
                if (size == 0 && riffSize == 36 && offset == 36) dataLength = remaining;
                else if (size == remaining) dataLength = remaining;
                else throw Invalid("The length of the WAV declaration does not match the full response.");
                break;
            }
            if (size > bytes.Length - offset - 8) throw Invalid("WAV chunk exceeds response length.");
            offset += checked(8 + (int)size + (int)(size & 1));
        }
        if (dataOffset < 0 || alignment == 0 || dataLength == 0 || dataLength % alignment != 0)
            throw Invalid("The audio is empty or the PCM frame is incomplete.");
        if (riffSize != 36 && riffSize != bytes.Length - 8) throw Invalid("RIFF length does not match.");
        var nonzero = false;
        for (var i = dataOffset; i < bytes.Length; i += 2)
            nonzero |= BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(i, 2)) != 0;
        if (!nonzero) throw Invalid("The backend returns fully silent audio.");
        var repaired = bytes.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(repaired.AsSpan(4), (uint)(bytes.Length - 8));
        BinaryPrimitives.WriteUInt32LittleEndian(repaired.AsSpan(lengthOffset), (uint)dataLength);
        return new(repaired, (double)dataLength / alignment / rate, rate, channels);
    }

    /// <summary>Read the 32-bit field of WAV in little endian. </summary>
    private static uint Read32(byte[] data, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset, 4));
    /// <summary>Read the 16-bit field of WAV in little endian. </summary>
    private static ushort Read16(byte[] data, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset, 2));
    /// <summary>Invalid: Execute the corresponding verification or calculation step in WavProcessor. </summary>
    private static VoiceException Invalid(string message) => new(VoiceErrorCode.InvalidAudio, message);
}
