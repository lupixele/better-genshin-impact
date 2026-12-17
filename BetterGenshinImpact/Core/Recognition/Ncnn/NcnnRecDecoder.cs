using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using BetterGenshinImpact.Core.Recognition.OCR;

namespace BetterGenshinImpact.Core.Recognition.Ncnn;

/// <summary>
///     Output shape parsing and CTC greedy decoding of ncnn rec: pure function extracted from <c>NcnnRec</c>,
///     It has the same semantics as ONNX Rec.DecodeOne, but is independent to facilitate single test coverage without native dependencies.
/// </summary>
internal static class NcnnRecDecoder
{
    /// <summary>rec Backbone downsampling ratio: output time step = input width / 8. </summary>
    private const int Downsample = 8;

    /// <summary>
    ///     Parse the output shape: give priority to w/h/c returned by shim (after fp32 unpacked),
    ///     For old DLLs or when there is no meta-information, it is inferred based on "time step = bucket width / 8 rounded up".
    /// </summary>
    public static (int CharCount, int LabelCount) ResolveOutputShape(NcnnTensorInfo? info, int count, int width)
    {
        if (info != null)
        {
            // 2D output (normal for dynamic width models): w = number of categories, h = time step
            if (info.Dims == 2 && info.Width > 1 && info.Height > 0 && (long)info.Width * info.Height == count)
                return (info.Height, info.Width);

            var labels = info.Channels > 0 ? info.Channels : 0;
            var steps = info.Width > 0 ? info.Width : 0;
            if (labels > 1 && steps > 0 && steps * labels == count) return (steps, labels);

            var fallbackSteps = Math.Max(1, (int)Math.Ceiling(width / (double)Downsample));
            if (labels > 1 && count % labels == 0 && count / labels > 0) return (count / labels, labels);
            if (count % fallbackSteps == 0) return (fallbackSteps, count / fallbackSteps);

            throw new InvalidOperationException(
                $"ncnn rec output dimension exception: {info.Describe(count)} (bucket width {width})");
        }

        var charCount = Math.Max(1, (int)Math.Ceiling(width / (double)Downsample));
        if (count % charCount != 0)
            throw new InvalidOperationException($"ncnn rec output dimension exception: {count} is not divisible by {charCount}");
        return (charCount, count / charCount);
    }

    /// <summary>CTC Greedy decoding of a single line: take the minimum index in parallel, remove duplicates by continuous repetition, 0 is blank; the score is the average of hit characters. </summary>
    public static OcrRecognizerResult Decode(float[] data, int charCount, int labelCount, IReadOnlyList<string> labels)
    {
        System.Text.StringBuilder sb = new();
        var lastIndex = 0;
        float score = 0;
        for (var n = 0; n < charCount; ++n)
        {
            // Finding argmax for labelCount (the dictionary can reach tens of thousands) at each time step is the main cost of decoding.
            // Replace element-wise scalar comparisons with two passes of SIMD (reducing to the maximum first and then locating the first hit).
            var (maxVal, maxIndex) = ArgMax(data.AsSpan(n * labelCount, labelCount));

            if (maxIndex > 0 && !(n > 0 && maxIndex == lastIndex))
            {
                score += maxVal;
                sb.Append(GetLabel(maxIndex, labels));
            }

            lastIndex = maxIndex;
        }

        var text = sb.ToString();
        return new OcrRecognizerResult(text, text.Length > 0 ? score / text.Length : 0);
    }

    /// <summary>
    ///     Line argmax: The first pass vectorizes the maximum value, and the second pass locates the first hit slot (consistent with the scalar version, and the smallest index is taken in parallel).
    ///     When the line is too short, SIMD has no profit and goes to scalar; outliers such as NaN return to scalar (logits normally do not contain NaN).
    /// </summary>
    private static (float Max, int Index) ArgMax(ReadOnlySpan<float> row)
    {
        var lanes = Vector<float>.Count;
        if (row.Length < lanes * 2) return ArgMaxScalar(row);

        var vectors = MemoryMarshal.Cast<float, Vector<float>>(row);
        var maxVector = vectors[0];
        for (var i = 1; i < vectors.Length; i++) maxVector = Vector.Max(maxVector, vectors[i]);

        var max = maxVector[0];
        for (var i = 1; i < lanes; i++) max = MathF.Max(max, maxVector[i]);
        for (var i = vectors.Length * lanes; i < row.Length; i++) max = MathF.Max(max, row[i]);

        var target = new Vector<float>(max);
        for (var vi = 0; vi < vectors.Length; vi++)
        {
            if (!Vector.EqualsAny(vectors[vi], target)) continue;
            var baseIndex = vi * lanes;
            for (var c = 0; c < lanes; c++)
                if (vectors[vi][c] == max) return (max, baseIndex + c);
        }
        for (var i = vectors.Length * lanes; i < row.Length; i++)
            if (row[i] == max) return (max, i);

        // The theory is unreachable (NaN, etc. make Vector.Max and scalar semantics diverge), keeping the result deterministic.
        return ArgMaxScalar(row);
    }

    private static (float Max, int Index) ArgMaxScalar(ReadOnlySpan<float> row)
    {
        var maxVal = float.MinValue;
        var maxIndex = 0;
        for (var c = 0; c < row.Length; c++)
        {
            if (row[c] > maxVal)
            {
                maxVal = row[c];
                maxIndex = c;
            }
        }
        return (maxVal, maxIndex);
    }

    /// <summary>The same semantics as OcrUtils.GetLabelByIndex; the tail padding class returns an empty string (v6 output analogy has 0~1 more than dictionary+2). </summary>
    private static string GetLabel(int index, IReadOnlyList<string> labels)
    {
        if (index > 0 && index <= labels.Count) return labels[index - 1];
        if (index == labels.Count + 1) return " ";
        return "";
    }
}
