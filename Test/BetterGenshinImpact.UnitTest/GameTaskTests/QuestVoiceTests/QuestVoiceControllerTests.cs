using System;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Continuous;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Routing;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.QuestVoiceTests;

/// <summary> Ownership test of host start and stop, in-flight frames and restart, without starting the main program or game. </summary>
public sealed class QuestVoiceControllerTests
{
    /// <summary>Start a shared round multiple times and recreate the complete session after stopping. </summary>
    [Fact]
    public async Task RepeatedStartIsSingleSessionAndRestartCreatesFreshSession()
    {
        var factory = new Factory();
        await using var controller = new QuestVoiceSessionController(factory);
        await Task.WhenAll(controller.StartAsync(), controller.StartAsync());
        Assert.Equal(1, factory.Created);
        Assert.True(controller.IsRunning);
        await Task.WhenAll(controller.StopAsync(), controller.StopAsync());
        Assert.Equal(1, factory.Last!.Disposed);
        Assert.False(controller.IsRunning);
        await controller.StartAsync();
        Assert.Equal(2, factory.Created);
    }

    /// <summary>The next frame will not be backlogged. Stopping must wait until the current observation exits before releasing the dependency. </summary>
    [Fact]
    public async Task StopCancelsAndDrainsOwnedObservationBeforeDispose()
    {
        var factory = new Factory();
        await using var controller = new QuestVoiceSessionController(factory);
        await controller.StartAsync();
        Assert.True(controller.TryObserve(new byte[] { 1 }, TimeSpan.FromMilliseconds(1)));
        await factory.Last!.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(controller.TryObserve(new byte[] { 2 }, TimeSpan.FromMilliseconds(2)));
        await controller.StopAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(factory.Last.ObservationCancelled);
        Assert.Equal(1, factory.Last.Disposed);
        Assert.False(controller.TryObserve(new byte[] { 3 }, TimeSpan.FromMilliseconds(3)));
    }

    /// <summary>A certain frame recognition exception will not cause the entire session to lose subsequent frames. </summary>
    [Fact]
    public async Task FailedFrameReleasesReservationAndCanRecover()
    {
        var factory = new Factory();
        await using var controller = new QuestVoiceSessionController(factory);
        await controller.StartAsync();
        factory.Last!.FailObservation = true;
        Assert.True(controller.TryObserve(new byte[] { 1 }, TimeSpan.FromMilliseconds(1)));
        await factory.Last.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        // Failures are observed and reported by the owner, pending the return of the reserved slot.
        for (var i = 0; i < 100 && controller.IsObserving; i++) await Task.Delay(10);
        Assert.False(controller.IsObserving);
        factory.Last.FailObservation = false;
        Assert.True(controller.TryObserve(new byte[] { 2 }, TimeSpan.FromMilliseconds(2)));
        await controller.StopAsync();
    }

    /// <summary>The running page process status and the audio routing result display copy maintain true mapping. </summary>
    [Fact]
    public void StatusStageLabelsAndRoutedVoiceDisplayReflectRealRoutingOutcome()
    {
        var initial = new QuestVoiceStatus();
        Assert.Equal("已停止", initial.OverallStatus);
        Assert.Equal(QuestVoiceStageState.Pending, initial.SceneStage);
        Assert.Equal("未开始", initial.SceneStageText);
        Assert.False(initial.HasError);
        Assert.False(initial.HasRecentEvents);

        var active = initial with
        {
            SceneStage = QuestVoiceStageState.Completed,
            OcrStage = QuestVoiceStageState.Completed,
            SpeakerStage = QuestVoiceStageState.Completed,
            RoutingStage = QuestVoiceStageState.Completed,
            TtsStage = QuestVoiceStageState.InProgress,
            PlaybackStage = QuestVoiceStageState.Failed,
            Error = "合成超时",
            RecentEvents = ["21:31:05  检测到对话界面"]
        };
        Assert.Equal("已完成", active.SceneStageText);
        Assert.Equal("进行中", active.TtsStageText);
        Assert.Equal("异常", active.PlaybackStageText);
        Assert.True(active.HasError);
        Assert.True(active.HasRecentEvents);

        var voiceBinding = new VoiceBinding("甘雨", "ganyu.ckpt", "ganyu.pth", [new ReferenceAudio("ref.wav", "原文")]);
        var canonicalHit = new VoiceRoutingResult(
            new SpeakerRoutingInput("甘雨", SpeakerNameStatus.Accepted),
            new SpeakerRoute(RoutingLayer.Canonical, "genshin.ganyu", "voice.ganyu", "ExactName"),
            "sha", "voice.ganyu", "voice.ganyu", voiceBinding, null, null, "甘雨");
        Assert.Equal("甘雨（角色映射命中）", QuestVoiceStatus.FormatRoutedVoice(canonicalHit, "默认 NPC"));

        var fallbackHit = canonicalHit with { FallbackReason = "UnknownName" };
        Assert.Equal("甘雨（兜底：UnknownName）", QuestVoiceStatus.FormatRoutedVoice(fallbackHit, "默认 NPC"));
        Assert.Equal("默认 NPC（默认声线）", QuestVoiceStatus.FormatRoutedVoice(null, "默认 NPC"));
    }

    /// <summary>Simulate external device boundaries and still run the real session owner. </summary>
    private sealed class Factory : IQuestVoiceSessionFactory
    {
        /// <summary>Number of creations. </summary>
        public int Created { get; private set; }
        /// <summary>Recently created sessions. </summary>
        public Session? Last { get; private set; }
        /// <summary>Create a round of independent dependencies. </summary>
        public Task<IQuestVoiceSession> CreateAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Created++;
            return Task.FromResult<IQuestVoiceSession>(Last = new Session());
        }
    }

    /// <summary>Controllable watch waiter. </summary>
    private sealed class Session : IQuestVoiceSession
    {
        /// The <summary> event is covered by the real core tests, this stand-in only tests ownership. </summary>
        public event Action<ContinuousFrameEvent>? FrameEvent { add { } remove { } }
        /// <summary> events are covered by real core tests. </summary>
        public event Action<ContinuousVoiceEvent>? VoiceEvent { add { } remove { } }
        /// <summary>has entered observation. </summary>
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        /// <summary>Number of releases. </summary>
        public int Disposed { get; private set; }
        /// <summary>Whether a cancellation was received. </summary>
        public bool ObservationCancelled { get; private set; }
        /// <summary>Create an OCR error. </summary>
        public bool FailObservation { get; set; }
        /// <summary>No device to start. </summary>
        public Task StartAsync(CancellationToken token) => Task.CompletedTask;
        /// <summary> Waiting for cancellation to verify frames are still held when stopped. </summary>
        public async Task ObserveAsync(long sequence, TimeSpan at, ReadOnlyMemory<byte> bytes, CancellationToken token, bool dialogueExitConfirmed = false)
        {
            Entered.TrySetResult();
            if (FailObservation) throw new InvalidOperationException("controlled OCR failure");
            try { await Task.Delay(Timeout.Infinite, token); }
            catch (OperationCanceledException) { ObservationCancelled = true; throw; }
        }
        /// <summary>Stop being driven by the controller’s token. </summary>
        public Task StopAsync() => Task.CompletedTask;
        /// <summary>Disconnect when exiting. </summary>
        public void AbortBackend() { }
        /// <summary>Release verification. </summary>
        public ValueTask DisposeAsync() { Disposed++; return ValueTask.CompletedTask; }
    }
}
