using System;
using System.Linq;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace BetterGenshinImpact.Core.Recognition.OCR.Paddle;

/// <summary>
///     Inference session abstraction of OCR detection/recognition model (one of the points of plug-inization of the inference backend):
///     As long as any backend provides this interface, it can reuse all pre-processing and post-processing of Det / Rec, only the session implementation is different.
///     The implementer is responsible for the explanation of thread safety semantics: Det/Rec has its own session lock, and there is no need to lock it inside Run.
/// </summary>
internal interface IOcrInferenceSession : IDisposable
{
    /// <summary>Model input node name. </summary>
    string InputName { get; }

    /// <summary>Run an inference and return a copy of the shape and data of each output in the order of the output nodes (data must be copied out within the lock under DML release semantics). </summary>
    OcrInferenceResult[] Run(Tensor<float> input);
}

/// <summary>A copy of the shape and data of a single output tensor. </summary>
internal sealed record OcrInferenceResult(int[] Shape, float[] Data);

/// <summary>ONNX Runtime Session Adapter: Det/Rec native path (contains execution providers such as OpenVINO). </summary>
internal sealed class OrtOcrInferenceSession(InferenceSession session) : IOcrInferenceSession
{
    public string InputName { get; } = session.InputNames[0];

    /// <summary>Confirm batch input and CTC output using the metadata of the created session without additional model loading. </summary>
    internal bool SupportsBatch(int modelHeight)
    {
        var input = session.InputMetadata[InputName];
        var output = session.OutputMetadata[session.OutputNames[0]];
        return session.InputMetadata.Count == 1 && input.IsTensor && output.IsTensor
            && HasBatchContract(input.ElementType, input.Dimensions, output.ElementType, output.Dimensions, modelHeight);
    }

    /// <summary>Requires float32 dynamic NCHW input and dynamic batch 3D CTC probability output. </summary>
    internal static bool HasBatchContract(Type inputType, int[] inputShape, Type outputType, int[] outputShape, int modelHeight)
        => inputType == typeof(float) && outputType == typeof(float)
            && inputShape is [< 0, 3, var height, < 0] && height == modelHeight
            && outputShape is [< 0, _, > 1];

    public OcrInferenceResult[] Run(Tensor<float> input)
    {
        using IDisposableReadOnlyCollection<DisposableNamedOnnxValue> results =
            session.Run([NamedOnnxValue.CreateFromTensor(InputName, input)]);
        return results.Select(value =>
        {
            var tensor = value.AsTensor<float>();
            return new OcrInferenceResult(tensor.Dimensions.ToArray(), tensor.ToArray());
        }).ToArray();
    }

    public void Dispose() => session.Dispose();
}
