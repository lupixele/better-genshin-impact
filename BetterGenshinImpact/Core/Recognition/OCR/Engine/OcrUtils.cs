using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using BetterGenshinImpact.Core.Recognition.OCR.Engine.data;
using BetterGenshinImpact.Core.Recognition.OpenCv;
using Microsoft.ML.OnnxRuntime.Tensors;
using OpenCvSharp;
using OpenCvSharp.Dnn;

namespace BetterGenshinImpact.Core.Recognition.OCR.Engine;

public static class OcrUtils
{
    /// <summary>
    ///     The preprocessing speed is more than 5 times faster than unsafe and consumes fewer resources.
    /// </summary>
    /// <param name="inputImage">Input image, if it is not grayscale, it will be converted to </param>
    /// The Memory of <param name="tensorMemoryOwnser">tensor needs to be released when used up </param>
    /// <returns></returns>
    public static Tensor<float> ToTensorYapDnn(Mat inputImage, out IMemoryOwner<float> tensorMemoryOwnser)
    {
        using var rt = new ResourcesTracker();
        Mat dst;
        // What the hell is 221*32?
        if (inputImage.Channels() > 1)
        {
            var resize = rt.T(ResizeHelper.ResizeTo(inputImage, 221, 32));
            dst = rt.NewMat(resize.Size(), MatType.CV_8UC1, Scalar.Black);
            Cv2.CvtColor(resize, dst, ColorConversionCodes.BGR2GRAY);
        }
        else
        {
            dst = rt.T(ResizeHelper.ResizeTo(inputImage, 221, 32));
        }

        // Pad to 384x32
        var padded = rt.NewMat(new Size(384, 32), MatType.CV_8UC1, Scalar.Black);
        padded[new Rect(0, 0, 221, 32)] = dst;
        // Use vector operations instead of loops
        var blob = rt.T(CvDnn.BlobFromImage(padded, 1.0 / 255.0, default, default, false, false));
        var nCols = padded.Cols * padded.Rows;
        tensorMemoryOwnser = MemoryPool<float>.Shared.Rent(nCols);
        // Memory copy, if you directly pass the pointer to construct, the speed is not as fast as one more copy.
        blob.AsSpan<float>().CopyTo(tensorMemoryOwnser.Memory.Span);
        return new DenseTensor<float>(tensorMemoryOwnser.Memory[..nCols], [1, 1, 32, 384]);
    }

    /// <summary>
    ///     for Det model
    ///     Normalize, standardize and return a Tensor.
    ///     <br />
    ///     Normalization: fixed range normalization
    ///     <br />
    ///     standardization:
    ///     Z-Score Normalization
    /// </summary>
    public static Tensor<float> NormalizeToTensorDnn(Mat src,
        float? scale, // scale float32
        float[]? mean, //mean
        float[]? std, //std
        out IMemoryOwner<float> tensorMemoryOwner, bool swapRb = false, bool crop = false, Size size = default)

    {
        scale ??= 0.00392156862745f;
        mean ??= [0.485f, 0.456f, 0.406f];
        std ??= [0.229f, 0.224f, 0.225f];
        using var rt = new ResourcesTracker();
        // Get image parameters
        var channels = src.Channels();
        if (channels != 3)
            throw new ArgumentException($"The number of image channels must be 3, currently it is {channels}");
        // var data = rt.T(OcrOperationImpl.NormalizeImageOperation(src, scale, mean, std));
        var stdMat = rt.NewMat();
        Mat[] bgr = [];
        try
        {
            bgr = src.Split();
            for (var i = 0; i < bgr.Length; ++i)
                bgr[i].ConvertTo(bgr[i], MatType.CV_32FC1, 1 / std[i],
                    (0.0 - mean[i]) / std[i] / (float)scale);
            Cv2.Merge(bgr, stdMat);
        }
        finally
        {
            foreach (var channel in bgr) channel.Dispose();
        }

        //stdMat.GetArray<float>(out var data);
        // Create blob using DNN module
        var blob = rt.T(CvDnn.BlobFromImage(
            stdMat,
            (double)scale,
            size,
            default,
            swapRb,
            crop
        ));

        // Rent memory and copy data
        var total = (int)blob.Total();
        tensorMemoryOwner = MemoryPool<float>.Shared.Rent(total);
        blob.AsSpan<float>().CopyTo(tensorMemoryOwner.Memory.Span);
        // Calculate output shape
        return new DenseTensor<float>(
            tensorMemoryOwner.Memory[..total],
            new[] { 1, channels, stdMat.Rows, stdMat.Cols }
        );
    }

    /// <summary>
    ///     Channel conversion is not supported
    ///     <br />
    ///     Rec model for PP-OCR, resize and normalize to -1~1, then convert to Tensor
    /// </summary>
    public static Tensor<float> ResizeNormImg(Mat img, OcrShape imageShape,
        out IMemoryOwner<float> tensorMemoryOwner, bool padding = true,
        InterpolationFlags interpolation = InterpolationFlags.Linear)
    {
        using var rt = new ResourcesTracker();
        // var imgC = imageShape.Channel;
        var imgH = imageShape.Height;
        var imgW = imageShape.Width;

        var h = img.Height;
        var w = img.Width;

        var resizedImage = rt.NewMat();
        if (!padding)
        {
            Cv2.Resize(img, resizedImage, new Size(imgW, imgH), 0, 0, interpolation);
            // resized_w = imgW;
        }
        else
        {
            var ratio = w / (double)h;
            var resizedW = Math.Ceiling(imgH * ratio) > imgW ? imgW : (int)Math.Ceiling(imgH * ratio);
            Cv2.Resize(img, resizedImage, new Size(resizedW, imgH), 0, 0, interpolation);
        }

        /*
          resized_image  / 255
    resized_image -= 0.5
    resized_image /= 0.5
         */
        // Normalized to +-1
        // resizedImage.ConvertTo(resizedImage, MatType.CV_32F, 2 / 255f, 1);
        var blob = rt.T(CvDnn.BlobFromImage(
            resizedImage,
            2 / 255f,
            default,
            new Scalar(127.5, 127.5, 127.5),
            false,
            false
        ));

        var total = blob.Total();
        tensorMemoryOwner = MemoryPool<float>.Shared.Rent((int)total);
        blob.AsSpan<float>().CopyTo(tensorMemoryOwner.Memory.Span);
        return new DenseTensor<float>(
            tensorMemoryOwner.Memory[..(int)total],
            new[] { 1, resizedImage.Channels(), resizedImage.Rows, resizedImage.Cols }
        );
    }

    /// <summary>
    ///     Gets a label by its index.
    /// </summary>
    /// <param name="i">The index of the label.</param>
    /// <param name="labels">The labels to search for the index.</param>
    /// <returns>The label at the specified index.</returns>
    public static string GetLabelByIndex(int i, IReadOnlyList<string> labels)
    {
        return i switch
        {
            var x when x > 0 && x <= labels.Count => labels[x - 1],
            var x when x == labels.Count + 1 => " ",
            _ => throw new Exception(
                $"Unable to GetLabelByIndex: index {i} out of range {labels.Count}, OCR model or labels not matched?")
        };
    }

    public static Mat Tensor2Mat(Tensor<float> tensor)
    {
        var dimensions = tensor.Dimensions;
        if (dimensions.Length != 4 || dimensions[0] != 1 || dimensions[1] != 1)
            throw new ArgumentException($"wrong tensor shape: {string.Join(",", dimensions.ToArray())}");
        if (tensor is not DenseTensor<float> denseTensor)
            return Mat.FromPixelData(dimensions[2], dimensions[3], MatType.CV_32FC1, tensor.ToArray());
        var mat = new Mat(new Size(dimensions[3], dimensions[2]), MatType.CV_32FC1);
        denseTensor.Buffer.Span.CopyTo(mat.AsSpan<float>());
        return mat;
    }

    /// <summary>
    ///     Ultra-small images (width and height less than 64) are first filled with black edges to at least 32x32, consistent with PaddleOCR Python's DetResizeForTest.
    ///     ONNX and ncnn share two det preprocessing paths.
    /// </summary>
    public static Mat PrepareTinyImage(Mat src)
    {
        if (src.Width + src.Height >= 64) return src.Clone();
        var newHeight = Math.Max(32, src.Height);
        var newWidth = Math.Max(32, src.Width);
        var padded = new Mat(newHeight, newWidth, src.Type(), Scalar.Black);
        using var roi = padded[new Rect(0, 0, src.Width, src.Height)];
        src.CopyTo(roi);
        return padded;
    }

    /// <summary> Calculate the scaling ratio according to limit_type (max / min / resize_long) rules, consistent with PaddleOCR Python. </summary>
    public static double CalculateResizeRatio(int width, int height, int limitSideLen, string limitType)
        => limitType switch
        {
            "max" => Math.Max(height, width) > limitSideLen ? 1.0 * limitSideLen / Math.Max(height, width) : 1.0,
            "min" => Math.Min(height, width) < limitSideLen ? 1.0 * limitSideLen / Math.Min(height, width) : 1.0,
            "resize_long" => 1.0 * limitSideLen / Math.Max(height, width),
            _ => throw new ArgumentOutOfRangeException(nameof(limitType), limitType,
                "limitType only supports max/min/resize_long")
        };
}
