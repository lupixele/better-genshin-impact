using BetterGenshinImpact.Core.Recognition.ONNX;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using System;
using System.IO;
using System.Linq;

namespace BetterGenshinImpact.GameTask.AutoSkip.Audio;

internal sealed class SileroVadDetector : IDisposable
{
    public const int SampleRate = 16000;
    public const int FrameSampleCount = 512;

    /// <summary>
    /// The model requires each frame to additionally splice the context samples from the end of the previous frame, which is 64 points at 16kHz.
    /// So the actual input length is 576, and missing context significantly corrupts the model output.
    /// </summary>
    private const int ContextSampleCount = 64;

    private const int StatePlaneCount = 2;
    private const int StateBatchCount = 1;
    private const int StateSize = 128;
    private readonly InferenceSession _session;
    private readonly float[] _state = new float[StatePlaneCount * StateBatchCount * StateSize];
    private readonly float[] _context = new float[ContextSampleCount];
    private readonly float[] _input = new float[ContextSampleCount + FrameSampleCount];
    private readonly long[] _sampleRate = [SampleRate];

    public SileroVadDetector()
    {
        var modelPath = BgiOnnxModel.SileroVad.ModalPath;
        if (!File.Exists(modelPath))
        {
            throw new FileNotFoundException("Silero VAD model file does not exist", modelPath);
        }

        _session = BgiOnnxFactory.CreateCpuOnlyInferenceSession(BgiOnnxModel.SileroVad, ConfigureSessionOptions);
    }

    public void Reset()
    {
        Array.Clear(_state);
        Array.Clear(_context);
    }

    public float Predict(float[] samples)
    {
        if (samples.Length != FrameSampleCount)
        {
            throw new ArgumentException($"Silero VAD requires {FrameSampleCount} sample points", nameof(samples));
        }

        Array.Copy(_context, 0, _input, 0, ContextSampleCount);
        Array.Copy(samples, 0, _input, ContextSampleCount, FrameSampleCount);
        Array.Copy(_input, FrameSampleCount, _context, 0, ContextSampleCount);

        var inputTensor = new DenseTensor<float>(_input, [1, _input.Length]);
        var stateTensor = new DenseTensor<float>(_state, [StatePlaneCount, StateBatchCount, StateSize]);
        var sampleRateTensor = new DenseTensor<long>(_sampleRate, Array.Empty<int>());

        using var results = _session.Run(
        [
            NamedOnnxValue.CreateFromTensor("input", inputTensor),
            NamedOnnxValue.CreateFromTensor("state", stateTensor),
            NamedOnnxValue.CreateFromTensor("sr", sampleRateTensor)
        ]);

        var probability = results.First(x => x.Name == "output").AsEnumerable<float>().FirstOrDefault();
        var nextState = results.First(x => x.Name == "stateN").AsEnumerable<float>();
        var index = 0;
        foreach (var value in nextState)
        {
            if (index >= _state.Length)
            {
                break;
            }

            _state[index++] = value;
        }

        return Math.Clamp(probability, 0f, 1f);
    }

    public void Dispose()
    {
        _session.Dispose();
    }

    private static void ConfigureSessionOptions(SessionOptions options)
    {
        options.ExecutionMode = ExecutionMode.ORT_SEQUENTIAL;
        options.GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_BASIC;
        options.InterOpNumThreads = 1;
        options.IntraOpNumThreads = 1;
    }
}
