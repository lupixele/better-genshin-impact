using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;
using NAudio.Wave;

namespace BetterGenshinImpact.GameTask.QuestVoice.Core.Audio;

/// <summary>HTTP and Playback each hold a reference to a limited incremental PCM source. </summary>
public sealed class StreamingPcmAudio : IDisposable
{
    /// <summary>Readers only access Flush-submitted areas; do not rely on device speed to block HTTP. </summary>
    private readonly FileStream _writer;
    /// <summary>This PCM path constructed from a fixed cache root and a random ID. </summary>
    private readonly string _path;
    /// <summary>Immutable PCM format. </summary>
    private readonly WaveFormat _format;
    /// <summary>This time the disk byte budget reaches the upper limit, an error will be reported and HTTP will be drained. </summary>
    private readonly long _maximumBytes;
    /// <summary>Transfer initial reference and Ready/Playing reference are released in pairs respectively. </summary>
    private int _references = 1;
    /// <summary>The length of the submitted PCM published to readers. </summary>
    private long _committed;
    /// <summary>Normal completion, non-silent evidence, and exclusive reader mark. </summary>
    private int _completed, _hasSignal, _readerTaken;
    /// <summary>Transmission/format failures must be passed to readers that are still playing. </summary>
    private Exception? _failure;
    /// <summary>According to actual material shortage statistics, no logs are written on a callback basis. </summary>
    private int _underruns;
    /// <summary>The actual total amount of zeros inserted. </summary>
    private long _silenceBytes;
    /// <summary>Diagnostic identity of the same audio source, not HTTP first tone measurement. </summary>
    public string Id { get; } = Guid.NewGuid().ToString("N");

    /// <summary> Creates an independent PCM archive for this round; initial reference is held by the transfer owner. </summary>
    public StreamingPcmAudio(string directory, int sampleRate, int channels, long maximumBytes = 32 * 1024 * 1024)
    {
        if (sampleRate is < 8000 or > 192000 || channels is < 1 or > 2 || maximumBytes <= 0 || maximumBytes > 32 * 1024 * 1024)
            throw new ArgumentOutOfRangeException(nameof(maximumBytes), "Invalid PCM format or 32MiB limited archive budget.");
        _format = new(sampleRate, 16, channels); _maximumBytes = maximumBytes;
        Directory.CreateDirectory(directory);
        _path = Path.Combine(directory, Id + ".stream.pcm");
        _writer = new(_path, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete,
            16384, FileOptions.Asynchronous | FileOptions.SequentialScan);
    }
    /// <summary>Whether the first non-silent PCM has reached the playable level. </summary>
    public bool IsReady => Volatile.Read(ref _failure) is null && Volatile.Read(ref _hasSignal) != 0
        && (PcmBytes >= _format.AverageBytesPerSecond / 5 || Volatile.Read(ref _completed) != 0);
    /// <summary>The number of PCM bytes submitted to the limited spool. </summary>
    public long PcmBytes => Interlocked.Read(ref _committed);
    /// <summary>The number of playback times due to lack of material. </summary>
    public int UnderrunEpisodes => Volatile.Read(ref _underruns);
    /// <summary>The number of silent bytes inserted due to lack of material. </summary>
    public long UnderrunSilenceBytes => Interlocked.Read(ref _silenceBytes);
    /// <summary> Incrementally append the aligned PCM and cannot wait for playback consumption. </summary>
    public async ValueTask AppendAsync(ReadOnlyMemory<byte> bytes, CancellationToken token)
    {
        if (Volatile.Read(ref _completed) != 0 || Volatile.Read(ref _failure) is not null)
            throw new InvalidOperationException("The PCM source has ended.");
        if (bytes.Length % _format.BlockAlign != 0 || PcmBytes + bytes.Length > _maximumBytes)
            throw new VoiceException(VoiceErrorCode.InvalidAudio, "The streaming PCM frame is incomplete or exceeds the 32MiB audio budget.");
        var signal = ContainsSignal(bytes.Span);
        await _writer.WriteAsync(bytes, token).ConfigureAwait(false);
        await _writer.FlushAsync(token).ConfigureAwait(false);
        Interlocked.Add(ref _committed, bytes.Length);
        if (signal) Volatile.Write(ref _hasSignal, 1);
    }
    /// <summary>Only view PCM samples and do not treat mute heads as replaceable voices. </summary>
    private static bool ContainsSignal(ReadOnlySpan<byte> bytes)
    {
        for (var i = 0; i + 1 < bytes.Length; i += 2)
            if (BinaryPrimitives.ReadInt16LittleEndian(bytes[i..]) != 0) return true;
        return false;
    }
    /// <summary>The release is completed only after normal EOF and complete verification. </summary>
    public void Complete() => Volatile.Write(ref _completed, 1);
    /// <summary> makes the consumer clear failure and cannot be disguised as shorter normal audio. </summary>
    public void Fail(Exception error) => Volatile.Write(ref _failure, error);
    /// <summary>Only obtain bounded complete WAV after EOF for existing checksum archiving. </summary>
    public byte[] ToWav()
    {
        var length = checked((int)PcmBytes);
        if (length == 0 || Volatile.Read(ref _hasSignal) == 0)
            throw new VoiceException(VoiceErrorCode.InvalidAudio, "Streaming response has no valid non-silent PCM.");
        var bytes = new byte[checked(length + 44)];
        "RIFF"u8.CopyTo(bytes); "WAVEfmt "u8.CopyTo(bytes.AsSpan(8)); "data"u8.CopyTo(bytes.AsSpan(36));
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), length + 36);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(22), (short)_format.Channels);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(24), _format.SampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(28), _format.AverageBytesPerSecond);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(32), (short)_format.BlockAlign);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(34), 16);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(40), length);
        using var reader = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        reader.ReadExactly(bytes.AsSpan(44));
        return bytes;
    }
    /// <summary>Ready/Playing Slot gets its own reference and needs to be paired with Dispose. </summary>
    public void Retain()
    {
        while (true)
        {
            var count = Volatile.Read(ref _references);
            ObjectDisposedException.ThrowIf(count <= 0, this);
            if (Interlocked.CompareExchange(ref _references, count + 1, count) == count) return;
        }
    }
    /// <summary>Only one playback reader is allowed per source. </summary>
    public Reader CreateReader()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _references) <= 0, this);
        if (Interlocked.Exchange(ref _readerTaken, 1) != 0) throw new InvalidOperationException("PCM sources only allow one playback reader.");
        return new(this, _path);
    }
    /// <summary>Release an owner reference; delete this round of PCM when finally released. </summary>
    public void Dispose()
    {
        if (Interlocked.Decrement(ref _references) != 0) return;
        _writer.Dispose();
        try { File.Delete(_path); }
        catch (IOException) { /* This round of cache directories will also be cleaned up in the host session Dispose. */ }
        catch (UnauthorizedAccessException) { /* Cleanup failures do not overwrite original transfer/playback errors. */ }
    }

    /// <summary>Single device sequentially reads incremental PCM, inserts zero if material is missing, and returns 0 when completed. </summary>
    public sealed class Reader : IWaveProvider, IDisposable
    {
        /// The holder of <summary> releases the source reference after the playback ends. </summary>
        private readonly StreamingPcmAudio _source;
        /// <summary>Only read the file area submitted by the producer. </summary>
        private readonly FileStream _reader;
        /// <summary>Continuous material shortage can last up to two seconds to avoid infinite silent waiting. </summary>
        private long? _gapStarted;
        /// <summary>Create a playback sequence read handle. </summary>
        internal Reader(StreamingPcmAudio source, string path)
        {
            _source = source;
            _reader = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.SequentialScan);
        }
        /// <summary>PCM16 output format. </summary>
        public WaveFormat WaveFormat => _source._format;
        /// <summary>Read the actual submitted PCM as needed by the device. </summary>
        public int Read(byte[] buffer, int offset, int count)
        {
            if (Volatile.Read(ref _source._failure) is { } error) throw error;
            var size = count / WaveFormat.BlockAlign * WaveFormat.BlockAlign;
            if (size == 0) return 0;
            var available = _source.PcmBytes - _reader.Position;
            var real = (int)Math.Min(size, available);
            if (real > 0) _reader.ReadExactly(buffer.AsSpan(offset, real));
            // The completion mark is issued after the length has been committed; the length is checked again to avoid missing the last block during EOF concurrency.
            if (real < size && Volatile.Read(ref _source._completed) != 0)
            {
                var tail = (int)Math.Min(size - real, _source.PcmBytes - _reader.Position);
                if (tail > 0) _reader.ReadExactly(buffer.AsSpan(offset + real, tail));
                _gapStarted = null; return real + tail;
            }
            if (real == size) { _gapStarted = null; return real; }
            if (_gapStarted is null) { _gapStarted = Stopwatch.GetTimestamp(); Interlocked.Increment(ref _source._underruns); }
            if (Stopwatch.GetElapsedTime(_gapStarted.Value) > TimeSpan.FromSeconds(2))
                throw new VoiceException(VoiceErrorCode.PlaybackDevice, "The streaming audio is continuously out of content for more than 2 seconds; the output of this sentence has been stopped, and the background requests still need to be drained.");
            Array.Clear(buffer, offset + real, size - real);
            Interlocked.Add(ref _source._silenceBytes, size - real);
            return size;
        }
        /// <summary>Release the single playback file handle. </summary>
        public void Dispose() => _reader.Dispose();
    }
}
