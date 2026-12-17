using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using BetterGenshinImpact.Core.Config;

namespace BetterGenshinImpact.Core.Recognition.Ncnn;

/// <summary>
///     Read-only diagnostic detection of settings page: Load dynamically shaped OCR det/rec model (det_dyn/rec_dyn) according to current tuning parameters,
///     Reports real input/output blob names and the output shape of a real inference.
///     Once the session is used up, it will be destroyed and will not enter the business session pool, nor will the saved settings be modified.
/// </summary>
internal static class NcnnBlobProbe
{
    /// The model heights of <summary> and <c>NcnnRec</c> are consistent (pnnx fixed height). </summary>
    private const int RecHeight = 48;

    /// <summary>Representative size of detection input: The dynamic model accepts any legal shape and takes commonly used values ​​to shorten time consumption. </summary>
    private const int ProbeDetSide = 320;
    private const int ProbeRecWidth = 320;

    public static string Describe(string? shimPath, string modelDir, NcnnTuningSettings detTuning,
        NcnnTuningSettings recTuning, int gpuIndex)
    {
        NcnnShim shim;
        try
        {
            shim = string.IsNullOrEmpty(shimPath) ? new NcnnShim() : new NcnnShim(shimPath);
        }
        catch (Exception e)
        {
            return "ncnn_shim.dll failed to load:" + e.Message;
        }

        using (shim)
        {
            var builder = new StringBuilder();
            Append(builder, shim, modelDir, "OCR detection", "det_dyn", ProbeDetSide, ProbeDetSide, detTuning, gpuIndex);
            Append(builder, shim, modelDir, "OCR recognition", "rec_dyn", ProbeRecWidth, RecHeight, recTuning, gpuIndex);
            return builder.ToString().TrimEnd();
        }
    }

    private static void Append(StringBuilder builder, NcnnShim shim, string modelDir, string label, string stem,
        int width, int height, NcnnTuningSettings tuning, int gpuIndex)
    {
        var paramPath = Path.Combine(modelDir, stem + ".param");
        var modelPath = Path.Combine(modelDir, stem + ".bin");
        if (!File.Exists(paramPath) || !File.Exists(modelPath))
        {
            builder.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{label}: The product is missing ({stem})"));
            return;
        }

        nint handle;
        try
        {
            handle = shim.Create(tuning.ToNetOptions(paramPath, modelPath, gpuIndex));
        }
        catch (Exception e)
        {
            builder.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{label}: Loading failed ({stem}) {e.Message}"));
            return;
        }

        if (handle == nint.Zero)
        {
            builder.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{label}: Loading failed ({stem}), shim returns an empty session"));
            return;
        }

        try
        {
            var inputs = shim.QueryInputBlobs(handle);
            var outputs = shim.QueryOutputBlobs(handle);
            builder.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{label}（{stem}）"));
            builder.AppendLine("Input blob:" + Join(inputs) +
                string.Create(CultureInfo.InvariantCulture, $"· Shape 3×{height}×{width}"));
            builder.AppendLine("Output blob:" + Join(outputs));
            if (inputs.Length == 0 || outputs.Length == 0) return;

            // Zero input is just to get the shape: the numerical results are meaningless, and the fixed shape of the model ensures that the dimensions will not change due to content.
            var zeros = new float[3 * width * height];
            var results = shim.InferEx(handle, [NcnnInput.FromFloat(inputs[0], zeros, width, height, 3)], [outputs[0]]);
            if (results.Count == 0)
            {
                builder.AppendLine("Actual output: No tensor returned");
                return;
            }

            var info = results[0].Info;
            builder.AppendLine("Actual output shape:" + info.Describe(results[0].Data.Length));
        }
        catch (Exception e)
        {
            builder.AppendLine("Detection failed:" + e.Message);
        }
        finally
        {
            shim.Destroy(handle);
        }
    }

    private static string Join(IReadOnlyList<string> names)
        => names.Count == 0 ? "(none)" : string.Join(" / ", names);
}
