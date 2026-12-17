using System;
using System.Collections.Generic;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using SixLabors.ImageSharp.Processing.Processors.Transforms;
using Size = SixLabors.ImageSharp.Size;

namespace BetterGenshinImpact.Core.Recognition.ONNX;

/// <summary>The candidate box in the model input coordinate system (intermediate representation of decoding and NMS). </summary>
internal readonly record struct RawBox(int ClassIndex, float Confidence, float X, float Y, float W, float H);

/// <summary>
///     Preprocessing and decoding logic shared by YOLO backend: ncnn (NcnnYoloPredictor) and other alternative backends
///     Reproduce YoloSharp 6.0.3 one by one (Yolo11RawBoundingBoxParser/NonMaxSuppressionService/
///     ImageAdjustmentService / SessionRunnerService), guaranteed to behave consistent with the replaced route:
///     - The nearest neighbor is scaled to the inscribed rectangle of the model input (ImageSharp ResizeMode.Max), a cleared tensor is written in the content area, and 0s are padded around;
///     - RGB/255 normalization, CHW layout;
///     - Output [1, 4+nc, N]: cx=T[i], cy=T[N+i], w=T[2N+i], h=T[3N+i], category c confidence=T[(4+c)N+i];
///     - Greedy NMS: in descending order of confidence, only suppressed when the same type and IoU &gt; threshold; no limit on the maximum number of frames;
///     - Coordinates are mapped back to the original image by 1/zoom and truncated (consistent with YoloSharp's (int) conversion).
/// </summary>
internal static class YoloBackendShared
{
    /// <summary> is consistent with YoloConfiguration.Default (the configuration is not passed when calling Detect in production). </summary>
    public const float DefaultConfidence = 0.3f;
    public const float DefaultIou = 0.45f;

    /// <summary>
    ///     Parsing detection output layout: Prioritize w/h/c returned by the inference side ([1,4+nc,N] is usually completed as w=N, h=4+nc, c=1),
    ///     When it cannot be aligned with the number of categories, it falls back to "number of elements / (4+nc)".
    /// </summary>
    public static (int AnchorCount, int AttributeCount) ResolveOutputLayout(int? infoWidth, int? infoHeight, int? infoChannels,
        int count, int classCount)
    {
        var expectedAttributes = 4 + classCount;
        if (infoWidth is > 0 && infoHeight is > 0)
        {
            (int Anchors, int Attributes)[] candidates =
            [
                (infoWidth.Value, infoHeight.Value * Math.Max(infoChannels ?? 1, 1)),
                (infoWidth.Value, infoHeight.Value),
                (infoWidth.Value * Math.Max(infoHeight.Value, 1), Math.Max(infoChannels ?? 1, 1))
            ];
            foreach (var (anchors, attributes) in candidates)
            {
                if (anchors > 0 && attributes == expectedAttributes && (long)anchors * attributes == count)
                    return (anchors, attributes);
            }
        }

        if (count > 0 && count % expectedAttributes == 0) return (count / expectedAttributes, expectedAttributes);
        throw new InvalidOperationException(
            $"YOLO output dimension exception: {count} is not divisible by {expectedAttributes}");
    }

    /// <summary>Decode by explicit anchor/attribute number (meta information path) to avoid using the total number of elements to infer layout. </summary>
    public static List<RawBox> DecodeAndNmsCore(float[] output, int anchorCount, int attributeCount,
        int classCount, float confidenceThreshold, float iouThreshold)
    {
        if (anchorCount <= 0 || attributeCount < 4 + classCount)
            throw new InvalidOperationException(
                $"YOLO output layout exception: anchors={anchorCount} attributes={attributeCount} category={classCount}");

        var candidates = new List<RawBox>();
        for (var i = 0; i < anchorCount; i++)
        {
            var cx = output[i];
            var cy = output[anchorCount + i];
            var w = output[2 * anchorCount + i];
            var h = output[3 * anchorCount + i];
            if (w == 0 || h == 0) continue;
            for (var c = 0; c < classCount; c++)
            {
                var confidence = output[(4 + c) * anchorCount + i];
                // Consistent with YoloSharp: less than or equal to the threshold is directly excluded
                if (confidence <= confidenceThreshold) continue;
                candidates.Add(new RawBox(c, confidence, cx - w / 2, cy - h / 2, w, h));
            }
        }

        // In descending order of confidence, greedy retention: only suppress when the same type and IoU is greater than the threshold
        candidates.Sort(static (a, b) => b.Confidence.CompareTo(a.Confidence));
        var kept = new List<RawBox>();
        foreach (var box in candidates)
        {
            var suppressed = false;
            foreach (var other in kept)
            {
                if (other.ClassIndex != box.ClassIndex) continue;
                if (IoU(box, other) > iouThreshold)
                {
                    suppressed = true;
                    break;
                }
            }

            if (!suppressed) kept.Add(box);
        }

        return kept;
    }

    /// <summary>Intersection and union ratio (consistent with YoloSharp: if the area is non-positive, 0 is returned, intersection area/union area). </summary>
    private static float IoU(RawBox a, RawBox b)
    {
        if (a.W <= 0 || a.H <= 0 || b.W <= 0 || b.H <= 0) return 0;
        var interX = Math.Max(0, Math.Min(a.X + a.W, b.X + b.W) - Math.Max(a.X, b.X));
        var interY = Math.Max(0, Math.Min(a.Y + a.H, b.Y + b.H) - Math.Max(a.Y, b.Y));
        var intersection = interX * interY;
        return intersection / (a.W * a.H + b.W * b.H - intersection);
    }

    /// <summary>
    ///     Model coordinates → mapping parameters of original image coordinates (replica ImageAdjustmentService):
    ///     Inline scaling ratio reduction = min(modelW/w, modelH/h), filling = (model - original image*reduction)/2,
    ///     Back mapping ratio = max(w/modelW, h/modelH).
    /// </summary>
    public static (int PadX, int PadY, float Ratio) ComputeAdjustment(Size imageSize, int modelWidth, int modelHeight)
    {
        var reductionRatio = Math.Min(modelWidth / (float)imageSize.Width, modelHeight / (float)imageSize.Height);
        var padX = (int)((modelWidth - imageSize.Width * reductionRatio) / 2);
        var padY = (int)((modelHeight - imageSize.Height * reductionRatio) / 2);
        var ratio = Math.Max(imageSize.Width / (float)modelWidth, imageSize.Height / (float)modelHeight);
        return (padX, padY, ratio);
    }

    /// <summary> Consistent with YoloSharp SessionRunnerService.ResizeImage: Max inlining + nearest neighbor. </summary>
    public static Image<Rgb24> ResizeLetterbox(Image<Rgb24> image, int modelWidth, int modelHeight, out int padX, out int padY)
    {
        var resized = image.Clone(context => context.Resize(new ResizeOptions
        {
            Size = new Size(modelWidth, modelHeight),
            Mode = ResizeMode.Max,
            Sampler = KnownResamplers.NearestNeighbor,
        }));
        padX = (modelWidth - resized.Width) / 2;
        padY = (modelHeight - resized.Height) / 2;
        return resized;
    }

    /// <summary>RGB/255 is written to the content area of ​​the CHW tensor (0 is kept around, consistent with the tensor after YoloSharp clears it). YOLO input is always square. </summary>
    public static void WriteToTensor(Image<Rgb24> image, float[] tensor, int modelWidth, int padX, int padY)
    {
        var plane = modelWidth * modelWidth;
        var width = image.Width;
        image.ProcessPixelRows(accessor =>
        {
            for (var y = 0; y < accessor.Height; y++)
            {
                var row = accessor.GetRowSpan(y);
                var rowBase = (y + padY) * modelWidth + padX;
                for (var x = 0; x < width; x++)
                {
                    tensor[rowBase + x] = row[x].R / 255f;
                    tensor[plane + rowBase + x] = row[x].G / 255f;
                    tensor[2 * plane + rowBase + x] = row[x].B / 255f;
                }
            }
        });
    }
}
