using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Audio;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Audio;
using NAudio.Wave;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.QuestVoiceTests;

/// <summary>The alternative device verifies the real player life cycle and does not open the user's sound card. </summary>
public sealed class StreamingPlayerTests : IDisposable
{
    /// <summary>This example is an independent PCM temporary directory. </summary>
    private readonly string _root = Path.Combine(Path.GetTempPath(), "QuestVoiceStreamingPlayer", Guid.NewGuid().ToString("N"));

    /// <summary>Unable to open the audio device if canceled in advance. </summary>
    [Fact]
    public async Task AlreadyCancelledNeverCreatesDevice()
    {
        using var source = new StreamingPcmAudio(_root, 32000, 1); var created = 0;
        using var player = new WasapiAudioPlayer(() => { created++; return new Device(); });
        using var cancel = new CancellationTokenSource(); cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => player.PlayStreamingAsync(source, cancel.Token));
        Assert.Equal(0, created);
    }

    /// <summary> Subsequent PCMs are continuously sent to the same device without repeated creation/initialization/playback. </summary>
    [Fact]
    public async Task IncrementalAppendsUseOneDeviceAndPreserveExactPcm()
    {
        using var source = new StreamingPcmAudio(_root, 32000, 1); using var device = new Device();
        var created = 0; using var player = new WasapiAudioPlayer(() => { created++; return device; });
        var first = Enumerable.Repeat((byte)7, 12800).ToArray(); var second = Enumerable.Repeat((byte)8, 12800).ToArray();
        await source.AppendAsync(first, default);
        var playback = player.PlayStreamingAsync(source, default);
        await device.FirstRead.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(playback.IsCompleted);
        await source.AppendAsync(second, default); source.Complete(); device.Continue.TrySetResult(true);
        await playback.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(first.Concat(second).ToArray(), device.Submitted.ToArray());
        Assert.Equal(1, created); Assert.Equal(1, device.Initializations); Assert.Equal(1, device.Plays);
        Assert.True(device.Disposed); Assert.Equal(0, source.UnderrunEpisodes);
        player.Stop();
    }

    /// <summary>Locally unreleases the device, but does not treat the source as if the backend has completed. </summary>
    [Fact]
    public async Task CancellationStopsAndDisposesDeviceWhileProducerRemainsUsable()
    {
        using var source = new StreamingPcmAudio(_root, 32000, 1); using var device = new Device();
        using var player = new WasapiAudioPlayer(() => device); using var cancel = new CancellationTokenSource();
        await source.AppendAsync(new byte[12800], default);
        var playback = player.PlayStreamingAsync(source, cancel.Token);
        await device.FirstRead.Task.WaitAsync(TimeSpan.FromSeconds(10)); cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => playback.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.True(device.Disposed); Assert.True(device.Stops > 0);
        await source.AppendAsync(new byte[] { 3, 0 }, default); source.Complete();
        Assert.Equal(12802, source.PcmBytes);
    }

    /// <summary>Only clean the test directory you created. </summary>
    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }

    /// <summary>Read the real provider sequentially, pausing after the first read to allow the test to append subsequent PCMs. </summary>
    private sealed class Device : IWavePlayer
    {
        /// <summary>Consumption of the signal input to PCM for the first time. </summary>
        public TaskCompletionSource<bool> FirstRead { get; } = ContinuousVoiceFixture.NewCompletion<bool>();
        /// <summary>Continue consuming or stop waiting. </summary>
        public TaskCompletionSource<bool> Continue { get; } = ContinuousVoiceFixture.NewCompletion<bool>();
        /// <summary>Save the data actually read by the device to verify that it is not lost or duplicated. </summary>
        public MemoryStream Submitted { get; } = new();
        /// <summary>The number of times this device has been initialized. </summary>
        public int Initializations { get; private set; }
        /// <summary>Start play times. </summary>
        public int Plays { get; private set; }
        /// <summary>The number of stops received. </summary>
        public int Stops { get; private set; }
        /// <summary>The tag has been released. </summary>
        public bool Disposed { get; private set; }
        /// <summary>Only tests the NAudio contract and does not adjust the system volume. </summary>
        public float Volume { get; set; }
        /// <summary>The device reads the PCM playback status. </summary>
        public PlaybackState PlaybackState { get; private set; }
        /// <summary>The device output format follows the source format. </summary>
        public WaveFormat OutputWaveFormat => _provider!.WaveFormat;
        /// <summary>The real end signal of the device. </summary>
        public event EventHandler<StoppedEventArgs>? PlaybackStopped;
        /// <summary>The only input source this time. </summary>
        private IWaveProvider? _provider;
        /// <summary>Initialize the only provider. </summary>
        public void Init(IWaveProvider provider) { Initializations++; _provider = provider; }
        /// <summary>Asynchronous sequential reading, error returned through PlaybackStopped. </summary>
        public void Play()
        {
            Plays++; PlaybackState = PlaybackState.Playing;
            _ = Task.Run(async () =>
            {
                Exception? failure = null;
                try
                {
                    var bytes = new byte[4096]; var count = _provider!.Read(bytes, 0, bytes.Length);
                    Submitted.Write(bytes, 0, count); FirstRead.TrySetResult(true); await Continue.Task;
                    while (PlaybackState == PlaybackState.Playing && (count = _provider.Read(bytes, 0, bytes.Length)) != 0)
                        Submitted.Write(bytes, 0, count);
                }
                catch (Exception error) { failure = error; }
                finally { PlaybackState = PlaybackState.Stopped; PlaybackStopped?.Invoke(this, new(failure)); }
            });
        }
        /// <summary> wakes up the output task after stopping, and the task issues the real end event. </summary>
        public void Stop() { Stops++; PlaybackState = PlaybackState.Stopped; Continue.TrySetResult(false); }
        /// <summary>This test does not use pauses. </summary>
        public void Pause() => throw new NotSupportedException();
        /// The <summary>release flag is used to check that no dangling output is left after exit. </summary>
        public void Dispose() => Disposed = true;
    }
}
