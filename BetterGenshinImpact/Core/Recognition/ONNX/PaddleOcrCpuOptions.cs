using System;

namespace BetterGenshinImpact.Core.Recognition.ONNX;

public enum PaddleOcrCpuMode
{
    FollowGlobal = 0,
    RuntimeAuto = 1,
    GameplayPriority = 2,
    Custom = 3
}

public sealed record PaddleOcrCpuThreadOptions(int IntraOpThreads, int InterOpThreads, bool ParallelExecution, bool AllowSpinning);

/// <summary>Freeze user settings, detection and identification sessions share the same parameter source, but calculate the number of threads within the operator separately. </summary>
public sealed record PaddleOcrCpuOptions
{
    public PaddleOcrCpuMode Mode { get; init; } = PaddleOcrCpuMode.GameplayPriority;
    public int DetectionThreads { get; init; } = Math.Min(2, Environment.ProcessorCount);
    public int RecognitionThreads { get; init; } = Math.Min(2, Environment.ProcessorCount);
    public int InterOpThreads { get; init; } = 1;
    public bool ParallelExecution { get; init; }
    public bool AllowSpinning { get; init; } = true;

    public bool IsValid => Enum.IsDefined(Mode)
        && DetectionThreads >= 0 && DetectionThreads <= Environment.ProcessorCount
        && RecognitionThreads >= 0 && RecognitionThreads <= Environment.ProcessorCount
        && InterOpThreads >= 0 && InterOpThreads <= Environment.ProcessorCount;

    public PaddleOcrCpuOptions Normalize() => this with
    {
        Mode = Enum.IsDefined(Mode) ? Mode : PaddleOcrCpuMode.GameplayPriority,
        DetectionThreads = Math.Clamp(DetectionThreads, 0, Environment.ProcessorCount),
        RecognitionThreads = Math.Clamp(RecognitionThreads, 0, Environment.ProcessorCount),
        InterOpThreads = Math.Clamp(InterOpThreads, 0, Environment.ProcessorCount)
    };

    public PaddleOcrCpuThreadOptions? Resolve(bool detection, int? processorCount = null)
    {
        var count = Math.Max(1, processorCount ?? Environment.ProcessorCount);
        var intraOp = Mode switch
        {
            // PR #3722: Use half the threads for Det and a quarter for Rec and limit it to 2~4.
            // When there are fewer than two available logical processors, threads cannot be over-created to meet the lower limit.
            PaddleOcrCpuMode.GameplayPriority => detection ? Math.Clamp(count / 2, Math.Min(2, count), count)
                : Math.Clamp(count / 4, Math.Min(2, count), Math.Min(4, count)),
            PaddleOcrCpuMode.Custom => Math.Clamp(detection ? DetectionThreads : RecognitionThreads, 0, count),
            _ => -1
        };
        if (intraOp < 0) return null;
        var parallel = Mode == PaddleOcrCpuMode.Custom && ParallelExecution;
        return new(intraOp, parallel ? Math.Clamp(InterOpThreads, 0, count) : 1, parallel, AllowSpinning);
    }

    public string Describe(int inheritedThreads)
    {
        static string Threads(int count) => count == 0 ? "Automatic (ORT default)" : count.ToString();
        if (Mode == PaddleOcrCpuMode.RuntimeAuto) return "OCR is automatically scheduled using ONNX Runtime";
        var det = Resolve(true);
        var rec = Resolve(false);
        if (det == null || rec == null) return $"OCR follows global thread setting: {Threads(inheritedThreads)}";
        var mode = Mode == PaddleOcrCpuMode.GameplayPriority ? "Game smoothness priority" : "Custom settings";
        return $"OCR {mode}· Text detection{Threads(det.IntraOpThreads)} / 文字识别 {Threads(rec.IntraOpThreads)} · "
            + (det.ParallelExecution ? $"Node parallelism {Threads(det.InterOpThreads)}" : "Nodes are executed sequentially")
            + $"· Spin{(det.AllowSpinning ? "turn on" : "Close")}";
    }

    // Keep old signatures when following global settings to avoid adding default parameters that invalidate existing device verification.
    internal string SignatureSuffix => Mode switch
    {
        PaddleOcrCpuMode.FollowGlobal => "",
        PaddleOcrCpuMode.RuntimeAuto => $"|PPOCR-CPU-v1|{(int)Mode}",
        PaddleOcrCpuMode.GameplayPriority => $"|PPOCR-CPU-v1|{(int)Mode}|{AllowSpinning}",
        _ => $"|PPOCR-CPU-v1|{(int)Mode}|{DetectionThreads}|{RecognitionThreads}|{InterOpThreads}|{ParallelExecution}|{AllowSpinning}"
    };
}
