using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using BetterGenshinImpact.Core.Config;

namespace BetterGenshinImpact.Core.Recognition.ONNX;

/// <summary>
/// Registered ONNX model. Compile cache (TensorRT/OpenVINO execution provider) by <see cref="ResolvedInferenceRuntime.GetCachePath"/>
/// The model content and runtime fingerprint are placed in Data/Cache/Inference, and the model itself no longer holds a cache directory.
/// </summary>
public class BgiOnnxModel
{
    private static readonly List<BgiOnnxModel> RegisteredModels = [];
    public string Name { get; private init; }
    public string ModelRelativePath { get; private init; }
    public string ModalPath => Global.Absolute(ModelRelativePath);

    #region 模型注册

    // The model is registered here, which facilitates operations such as model warm-up and cache management in advance to avoid conflicts.
    // Although hard coding is not so elegant, I haven't thought of any good solution.
    /// <summary>
    /// yap text recognition
    /// </summary>
    public static readonly BgiOnnxModel YapModelTraining =
        Register("YapModelTraining", @"Assets\Model\Yap\model_training.onnx");

    /// <summary>
    /// fishing model
    /// </summary>
    public static readonly BgiOnnxModel BgiFish = Register("BgiFish", @"Assets\Model\Fish\bgi_fish.onnx");

    /// <summary>
    /// Ancient tree in the secret realm
    /// </summary>
    public static readonly BgiOnnxModel BgiTree = Register("BgiTree", @"Assets\Model\Domain\bgi_tree.onnx");

    /// <summary>
    /// Large world model for picking up things etc.
    /// </summary>
    public static readonly BgiOnnxModel BgiWorld = Register("BgiWorld", @"Assets\Model\World\bgi_world.onnx");

    /// <summary>
    /// Mineral identification model
    /// </summary>
    public static readonly BgiOnnxModel BgiMine = Register("BgiMine", @"Assets\Model\Mine\bgi_mine.onnx");

    /// <summary>
    /// role identification
    /// </summary>
    public static readonly BgiOnnxModel BgiAvatarSide =
        Register("BgiAvatarSide", @"Assets\Model\Common\avatar_side_classify_sim.onnx");

    /// <summary>
    /// Q skill cooling classification model
    /// </summary>
    public static readonly BgiOnnxModel BgiQClassify =
        Register("BgiQClassify", @"Assets\Model\Common\q_classify_sim.onnx");

    /// <summary>
    /// E-Skills Readiness Classification Model
    /// </summary>
    public static readonly BgiOnnxModel BgiEClassify =
        Register("BgiEClassify", @"Assets\Model\Common\e_classify_sim.onnx");

    /// <summary>
    /// Team configuration role avatar recognition model
    /// </summary>
    public static readonly BgiOnnxModel AvatarGridIcon =
        Register("AvatarGridIcon", @"Assets\Model\AvatarGridIcon\avatar.onnx");

    /// <summary>
    /// Item grid icon recognition model, fixed CPU usage.
    /// </summary>
    public static readonly BgiOnnxModel GridIcon =
        Register("GridIcon", @"Assets\Model\Item\gridIcon.onnx");

    /// <summary>
    /// Item icon recognition model, fixed CPU usage.
    /// </summary>
    public static readonly BgiOnnxModel ItemIcon =
        Register("ItemIcon", @"Assets\Model\ItemV2\item.onnx");

    /// <summary>
    /// Small map area classification model, fixed use of CPU. Updated in pairs with minimap_routes.json.
    /// </summary>
    public static readonly BgiOnnxModel MiniMapClassify =
        Register("MiniMapClassify", @"Assets\Model\Map\minimap_classify.onnx");

    /// <summary>
    /// Silero human voice detection model
    /// </summary>
    public static readonly BgiOnnxModel SileroVad =
        Register("SileroVad", @"Assets\Model\Vad\silero_vad.onnx");

    // PaddleOCR V4, V5 and multi-language models have been moved into plug-ins (bettergi-plugins repository), and only V6 is built-in in the main program

    /// <summary>
    /// paddleOCR V6 detection model
    /// </summary>
    public static readonly BgiOnnxModel PaddleOcrDetV6 =
        Register("PpOcrDetV6", @"Assets\Model\PaddleOCR\Det\V6\PP-OCRv6_small_det_infer\slim.onnx");

    /// <summary>
    /// paddleOCR V6 recognition model
    /// </summary>
    public static readonly BgiOnnxModel PaddleOcrRecV6 =
        Register("PpOcrRecV6", @"Assets\Model\PaddleOCR\Rec\V6\PP-OCRv6_small_rec_infer\slim.onnx");

    #endregion

    public BgiOnnxModel(string name, string modelRelativePath)
    {
        Name = name;
        ModelRelativePath = modelRelativePath;
    }

    public static bool IsModelExist(BgiOnnxModel model)
    {
        return File.Exists(model.ModalPath);
    }


    /// <summary>
    /// Get all registered model files
    /// </summary>
    /// <returns></returns>
    public static ImmutableList<BgiOnnxModel> GetAll()
    {
        return RegisteredModels.ToImmutableList();
    }

    private static BgiOnnxModel Register(string name, string modelRelativePath)
    {
        var model = new BgiOnnxModel(name, modelRelativePath);
        RegisteredModels.Add(model);
        return model;
    }
}
