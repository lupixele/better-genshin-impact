using System;
using BetterGenshinImpact.Core.Recognition.ONNX;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.Core.Config;

/// <summary>OCR Independent thread settings for pure CPU inference, using the game smoothness priority scheme by default. </summary>
public partial class PaddleOcrCpuConfig : ObservableObject
{
    [ObservableProperty] private PaddleOcrCpuMode _mode = PaddleOcrCpuMode.GameplayPriority;
    [ObservableProperty] private int _detectionThreads = Math.Min(2, Environment.ProcessorCount);
    [ObservableProperty] private int _recognitionThreads = Math.Min(2, Environment.ProcessorCount);
    [ObservableProperty] private int _interOpThreads = 1;
    [ObservableProperty] private bool _parallelExecution;
    [ObservableProperty] private bool _allowSpinning = true;

    public PaddleOcrCpuOptions ToOptions() => new()
    {
        Mode = Mode, DetectionThreads = DetectionThreads, RecognitionThreads = RecognitionThreads,
        InterOpThreads = InterOpThreads, ParallelExecution = ParallelExecution, AllowSpinning = AllowSpinning
    };

    public static PaddleOcrCpuConfig FromOptions(PaddleOcrCpuOptions options) => new()
    {
        Mode = options.Mode, DetectionThreads = options.DetectionThreads, RecognitionThreads = options.RecognitionThreads,
        InterOpThreads = options.InterOpThreads, ParallelExecution = options.ParallelExecution, AllowSpinning = options.AllowSpinning
    };
}
