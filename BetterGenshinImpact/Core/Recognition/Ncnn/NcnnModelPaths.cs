using System;
using System.IO;
using System.Linq;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition.ONNX;

namespace BetterGenshinImpact.Core.Recognition.Ncnn;

/// <summary>
///     Unified path parsing for ncnn models (.param/.bin).
///     The model is distributed by "ncnn model resource plug-in" (id = ncnn_models). After installation, it is located at
///     <c>Plugins/ncnn_models/Models/&lt;Category&gt;/Ncnn/</c>; Fall back to the old one when the plug-in is not installed
///     <c>Assets/Model/&lt;Category&gt;/Ncnn/</c> (compatible with development period/old layout).
/// </summary>
/// <remarks>
///     Whether the plug-in is enabled or not does not affect model reading - this class only checks whether the file exists and has nothing to do with the pluggable mechanism of the plug-in system.
///     All ncnn backends and diagnostic codes are taken from this directory to avoid path constants being scattered.
/// </remarks>
public static class NcnnModelPaths
{
    /// <summary>ncnn The identifier of the model resource plug-in (also the name of the installation directory). </summary>
    public const string PluginId = "ncnn_models";

    /// <summary>The model root directory in the plug-in (relative to the startup directory). </summary>
    private static readonly string PluginModelsRoot = Path.Combine("Plugins", PluginId, "Models");

    /// <summary>The category directory name of the OCR model in the plug-in. </summary>
    private const string OcrCategory = "PaddleOCR";

    /// <summary>
    ///     OCR model directory (det_dyn/rec_dyn). Prioritize the plug-in directory and fall back to the old asset directory.
    /// </summary>
    public static string OcrModelDirectory => Resolve(OcrCategory, @"Assets\Model\PaddleOCR\Ncnn");

    /// <summary>
    ///     Get the corresponding ncnn directory according to the ONNX model. From ONNX relative path
    ///     <c>Assets\Model\&lt;Category&gt;\&lt;stem&gt;.onnx</c> Extract the category, give priority to the plug-in directory, and fall back to the Ncnn subdirectory of the same directory.
    /// </summary>
    public static string YoloModelDirectory(BgiOnnxModel model)
    {
        var category = ExtractCategory(model.ModelRelativePath);
        var legacy = Path.Combine(Path.GetDirectoryName(model.ModalPath) ?? ".", "Ncnn");
        return category is null ? legacy : Resolve(category, legacy);
    }

    /// <summary>
    ///     Parse the ncnn directory of a certain category: use the plug-in when the plug-in directory contains .param/.bin, otherwise it will fall back to the old directory.
    ///     Use "the directory exists and has any .param" to determine whether the plug-in has installed this category to avoid misjudgment of empty directories.
    /// </summary>
    private static string Resolve(string category, string legacyRelative)
    {
        var pluginDir = Global.Absolute(Path.Combine(PluginModelsRoot, category, "Ncnn"));
        if (HasParamFiles(pluginDir)) return pluginDir;
        return Global.Absolute(legacyRelative);
    }

    private static bool HasParamFiles(string directory)
    {
        if (!Directory.Exists(directory)) return false;
        try
        {
            return Directory.EnumerateFiles(directory, "*.param", SearchOption.TopDirectoryOnly).Any();
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    ///     Extract the category segment (the first segment after Model) from the relative path <c>Assets\Model\&lt;Category&gt;\...</c>.
    ///     Compatible with / and \ delimiters; returns null if convention is not met (caller falls back to old logic).
    /// </summary>
    private static string? ExtractCategory(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath)) return null;
        var segments = relativePath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < segments.Length - 1; i++)
        {
            if (string.Equals(segments[i], "Model", StringComparison.OrdinalIgnoreCase))
                return segments[i + 1];
        }

        return null;
    }
}
