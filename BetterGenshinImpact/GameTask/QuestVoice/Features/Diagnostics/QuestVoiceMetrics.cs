using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace BetterGenshinImpact.GameTask.QuestVoice.Features.Diagnostics;

/// <summary>Current round count/total duration/maximum duration; only allocated during snapshot, no dialogue or asset path is recorded. </summary>
public sealed class QuestVoiceMetrics
{
    /// <summary>Atomic counting at each stage. </summary>
    private readonly long[] _counts = new long[Enum.GetValues<QuestVoiceMetric>().Length];
    /// <summary> Accumulated Stopwatch ticks in each stage. </summary>
    private readonly long[] _ticks = new long[Enum.GetValues<QuestVoiceMetric>().Length];
    /// <summary>Maximum Stopwatch ticks in each stage. </summary>
    private readonly long[] _maximum = new long[Enum.GetValues<QuestVoiceMetric>().Length];
    /// <summary>Record the completion of a stage, and only count when elapsedTicks is 0. </summary>
    public void Record(QuestVoiceMetric metric, long elapsedTicks = 0)
    {
        var index = (int)metric;
        Interlocked.Increment(ref _counts[index]); Interlocked.Add(ref _ticks[index], elapsedTicks);
        var previous = Volatile.Read(ref _maximum[index]);
        while (elapsedTicks > previous)
        {
            var observed = Interlocked.CompareExchange(ref _maximum[index], elapsedTicks, previous);
            if (observed == previous) break;
            previous = observed;
        }
    }
    /// <summary> Low-frequency approximate time snapshot; the final value after stopping emptying. </summary>
    public IReadOnlyDictionary<QuestVoiceMetric, QuestVoiceMeasurement> Snapshot()
    {
        var result = new Dictionary<QuestVoiceMetric, QuestVoiceMeasurement>();
        foreach (var metric in Enum.GetValues<QuestVoiceMetric>())
        {
            var index = (int)metric;
            result[metric] = new(Volatile.Read(ref _counts[index]),
                Volatile.Read(ref _ticks[index]) * 1000d / Stopwatch.Frequency,
                Volatile.Read(ref _maximum[index]) * 1000d / Stopwatch.Frequency);
        }
        return result;
    }
}
/// <summary>Count is the boundary number, the duration is in milliseconds, and does not represent the GPU kernel duration. </summary>
public sealed record QuestVoiceMeasurement(long Count, double TotalMilliseconds, double MaximumMilliseconds);
/// <summary>Only tests the existing boundaries and does not change the scheduling and inference parameters. </summary>
public enum QuestVoiceMetric
{
    /// <summary>The callback sent by the host to the dubbing after successful capture. </summary>
    ReceivedFrame,
    /// <summary>Busy or the sampling interval has not expired. </summary>
    FilteredFrame,
    /// Copy within <summary>Tick. </summary>
    Clone,
    /// <summary>Background BMP encoding. </summary>
    Encode,
    /// <summary>Main interface/dialogue template check. </summary>
    ExitEvidence,
    /// <summary>Scene and signature checking. </summary>
    Inspection,
    /// <summary>OCR candidate single slot waiting. </summary>
    OcrQueue,
    /// <summary>Entire batch OCR. </summary>
    OcrBatch,
    /// <summary>Decoding and pre-cropping processing. </summary>
    Preprocess,
    /// <summary>Global OCR inference wall clock, including waiting for global inference lock, CPU and execution provider scheduling. </summary>
    NativeRun,
    /// <summary>OCR Cancellation during queuing or inference. </summary>
    Cancelled
}
