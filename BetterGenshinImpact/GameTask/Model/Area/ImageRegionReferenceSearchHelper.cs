using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Recognition.OpenCv;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Model.Area.Converter;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System;

namespace BetterGenshinImpact.GameTask.Model.Area;

/// <summary>
/// Responsible for converting the reference canvas coordinates in the RecognitionObject into the available search area of ​​the current ImageRegion.
/// This part of the logic relies on "the current region still represents the entire game screenshot", so it is separated from the main ImageRegion process to concentrate constraints.
/// </summary>
internal static class ImageRegionReferenceSearchHelper
{
    private const int DefaultSearchExpandSize = 10;

    /// <summary>
    /// Determines whether reference canvas search is enabled for the identified object.
    /// Explicit RegionOfInterest has the highest priority and ReferenceImageSize/ReferenceBoundingBox is no longer used to derive ROI when present.
    /// </summary>
    internal static bool HasReferenceSearch(RecognitionObject ro)
    {
        return ro.RegionOfInterest == default
               && ro.ReferenceImageSize.HasValue
               && ro.ReferenceBoundingBox.HasValue;
    }

    /// <summary>
    /// When only some reference search parameters are configured, continued recognition is not allowed to prevent SearchOptions from being mistakenly thought that they can take effect independently.
    /// </summary>
    private static bool HasPartialReferenceSearch(RecognitionObject ro)
    {
        return ro.RegionOfInterest == default
               && (ro.ReferenceImageSize.HasValue || ro.ReferenceBoundingBox.HasValue || ro.SearchOptions != null)
               && !HasReferenceSearch(ro);
    }

    /// <summary>
    /// The reference coordinates can only be used for the entire game screenshot, or the first layer zoom image directly obtained by GameCaptureRegion.DeriveTo1080P().
    /// After local cropping such as DeriveCrop, the reference canvas coordinates have lost global semantics and must be rejected.
    /// </summary>
    private static bool CanUseReferenceSearch(ImageRegion imageRegion)
    {
        return imageRegion is GameCaptureRegion
               || (imageRegion.Prev is GameCaptureRegion && imageRegion.PrevConverter is ScaleConverter);
    }

    private static void LogReferenceSearchNotAllowed(RecognitionObject ro)
    {
        // Testing and offline identification may not have a WPF App; the full application host is not initialized for a diagnostic log at this time.
        if (System.Windows.Application.Current is App)
        {
            TaskControl.Logger.LogWarning(
                "RecognitionObject {Name} 配置了 ReferenceImageSize/ReferenceBoundingBox，但当前 ImageRegion 不是 GameCaptureRegion 或 DeriveTo1080P 直接派生区域，禁止自动适配匹配。请重新新建一个 RecognitionObject 用于当前区域的识别。",
                ro.Name);
        }
    }

    private static void LogReferenceSearchInvalid(RecognitionObject ro)
    {
        if (System.Windows.Application.Current is App)
        {
            TaskControl.Logger.LogWarning(
                "RecognitionObject {Name} 的 ReferenceImageSize/ReferenceBoundingBox/SearchOptions 配置不完整，禁止自动适配匹配。",
                ro.Name);
        }
    }

    /// <summary>
    /// Get the zoom size of the ROI and template ultimately used for this recognition in the current screenshot.
    /// Returning false indicates that the current reference search configuration is illegal or the reference coordinates are not allowed to be used in the current area, and the caller should directly treat it as a miss.
    /// </summary>
    internal static bool TryGetReferenceSearchRegion(
        ImageRegion imageRegion,
        RecognitionObject ro,
        out Rect effectiveRegionOfInterest,
        out Size effectiveReferenceBoundingBoxSize)
    {
        effectiveRegionOfInterest = default;
        effectiveReferenceBoundingBoxSize = default;

        if (HasPartialReferenceSearch(ro))
        {
            LogReferenceSearchInvalid(ro);
            return false;
        }

        if (!HasReferenceSearch(ro))
        {
            effectiveRegionOfInterest = ro.RegionOfInterest;
            return true;
        }

        if (!CanUseReferenceSearch(imageRegion))
        {
            LogReferenceSearchNotAllowed(ro);
            return false;
        }

        var referenceImageSize = ro.ReferenceImageSize!.Value;
        var referenceBoundingBox = ro.ReferenceBoundingBox!.Value;
        var options = ro.SearchOptions ?? new SearchOptions();
        if (referenceImageSize.Width <= 0 || referenceImageSize.Height <= 0
            || referenceBoundingBox.Width <= 0 || referenceBoundingBox.Height <= 0
            || options.ReferenceSearchBox is { Width: <= 0 } or { Height: <= 0 }
            || options.ExpandPercent is { IsValid: false })
        {
            LogReferenceSearchInvalid(ro);
            return false;
        }

        // Select a smaller zoom ratio and keep the reference canvas aspect ratio unchanged; the extra sides are offset based on the anchor points.
        // When the aspect ratio of the input image and the reference image are inconsistent, the anchor point determines which side the reference canvas is attached to. Calculated and manual ROIs share a ReferenceRect.
        if (!ReferenceRect.TryResolve(referenceImageSize, imageRegion.SrcMat.Size(), options.AnchorMode, referenceBoundingBox,
                out var scale, out var offsetX, out var offsetY))
        {
            LogReferenceSearchInvalid(ro);
            return false;
        }

        // The template box and the independent search box share the same reference rectangle transformation; the template size continues to be based on the original "width and height are directly scaled and then rounded"
        // Rule calculation ensures that the template scaling results are fully compatible when new fields are not used.
        var transformedReferenceBoundingBox = ReferenceRect.Transform(referenceBoundingBox, scale, offsetX, offsetY);
        effectiveReferenceBoundingBoxSize = new Size(
            Math.Max(1, (int)Math.Round(referenceBoundingBox.Width * scale)),
            Math.Max(1, (int)Math.Round(referenceBoundingBox.Height * scale)));
        // The independent search box and template position share the scaling and anchoring offset of the reference canvas to avoid relative position drift when the aspect ratio changes.
        var baseSearchRegion = options.ReferenceSearchBox is { } referenceSearchBox
            ? ReferenceRect.Transform(referenceSearchBox, scale, offsetX, offsetY)
            : transformedReferenceBoundingBox;

        // Percent expansion is calculated based on the current screenshot width and height, and takes precedence over pixel expansion; it is ultimately cropped to the screenshot boundary.
        effectiveRegionOfInterest = ExpandAndClampSearchRegion(baseSearchRegion, imageRegion.SrcMat.Size(), options);
        if (effectiveRegionOfInterest.Width <= 0 || effectiveRegionOfInterest.Height <= 0)
        {
            return false;
        }

        // OpenCV requires that the search area cannot be smaller than the template; return misses early to avoid creating illegal Mat or triggering matching exceptions.
        return ro.RecognitionType != RecognitionTypes.TemplateMatch
               || (effectiveRegionOfInterest.Width >= effectiveReferenceBoundingBoxSize.Width
                   && effectiveRegionOfInterest.Height >= effectiveReferenceBoundingBoxSize.Height);
    }

    /// <summary>
    /// Scale the template image according to the reference frame. The template size should follow the ReferenceBoundingBox scaling under reference search, and the original image should be retained for normal search.
    /// </summary>
    internal static Mat GetEffectiveTemplate(
        RecognitionObject ro,
        Mat template,
        Size effectiveReferenceBoundingBoxSize,
        out bool shouldDispose)
    {
        shouldDispose = false;
        if (!HasReferenceSearch(ro))
        {
            return template;
        }

        var targetWidth = Math.Max(1, effectiveReferenceBoundingBoxSize.Width);
        var targetHeight = Math.Max(1, effectiveReferenceBoundingBoxSize.Height);
        if (template.Width == targetWidth && template.Height == targetHeight)
        {
            return template;
        }

        var resized = new Mat();
        Cv2.Resize(template, resized, new Size(targetWidth, targetHeight));
        shouldDispose = true;
        return resized;
    }

    /// <summary>
    /// Press the search option to expand the base search box and crop to the current screenshot range.
    /// When ExpandPercent exists, the left and right are based on the screenshot width, the top and bottom are based on the screenshot height, and the pixel ExpandSize is completely ignored.
    /// </summary>
    private static Rect ExpandAndClampSearchRegion(Rect baseRegion, Size imageSize, SearchOptions options)
    {
        double expandLeft;
        double expandTop;
        double expandRight;
        double expandBottom;

        if (options.ExpandPercent is { } ratio)
        {
            expandLeft = imageSize.Width * ratio.Left;
            expandTop = imageSize.Height * ratio.Top;
            expandRight = imageSize.Width * ratio.Right;
            expandBottom = imageSize.Height * ratio.Bottom;
        }
        else
        {
            var expandSize = options.ExpandSize ?? new Size(DefaultSearchExpandSize, DefaultSearchExpandSize);
            // Pixel mode retains historical behavior; configuration verification is handled by upper-level portals such as the JSON editor.
            expandLeft = expandRight = expandSize.Width;
            expandTop = expandBottom = expandSize.Height;
        }

        // First calculate it as double and limit it to the screenshot range, and then convert it to int, which can safely handle expansion ratios greater than 100%.
        var left = (int)Math.Round(Math.Clamp(baseRegion.Left - expandLeft, 0d, imageSize.Width));
        var top = (int)Math.Round(Math.Clamp(baseRegion.Top - expandTop, 0d, imageSize.Height));
        var right = (int)Math.Round(Math.Clamp(baseRegion.Right + expandRight, 0d, imageSize.Width));
        var bottom = (int)Math.Round(Math.Clamp(baseRegion.Bottom + expandBottom, 0d, imageSize.Height));

        return new Rect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }

    /// <summary>
    /// When the template is scaled, the mask also needs to be scaled synchronously; the mask is a discrete marker, and nearest neighbors are used to avoid intermediate grayscales.
    /// </summary>
    internal static Mat? GetEffectiveMask(
        Mat? maskMat,
        Mat effectiveTemplate,
        out bool shouldDispose)
    {
        shouldDispose = false;
        if (maskMat == null || (maskMat.Width == effectiveTemplate.Width && maskMat.Height == effectiveTemplate.Height))
        {
            return maskMat;
        }

        var resized = new Mat();
        Cv2.Resize(maskMat, resized, new Size(effectiveTemplate.Width, effectiveTemplate.Height), 0, 0, InterpolationFlags.Nearest);
        shouldDispose = true;
        return resized;
    }
}
