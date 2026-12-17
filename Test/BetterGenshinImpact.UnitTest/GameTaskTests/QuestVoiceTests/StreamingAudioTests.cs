using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Audio;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Tts;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.QuestVoiceTests;

/// <summary>Verify the water level, read order, limited disk and ownership of true incremental PCM sources. </summary>
public sealed class StreamingAudioTests : IDisposable
{
    /// <summary>Only write temporary PCM in the directory unique to this test. </summary>
    private readonly string _root = Path.Combine(Path.GetTempPath(), "QuestVoiceStreaming", Guid.NewGuid().ToString("N"));

    /// <summary>Insufficient water level or only silence cannot trigger new sentence replacement. </summary>
    [Fact]
    public async Task ReadyRequiresTwoHundredMillisecondsAndNonSilentSamples()
    {
        using var audio = new StreamingPcmAudio(_root, 32000, 1);
        Assert.False(audio.IsReady);
        await audio.AppendAsync(new byte[12800], default);
        Assert.False(audio.IsReady);
        await audio.AppendAsync(new byte[] { 1, 0 }, default);
        Assert.True(audio.IsReady);
        audio.Complete();
        Assert.NotEmpty(new WavProcessor().ValidateCompletedResponse(audio.ToWav()).Bytes);
    }

    /// <summary>The producer continues to add, and the consumer maintains a continuous audio input; normal EOF does not add silence. </summary>
    [Fact]
    public async Task GrowingPcmReadsInOrderAndCompletesWithoutExtraSilence()
    {
        using var audio = new StreamingPcmAudio(_root, 32000, 1);
        var pcm = Enumerable.Range(0, 400).Select(i => (byte)i).ToArray();
        await audio.AppendAsync(pcm.AsMemory(0, 200), default);
        using var reader = audio.CreateReader();
        var bytes = new byte[200];
        Assert.Equal(200, reader.Read(bytes, 0, bytes.Length));
        Assert.Equal(pcm[..200], bytes);
        await audio.AppendAsync(pcm.AsMemory(200), default);
        audio.Complete();
        Assert.Equal(200, reader.Read(bytes, 0, bytes.Length));
        Assert.Equal(pcm[200..], bytes);
        Assert.Equal(0, reader.Read(bytes, 0, bytes.Length));
        Assert.Equal(0, audio.UnderrunEpisodes);
    }

    /// <summary>There is a clear count for inserting zeros when there is a shortage of materials, so short readings are not mistaken as natural ends. </summary>
    [Fact]
    public async Task UnderrunIsCountedAndDoesNotDiscardLaterPcm()
    {
        using var audio = new StreamingPcmAudio(_root, 32000, 1);
        await audio.AppendAsync(new byte[] { 1, 0 }, default);
        using var reader = audio.CreateReader();
        var bytes = new byte[8];
        Assert.Equal(8, reader.Read(bytes, 0, 8));
        Assert.Equal(new byte[] { 1, 0, 0, 0, 0, 0, 0, 0 }, bytes);
        Assert.Equal(1, audio.UnderrunEpisodes); Assert.Equal(6, audio.UnderrunSilenceBytes);
        await audio.AppendAsync(new byte[] { 2, 0 }, default);
        audio.Complete();
        Assert.Equal(2, reader.Read(bytes, 0, 8));
        Assert.Equal(2, bytes[0]);
        Assert.Equal(0, reader.Read(bytes, 0, 8));
    }

    /// <summary>Fails when the limited spool budget is exceeded, prohibiting unlimited caching; rejecting incomplete PCM frames. </summary>
    [Fact]
    public async Task RejectsOverBudgetAndUnalignedFrames()
    {
        using var audio = new StreamingPcmAudio(_root, 32000, 2, maximumBytes: 8);
        await audio.AppendAsync(new byte[8], default);
        await Assert.ThrowsAsync<VoiceException>(async () => await audio.AppendAsync(new byte[4], default));
        Assert.Equal(8, audio.PcmBytes);
        await Assert.ThrowsAsync<VoiceException>(async () => await audio.AppendAsync(new byte[2], default));
    }

    /// <summary>After the HTTP owner is released, the replaced playback can still read the complete data. </summary>
    [Fact]
    public async Task PlaybackLeaseKeepsSpoolAliveAfterHttpOwnerReleasesIt()
    {
        var audio = new StreamingPcmAudio(_root, 32000, 1);
        await audio.AppendAsync(new byte[] { 4, 0 }, default); audio.Complete();
        audio.Retain(); audio.Dispose();
        using (var reader = audio.CreateReader())
        {
            var bytes = new byte[2]; Assert.Equal(2, reader.Read(bytes, 0, 2)); Assert.Equal(4, bytes[0]);
        }
        audio.Dispose();
        Assert.Empty(Directory.GetFiles(_root));
    }

    /// <summary>The transmission failure will immediately cause the reading to fail, and the remaining part cannot be regarded as normal complete audio. </summary>
    [Fact]
    public async Task FailedSourceCannotBePlayedAsSuccessfulShortAudio()
    {
        using var audio = new StreamingPcmAudio(_root, 32000, 1);
        await audio.AppendAsync(new byte[] { 5, 0 }, default);
        using var reader = audio.CreateReader();
        audio.Fail(new VoiceException(VoiceErrorCode.InterruptedResponse, "断流", true));
        Assert.Throws<VoiceException>(() => reader.Read(new byte[4], 0, 4));
    }

    /// <summary>The continuous shortage of materials has a finite upper bound, and the infinite output is not muted due to backend hang. </summary>
    [Fact]
    public async Task ContinuousUnderrunStopsWithinDefinedTwoSecondBudget()
    {
        using var audio = new StreamingPcmAudio(_root, 32000, 1); using var reader = audio.CreateReader();
        Assert.Equal(2, reader.Read(new byte[2], 0, 2));
        await Task.Delay(TimeSpan.FromMilliseconds(2100));
        var error = Assert.Throws<VoiceException>(() => reader.Read(new byte[2], 0, 2));
        Assert.Equal(VoiceErrorCode.PlaybackDevice, error.Code);
        Assert.Equal(1, audio.UnderrunEpisodes);
    }

    /// <summary>Only clean up the isolation test directory created by yourself in this example. </summary>
    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }
}
