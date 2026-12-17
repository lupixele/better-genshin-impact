using BetterGenshinImpact.GameTask.QuestVoice.Core.Continuous;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Ocr;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Routing;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Diagnostics;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Continuous;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Tts;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.QuestVoiceTests;

/// <summary>Suspended summary identity, sequential and structured log shunt regression. </summary>
public sealed class QuestVoiceOverlayTests
{
    /// <summary>Detailed evidence retention files, summaries and other module notifications are suspended, independent of the global log level. </summary>
    [Fact]
    public void Structured_routing_keeps_diagnostics_in_file_and_other_modules_visible()
    {
        var path = Path.Combine(Path.GetTempPath(), "qv-log-" + Guid.NewGuid().ToString("N") + ".log");
        var overlay = new Events();
        try
        {
            using (var logger = new LoggerConfiguration().MinimumLevel.Debug()
                .WriteTo.Logger(file => file.Filter.ByExcluding(QuestVoiceLog.IsSummary).WriteTo.File(path))
                .WriteTo.Logger(ui => ui.Filter.ByIncludingOnly(QuestVoiceLog.IsOverlayVisible).WriteTo.Sink(overlay))
                .CreateLogger())
            {
                QuestVoiceLog.ForDiagnostic(logger).Debug("SceneSelected {@Evidence}", new { Roi = 123, Sha256 = "proof" });
                QuestVoiceLog.ForDiagnostic(logger).Information("Voice {@Work}", new { Revision = 9, Epoch = 2 });
                logger.ForContext(QuestVoiceLog.KindProperty, QuestVoiceLog.SummaryKind).Information("OCR · 派蒙：你好");
                logger.ForContext("SourceContext", "BetterGenshinImpact.Service.QuestVoiceService")
                    .Warning(new InvalidOperationException("private detail"), "详细异常");
                logger.ForContext("SourceContext", "BetterGenshinImpact.GameTask.AutoPick.AutoPickTrigger").Information("拾取完成");
            }
            var file = File.ReadAllText(path);
            Assert.Contains("proof", file);
            Assert.Contains("Revision", file);
            Assert.Contains("private detail", file);
            Assert.DoesNotContain("OCR ·", file);
            Assert.Equal(2, overlay.Items.Count);
            Assert.Contains(overlay.Items, item => item.RenderMessage().Contains("OCR · 派蒙：你好"));
            Assert.Contains(overlay.Items, item => item.RenderMessage().Contains("拾取完成"));
        }
        finally { File.Delete(path); }
    }

    /// <summary>The text is only displayed for formal candidates. Periodic review and discarding results cannot be successful identification. </summary>
    [Fact]
    public void Only_accepted_candidates_show_text_and_rechecks_do_not_regress_stage()
    {
        var (presenter, output) = Create();
        presenter.OnFrame(Frame(2, ContinuousFrameEventKind.OcrStarted));
        presenter.OnFrame(Frame(3, ContinuousFrameEventKind.OcrCompleted, text: "未接受"));
        Assert.DoesNotContain(output, item => item.Text.Contains("未接受"));
        presenter.OnFrame(Frame(4, ContinuousFrameEventKind.CandidateAccepted, text: "你好"));
        var count = output.Count;
        presenter.OnFrame(Frame(5, ContinuousFrameEventKind.OcrStarted));
        presenter.OnFrame(Frame(6, ContinuousFrameEventKind.OcrCompleted, text: "你好"));
        presenter.OnFrame(Frame(7, ContinuousFrameEventKind.Discarded, text: "无效旧结果"));
        Assert.Equal(count, output.Count);
        Assert.Single(output.Where(item => item.Text.Contains("OCR · 派蒙：你好")));
    }

    /// <summary>Screen version updates will not hide old source composition and playback events that are still valid. </summary>
    [Fact]
    public void Visual_recheck_keeps_accepted_voice_visible()
    {
        var (presenter, output) = Create();
        presenter.OnFrame(Frame(2, ContinuousFrameEventKind.CandidateAccepted, text: "你好"));
        presenter.OnVoice(Voice(1, ContinuousVoiceEventKind.SynthesisStarted));
        presenter.OnFrame(Frame(3, ContinuousFrameEventKind.Invalidated, revision: 2));
        presenter.OnVoice(Voice(2, ContinuousVoiceEventKind.PlaybackStarted));
        Assert.Equal("正在播放语音", output.Last().Text);
    }

    /// <summary>After the true semantics expire, the old source cannot be restored to the current stage even if it is still in the same cycle. </summary>
    [Fact]
    public void Semantic_invalidation_rejects_late_voice_without_mixing_visual_versions()
    {
        var (presenter, output) = Create();
        presenter.OnFrame(Frame(2, ContinuousFrameEventKind.CandidateAccepted, text: "旧句") with { SemanticGeneration = 1 });
        presenter.OnVoice(Voice(1, ContinuousVoiceEventKind.SynthesisStarted, generation: 1));
        presenter.OnFrame(Frame(3, ContinuousFrameEventKind.Invalidated, revision: 20) with { SemanticGeneration = 2 });
        var count = output.Count;
        presenter.OnVoice(Voice(2, ContinuousVoiceEventKind.PlaybackStarted, generation: 1));
        Assert.Equal(count, output.Count);
        presenter.OnFrame(Frame(4, ContinuousFrameEventKind.CandidateAccepted, revision: 20, source: 30, text: "新句")
            with { SemanticGeneration = 3 });
        presenter.OnVoice(Voice(3, ContinuousVoiceEventKind.PlaybackStarted, revision: 20, source: 30, generation: 3));
        Assert.Equal("正在播放语音", output.Last().Text);
    }

    /// <summary>The same text should still be displayed in the new dialogue identity or cycle, and cannot be permanently deduplicated by text. </summary>
    [Fact]
    public void Identical_text_in_a_new_dialogue_identity_is_shown_again()
    {
        var (presenter, output) = Create();
        presenter.OnFrame(Frame(2, ContinuousFrameEventKind.CandidateAccepted, text: "你好"));
        presenter.OnFrame(Frame(3, ContinuousFrameEventKind.Invalidated, revision: 2));
        presenter.OnFrame(Frame(4, ContinuousFrameEventKind.CandidateAccepted, revision: 2, text: "你好"));
        presenter.OnFrame(Frame(5, ContinuousFrameEventKind.LeftDialogue, revision: 3, epoch: 1));
        presenter.OnFrame(Frame(6, ContinuousFrameEventKind.CandidateAccepted, revision: 4, epoch: 1, text: "你好"));
        Assert.Equal(3, output.Count(item => item.Text.Contains("OCR ·")));
    }

    /// <summary>Purely visual recheck retains valid speech; new candidates are accepted before rejecting old speech sources. </summary>
    [Fact]
    public void Late_voice_and_frame_events_cannot_roll_back_new_dialogue()
    {
        var (presenter, output) = Create();
        presenter.OnFrame(Frame(2, ContinuousFrameEventKind.CandidateAccepted, text: "旧句"));
        presenter.OnVoice(Voice(1, ContinuousVoiceEventKind.SynthesisStarted));
        presenter.OnFrame(Frame(3, ContinuousFrameEventKind.Invalidated, revision: 2));
        presenter.OnFrame(Frame(4, ContinuousFrameEventKind.OcrStarted, revision: 2));
        var count = output.Count;
        presenter.OnVoice(Voice(2, ContinuousVoiceEventKind.SynthesisStarted));
        presenter.OnVoice(Voice(3, ContinuousVoiceEventKind.PlaybackStarted));
        presenter.OnFrame(Frame(2, ContinuousFrameEventKind.CandidateAccepted, text: "旧句"));
        Assert.Equal("正在播放语音", output.Last().Text);
        presenter.OnFrame(Frame(5, ContinuousFrameEventKind.CandidateAccepted, revision: 2, source: 20, text: "新句"));
        presenter.OnVoice(Voice(4, ContinuousVoiceEventKind.SynthesisStarted, revision: 2, source: 20));
        presenter.OnVoice(Voice(5, ContinuousVoiceEventKind.PlaybackStarted, revision: 2, source: 20));
        Assert.Equal("正在播放语音", output.Last().Text);
        count = output.Count;
        presenter.OnVoice(Voice(6, ContinuousVoiceEventKind.PlaybackStarted));
        Assert.Equal(count, output.Count);
    }

    /// <summary>Stop immediately blocking old events and restart allowing real new sessions with the same identity. </summary>
    [Fact]
    public void Stop_and_restart_do_not_leak_old_events_or_permanently_deduplicate()
    {
        var (presenter, output) = Create();
        presenter.OnFrame(Frame(2, ContinuousFrameEventKind.CandidateAccepted, text: "你好"));
        presenter.StopRequested();
        var count = output.Count;
        presenter.OnVoice(Voice(2, ContinuousVoiceEventKind.PlaybackStarted));
        presenter.OnFrame(Frame(3, ContinuousFrameEventKind.CandidateAccepted, text: "迟到"));
        Assert.Equal(count, output.Count);
        presenter.Stopped(); presenter.Stopped();
        Assert.Single(output.Where(item => item.Text == "自动配音已停止"));
        presenter.BeginSession();
        presenter.OnFrame(Frame(1, ContinuousFrameEventKind.Started, revision: 0));
        presenter.OnFrame(Frame(2, ContinuousFrameEventKind.CandidateAccepted, text: "你好"));
        Assert.Equal(2, output.Count(item => item.Text.Contains("OCR ·")));
    }

    /// The <summary> stage only changes once, and the repeated Observed of stable images does not continue to refresh the screen. </summary>
    [Fact]
    public void Repeated_observations_and_voice_stages_are_coalesced()
    {
        var (presenter, output) = Create();
        for (var i = 2; i < 100; i++) presenter.OnFrame(Frame(i, ContinuousFrameEventKind.Observed, inspection: Selected()));
        Assert.Single(output.Where(item => item.Text == "已检测到对白画面"));
        Assert.Single(output.Where(item => item.Text == "等待对白稳定"));
        presenter.OnFrame(Frame(100, ContinuousFrameEventKind.CandidateAccepted, text: "你好"));
        for (var i = 1; i < 100; i++) presenter.OnVoice(Voice(i, ContinuousVoiceEventKind.SynthesisStarted));
        Assert.Single(output.Where(item => item.Text == "正在合成语音"));
    }

    /// <summary>When the first frame Selected immediately expires and the visual version becomes invalid, the actual stage is still waiting for stabilization without repeated notifications. </summary>
    [Fact]
    public void Version_changes_do_not_repeat_an_unchanged_visible_stage()
    {
        var (presenter, output) = Create();
        presenter.OnFrame(Frame(2, ContinuousFrameEventKind.Observed, revision: 0, inspection: Selected()));
        presenter.OnFrame(Frame(3, ContinuousFrameEventKind.Invalidated, revision: 1));
        presenter.OnFrame(Frame(4, ContinuousFrameEventKind.Invalidated, revision: 2));
        Assert.Single(output.Where(item => item.Text == "等待对白稳定"));
    }

    /// <summary>Concise errors do not contain the original path, token or exception stack, and repeated faults are bounded. </summary>
    [Theory]
    [InlineData(VoiceErrorCode.Unreachable, "语音合成服务连接失败，请检查后端")]
    [InlineData(VoiceErrorCode.PlaybackDevice, "音频播放失败，请检查输出设备")]
    public void Errors_are_actionable_and_do_not_render_raw_details(VoiceErrorCode error, string expected)
    {
        var (presenter, output) = Create();
        presenter.OnFrame(Frame(2, ContinuousFrameEventKind.CandidateAccepted, text: "你好"));
        presenter.OnVoice(Voice(1, ContinuousVoiceEventKind.CandidateFailed, error: error));
        presenter.OnVoice(Voice(2, ContinuousVoiceEventKind.CandidateFailed, error: error));
        Assert.Single(output.Where(item => item.Text == expected));
        Assert.DoesNotContain(output, item => item.Text.Contains("secret"));
        Assert.Equal(LogEventLevel.Warning, output.Last().Level);
    }

    /// The <summary>stage and main body switches are independent, and the life cycle and errors are not closed. </summary>
    [Fact]
    public void Release_verbosity_options_keep_lifecycle_and_errors()
    {
        var output = new List<(LogEventLevel Level, string Text)>();
        var presenter = new QuestVoiceOverlayPresenter((level, text) => output.Add((level, text)),
            new QuestVoiceOverlayOptions(ShowStages: false, ShowDialogue: false));
        presenter.BeginSession(); presenter.OnFrame(Frame(1, ContinuousFrameEventKind.Started));
        presenter.OnFrame(Frame(2, ContinuousFrameEventKind.OcrStarted));
        presenter.OnFrame(Frame(3, ContinuousFrameEventKind.CandidateAccepted, text: "私密正文"));
        presenter.ObservationFailed(new OcrException(OcrErrorCode.ModelMissing, "secret path"));
        presenter.StopRequested(); presenter.Stopped();
        Assert.Equal(new[] { "自动配音已启动", "OCR 模型加载失败，请检查模型配置", "自动配音已停止" }, output.Select(item => item.Text));
    }

    /// Actual playback stop faults during the <summary> stop period cannot be swallowed up by ordinary late state filtering. </summary>
    [Fact]
    public void Playback_stop_failure_remains_visible_while_stopping()
    {
        var (presenter, output) = Create();
        presenter.OnFrame(Frame(2, ContinuousFrameEventKind.CandidateAccepted, text: "你好"));
        presenter.StopRequested();
        presenter.OnVoice(Voice(1, ContinuousVoiceEventKind.PlaybackStopFailed, error: VoiceErrorCode.PlaybackDevice));
        Assert.Contains(output, item => item.Text == "音频播放失败，请检查输出设备");
        presenter.Stopped();
        var count = output.Count;
        presenter.OnVoice(Voice(2, ContinuousVoiceEventKind.PlaybackStopFailed, error: VoiceErrorCode.PlaybackDevice));
        Assert.Equal(count, output.Count);
    }

    /// <summary>Line breaks, XML special characters and Unicode long text safety limits, without destroying the original business OCR results. </summary>
    [Fact]
    public void Dialogue_display_is_sanitized_and_bounded_without_mutating_source()
    {
        var (presenter, output) = Create();
        var raw = "<旅行者>&\"\r\n\0\ufffe\uffff" + string.Concat(Enumerable.Repeat("😀", 1000));
        var value = Frame(2, ContinuousFrameEventKind.CandidateAccepted, text: raw);
        presenter.OnFrame(value);
        var display = output.Single(item => item.Text.StartsWith("OCR ·")).Text;
        Assert.Contains("<旅行者>&\"", display);
        Assert.DoesNotContain('\0', display);
        Assert.DoesNotContain('\n', display);
        Assert.DoesNotContain('\ufffe', display);
        Assert.DoesNotContain('\uffff', display);
        Assert.EndsWith("…", display);
        Assert.True(display.EnumerateRunes().Count() < 900);
        Assert.Equal(raw, value.Ocr!.Dialogue);
    }

    /// <summary>The exception object and stack of the real OCR pump error still enter the diagnostic channel, and more than one display string is displayed. </summary>
    [Fact]
    public async Task Ocr_failure_retains_original_exception_in_diagnostic_log()
    {
        var captured = new Events();
        using var logger = new LoggerConfiguration().MinimumLevel.Debug().WriteTo.Sink(captured).CreateLogger();
        await using var fixture = new ContinuousFrameFixture();
        await using var session = new ContinuousFrameSession(ContinuousFrameGateTests.Settings, fixture.Inspect, fixture.Ocr,
            logger: QuestVoiceLog.ForDiagnostic(logger));
        var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.Event += value => { if (value.Kind == ContinuousFrameEventKind.Failed) failed.TrySetResult(); };
        await session.StartAsync();
        for (var i = 1; i <= 3; i++) await session.ObserveAsync(i, TimeSpan.FromMilliseconds(i * 200), new byte[] { 1 });
        var work = await fixture.Ocr.NextAsync();
        var error = new OcrException(OcrErrorCode.Inference, "controlled inference failure");
        work.Result.TrySetException(error);
        await failed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Contains(captured.Items, item => ReferenceEquals(item.Exception, error) && !QuestVoiceLog.IsOverlayVisible(item));
        Assert.False(string.IsNullOrEmpty(error.StackTrace));
    }

    /// <summary>Real synthetic pump failure retains abnormal evidence, and the concise summary does not replace background diagnosis. </summary>
    [Fact]
    public async Task Synthesis_failure_retains_original_exception_in_diagnostic_log()
    {
        var captured = new Events();
        using var logger = new LoggerConfiguration().MinimumLevel.Debug().WriteTo.Sink(captured).CreateLogger();
        await using var fixture = new ContinuousVoiceFixture();
        await fixture.Catalog.WriteAsync();
        await using var session = new ContinuousVoiceSession(fixture.Settings, fixture.Engine, new WavProcessor(),
            fixture.Artifacts, fixture.Player, fixture.Routing, QuestVoiceLog.ForDiagnostic(logger));
        var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.Event += value => { if (value.Kind == ContinuousVoiceEventKind.CandidateFailed) failed.TrySetResult(); };
        await session.StartAsync();
        session.Invalidate(1); session.Offer(ContinuousVoiceFixture.Candidate(1, "test"));
        var work = await fixture.Engine.NextAsync();
        var error = new VoiceException(VoiceErrorCode.Unreachable, "controlled transport failure");
        work.Result.TrySetException(error);
        await failed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Contains(captured.Items, item => ReferenceEquals(item.Exception, error) && !QuestVoiceLog.IsOverlayVisible(item));
        Assert.False(string.IsNullOrEmpty(error.StackTrace));
    }

    /// <summary>When there is no name, only the actual text is displayed; the old cycle cannot be leaked even if the serial number is large. </summary>
    [Fact]
    public void Unknown_speaker_and_stale_epoch_are_handled_without_inventing_identity()
    {
        var (presenter, output) = Create();
        var value = Frame(2, ContinuousFrameEventKind.CandidateAccepted, revision: 4, epoch: 1, text: "实际正文");
        presenter.OnFrame(value with { Ocr = value.Ocr! with { Speaker = null } });
        Assert.Equal("OCR · 实际正文", output.Last().Text);
        var count = output.Count;
        presenter.OnFrame(Frame(100, ContinuousFrameEventKind.CandidateAccepted, revision: 100, epoch: 0, text: "旧周期"));
        presenter.OnVoice(Voice(100, ContinuousVoiceEventKind.SynthesisStarted, revision: 100, epoch: 0));
        Assert.Equal(count, output.Count);
    }

    /// <summary>Create a one-wheel adapter that has actually started. </summary>
    private static (QuestVoiceOverlayPresenter, List<(LogEventLevel Level, string Text)>) Create()
    {
        var output = new List<(LogEventLevel Level, string Text)>();
        var presenter = new QuestVoiceOverlayPresenter((level, text) => output.Add((level, text)));
        presenter.BeginSession(); presenter.OnFrame(Frame(1, ContinuousFrameEventKind.Started, revision: 0));
        return (presenter, output);
    }

    /// <summary>Construct real contract events instead of parsing log strings. </summary>
    private static ContinuousFrameEvent Frame(long sequence, ContinuousFrameEventKind kind, long revision = 1,
        long epoch = 0, long source = 10, string? text = null, ContinuousFrameInspection? inspection = null)
        => new(sequence, TimeSpan.Zero, kind, revision, epoch, source, TimeSpan.Zero, "hash",
            Inspection: inspection, Ocr: text is null ? null : new ImageOcrResult(1, 1, new(1, 1, []), [], "派蒙", text,
                new("model", "CPU"), DateTimeOffset.Now, DateTimeOffset.Now));

    /// <summary>Dubbing events carry official candidate status and should only be entered into the file for detailed breakdowns. </summary>
    private static ContinuousVoiceEvent Voice(long sequence, ContinuousVoiceEventKind kind, long revision = 1,
        long epoch = 0, long source = 10, VoiceErrorCode? error = null, long? generation = null)
        => new(sequence, TimeSpan.Zero, kind, generation ?? revision, epoch, source,
            new(new(revision, epoch, source, TimeSpan.Zero, "hash", "layout", "派蒙", SpeakerNameStatus.Accepted, "正文", generation)),
            "secret token or stack", error);

    /// <summary>Only the actual Selected event indicates that the dialogue screen has been detected. </summary>
    private static ContinuousFrameInspection Selected() => new(new("hash", 1, 1),
        new(new(SceneDecisionKind.Selected, "layout", "reason", "version", "hash", new Dictionary<string, double>()), null), null);

    /// <summary>The test receiving end only collects actual Serilog events and does not replace WPF behavioral testing. </summary>
    private sealed class Events : ILogEventSink
    {
        /// <summary>Saves the actual received event for assertion. </summary>
        public List<LogEvent> Items { get; } = [];
        /// <summary>Normal Serilog delivery boundary. </summary>
        public void Emit(LogEvent logEvent) => Items.Add(logEvent);
    }
}
