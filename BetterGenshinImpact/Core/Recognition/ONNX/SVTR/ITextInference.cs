using OpenCvSharp;

namespace BetterGenshinImpact.Core.Recognition.ONNX.SVTR;

/// <summary>
///     Text recognition reasoning (SVTR network)
/// </summary>
public interface ITextInference
{
    public string Inference(Mat mat);
}
