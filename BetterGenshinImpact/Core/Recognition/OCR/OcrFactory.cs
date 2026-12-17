using BetterGenshinImpact.Core.Plugins.Pluggables;
using BetterGenshinImpact.Core.Recognition.ONNX;

namespace BetterGenshinImpact.Core.Recognition.OCR;

/// <summary>
/// Facade for global OCR. OCR has been changed to be pluggable (see Docs/design/plugin-system.md section 17):
/// The actual model used is determined by the selection in "OCR Configuration" on the settings page (the same selection is displayed in "Function Selection" on the plug-in page),
/// The default is the built-in PP-OCRv6. After switching, the new model will be used the next time it is called.
/// </summary>
/// <remarks>
/// The OCR factory cannot be instantiated directly, please use App.ServiceProvider to obtain an instance or use <see cref="Paddle"/> directly.
/// </remarks>
public class OcrFactory
{
    // public static IOcrService Media = Create(OcrEngineTypes.Media);

    /// <summary>
    /// Pluggable capabilities registry, used to read the current selection and create standalone instances.
    /// </summary>
    private readonly PluggableRegistry _registry;

    /// <summary>
    /// Create an OCR facade.
    /// </summary>
    /// <param name="ocr">OCR pluggable agent. </param>
    /// <param name="registry">Pluggable capability registry. </param>
    public OcrFactory(IOcrService ocr, PluggableRegistry registry)
    {
        PaddleOcr = ocr;
        _registry = registry;
    }

    /// <summary>
    /// Global OCR. The name follows the old version, and the actual model is determined by the selection in "OCR Configuration".
    /// </summary>
    public static IOcrService Paddle => Pluggable.Get<IOcrService>();

    /// <summary>
    /// Global OCR agent, long-term unchanged. The caller can save it in a field and won't get the released instance when switching models.
    /// </summary>
    public IOcrService PaddleOcr { get; }

    /// <summary>
    /// The name of the OCR model currently in use, for diagnostic display.
    /// </summary>
    public string ActiveModelName => _registry.GetSelection<IOcrService>().Effective.DisplayName;

    /// <summary>
    /// Create an independent OCR instance according to the current selection, without affecting the global OCR, for inference verification and speed testing. The caller is responsible for release.
    /// </summary>
    /// <param name="sessions">Bind the session factory of the inference runtime to be verified. </param>
    public IOcrService CreateDetached(BgiOnnxSessionFactory sessions) => _registry.CreateDetached<IOcrService>([sessions]);
}
