using Microsoft.Extensions.Logging;
using BetterGenshinImpact.Core.Recognition.ONNX;
using BetterGenshinImpact.Core.Recognition.OCR.Paddle;

namespace BetterGenshinImpact.Core.Recognition.OCR;

/// <summary>
/// The built-in PP-OCRv6 model is the default implementation of OCR pluggable capabilities. Models in other versions and languages ​​are provided by plug-ins.
/// </summary>
/// <param name="sessions">Binds the session factory for the current inference runtime. </param>
/// <param name="logger">Inference backend routing and assembly logs (DI injection). </param>
[PluggableImpl("ppocr_v6", "PP-OCRv6", IsDefault = true, Description = "Model built into the main program.")]
public sealed class PpOcrV6Service(BgiOnnxSessionFactory sessions, ILogger? logger = null)
    : PaddleOcrService(sessions, PaddleOcrService.PaddleOcrModelType.V6, logger);
