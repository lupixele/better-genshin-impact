using BetterGenshinImpact.Core.Recognition.OpenCv;
using BetterGenshinImpact.Helpers.Extensions;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using Size = OpenCvSharp.Size;

namespace BetterGenshinImpact.Core.Recognition;

/// <summary>
///     Identify objects
/// </summary>
[Serializable]
public class RecognitionObject
{
    public RecognitionTypes RecognitionType { get; set; }

    /// <summary>
    ///     area of ​​interest
    /// Directly specify the area to search when this value exists
    /// </summary>
    public Rect RegionOfInterest { get; set; }

    /// <summary>
    /// Identification object name, can be empty
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// The template image or the canvas size of the capture area where the recognition area is located, such as 1920 x 1080, 3840 x 2160, etc. The size of the intercepted source image corresponding to the template image
    /// </summary>
    public Size? ReferenceImageSize { get; set; }

    /// <summary>
    /// The position and size information of the template image or recognition area in the intercepted source image.
    /// At the time of identification, the input graph was larger than the SourceRect
    /// When template matching ReferenceBoundingBox.Width = TemplateImageMat.Width && ReferenceBoundingBox.Height = TemplateImageMat.Height, similar to bbox
    /// </summary>
    public Rect? ReferenceBoundingBox { get; set; }

    /// <summary>
    /// When searching for a location, the relevant parameters will be searched using the default mechanism if not specified.
    /// </summary>
    public SearchOptions? SearchOptions { get; set; }


    #region 模板匹配

    /// <summary>
    ///     Template matching objects (color)
    /// </summary>
    public Mat? TemplateImageMat { get; set; }

    /// <summary>
    ///     Objects matched by the template (gray)
    /// </summary>
    public Mat? TemplateImageGreyMat { get; set; }

    /// <summary>
    ///     Template matching threshold. Optional, default 0.8.
    /// </summary>
    public double Threshold { get; set; } = 0.8;

    /// <summary>
    ///     Whether to use 3-channel matching. Optional, default false.
    /// </summary>
    public bool Use3Channels { get; set; } = false;

    /// <summary>
    ///     Template matching algorithm. Optional, defaults to CCoeffNormed .
    ///     https://docs.opencv.org/4.x/df/dfb/group__imgproc__object.html
    /// </summary>
    public TemplateMatchModes TemplateMatchMode { get; set; } = TemplateMatchModes.CCoeffNormed;

    /// <summary>
    ///     Matching template mask, specifying that a certain color in the picture does not need to be matched
    ///     When using it, you need to set the background color of the template image to pure green, that is (0, 255, 0)
    /// </summary>
    public bool UseMask { get; set; } = false;

    /// <summary>
    ///     No matching color required, default green
    ///     Useful when UseMask = true
    /// </summary>
    public Color MaskColor { get; set; } = Color.FromArgb(0, 255, 0);

    public Mat? MaskMat { get; set; }

    /// <summary>
    ///     Whether to draw a rectangular box on the screen when the match is successful. Optional, default false.
    ///     true when Name must have a value.
    /// </summary>
    public bool DrawOnWindow { get; set; } = false;

    /// <summary>
    ///     The color of the rectangular box drawn when DrawOnWindow is true. Optional, default red.
    /// </summary>
    public Pen DrawOnWindowPen = new(Color.Red, 2);

    /// <summary>
    ///    The maximum number of matches when a template matches multiple results. Optional, default -1, no limit.
    /// </summary>
    public int MaxMatchCount { get; set; } = -1;

    /// <summary>
    /// Whether to enable post-binarization template matching
    /// </summary>
    public bool UseBinaryMatch { get; set; } = false;

    /// <summary>
    /// Binarization threshold, default 128
    /// </summary>
    public int BinaryThreshold { get; set; } = 128;
    
    public RecognitionObject InitTemplate()
    {
        if (TemplateImageMat != null && TemplateImageGreyMat == null)
        {
            TemplateImageGreyMat = new Mat();
            Cv2.CvtColor(TemplateImageMat, TemplateImageGreyMat, ColorConversionCodes.BGR2GRAY);
        }

        if (UseMask && TemplateImageMat != null && MaskMat == null) MaskMat = OpenCvCommonHelper.CreateMask(TemplateImageMat, MaskColor.ToScalar());
        return this;
    }

    
    public static RecognitionObject TemplateMatch(Mat mat)
    {
        var ro = new RecognitionObject
        {
            RecognitionType = RecognitionTypes.TemplateMatch,
            TemplateImageMat = mat,
            UseMask = false, 
        };
        
        return ro.InitTemplate();
    }

    public static RecognitionObject TemplateMatch(Mat mat, bool useMask, Color maskColor = default)
    {
        var ro = new RecognitionObject
        {
            RecognitionType = RecognitionTypes.TemplateMatch,
            TemplateImageMat = mat,
            UseMask = useMask,
            MaskColor = maskColor == default? Color.FromArgb(0, 255, 0) : maskColor
        };
        
        return ro.InitTemplate();
    }
    
    public static RecognitionObject TemplateMatch(Mat mat, double x, double y, double w, double h)
    {
        var ro = new RecognitionObject
        {
            RecognitionType = RecognitionTypes.TemplateMatch,
            TemplateImageMat = mat,
            RegionOfInterest = new Rect((int)Math.Round(x), (int)Math.Round(y), (int)Math.Round(w), (int)Math.Round(h))
        };
        
        return ro.InitTemplate();
    }

    #endregion 模板匹配

    #region 颜色匹配

    /// <summary>
    ///     Color matching method. That is cv::ColorConversionCodes. Optional, default 4 (RGB).
    ///     Common values: 4 (RGB, 3 channels), 40 (HSV, 3 channels), 6 (GRAY, 1 channel).
    ///     https://docs.opencv.org/4.x/d8/d01/group__imgproc__color__conversions.html
    /// </summary>
    public ColorConversionCodes ColorConversionCode { get; set; } = ColorConversionCodes.BGR2RGB;

    public Scalar LowerColor { get; set; }
    public Scalar UpperColor { get; set; }

    /// <summary>
    ///     Meet the number of points required. Optional, default 1
    /// </summary>
    public int MatchCount { get; set; } = 1;

    #endregion 颜色匹配

    #region OCR文字识别

    /// <summary>
    ///     OCR engine. Optional, Paddle only.
    /// </summary>
    public OcrEngineTypes OcrEngine { get; set; } = OcrEngineTypes.Paddle;

    /// <summary>
    ///     Some text recognition results are inaccurate and will be replaced. Optional.
    /// </summary>
    public Dictionary<string, string[]> ReplaceDictionary { get; set; } = [];

    /// <summary>
    ///     contains match (for single confirmation of presence)
    ///     Success is achieved only when multiple values ​​match.
    ///     For complex situations, please use the following regular matching
    /// </summary>
    public List<string> AllContainMatchText { get; set; } = [];

    /// <summary>
    ///     Contains match (for single confirmation of presence)
    ///     A value match counts as a success
    /// </summary>
    public List<string> OneContainMatchText { get; set; } = [];

    /// <summary>
    ///     Regular matching (for single confirmation of existence)
    ///     Success is achieved only when multiple values ​​match.
    /// </summary>
    public List<string> RegexMatchText { get; set; } = [];
    
    /// <summary>
    /// For matching of multiple OCR results
    /// </summary>
    public string Text { get; set; } = string.Empty;
    
    public static RecognitionObject Ocr(double x, double y, double w, double h)
    {
        return new RecognitionObject
        {
            RecognitionType = RecognitionTypes.Ocr,
            RegionOfInterest = new Rect((int)Math.Round(x), (int)Math.Round(y), (int)Math.Round(w), (int)Math.Round(h))
        };
    }
    
    public static RecognitionObject OcrMatch(double x, double y, double w, double h, params string[] matchTexts)
    {
        return new RecognitionObject
        {
            RecognitionType = RecognitionTypes.OcrMatch,
            RegionOfInterest = new Rect((int)Math.Round(x), (int)Math.Round(y), (int)Math.Round(w), (int)Math.Round(h)),
            OneContainMatchText = matchTexts?.ToList() ?? []
        };
    }

    public static RecognitionObject Ocr(Rect rect)
    {
        return new RecognitionObject
        {
            RecognitionType = RecognitionTypes.Ocr,
            RegionOfInterest = rect
        };
    }

    public static RecognitionObject OcrThis = new()
    {
        RecognitionType = RecognitionTypes.Ocr
    };

    #endregion OCR文字识别
    
    
    
    /// <summary>
    /// Clone the current RecognitionObject instance
    /// </summary>
    /// <returns>Clone RecognitionObject instance </returns>
    public RecognitionObject Clone()
    {
        var cloned = new RecognitionObject
        {
            RecognitionType = this.RecognitionType,
            RegionOfInterest = this.RegionOfInterest,
            Name = this.Name,
            ReferenceImageSize = this.ReferenceImageSize,
            ReferenceBoundingBox = this.ReferenceBoundingBox,
            SearchOptions = this.SearchOptions == null
                ? null
                : new SearchOptions
                {
                    AnchorMode = this.SearchOptions.AnchorMode,
                    ReferenceSearchBox = this.SearchOptions.ReferenceSearchBox,
                    ExpandSize = this.SearchOptions.ExpandSize,
                    ExpandPercent = this.SearchOptions.ExpandPercent
                },
            
            // Template matching related attributes
            TemplateImageMat = this.TemplateImageMat, // Note: Mat is a reference type and still points to the same memory after cloning.
            TemplateImageGreyMat = this.TemplateImageGreyMat, // Note: Mat is a reference type and still points to the same memory after cloning.
            Threshold = this.Threshold,
            Use3Channels = this.Use3Channels,
            TemplateMatchMode = this.TemplateMatchMode,
            UseMask = this.UseMask,
            MaskColor = this.MaskColor,
            MaskMat = this.MaskMat, // Note: Mat is a reference type and still points to the same memory after cloning.
            DrawOnWindow = this.DrawOnWindow,
            DrawOnWindowPen = new Pen(this.DrawOnWindowPen.Color, this.DrawOnWindowPen.Width),
            MaxMatchCount = this.MaxMatchCount,
            
            // Color matching related properties
            ColorConversionCode = this.ColorConversionCode,
            LowerColor = this.LowerColor,
            UpperColor = this.UpperColor,
            MatchCount = this.MatchCount,
            
            // OCR related properties
            OcrEngine = this.OcrEngine,
            ReplaceDictionary = this.ReplaceDictionary,  // Don't clone dictionaries because dictionaries are usually immutable
            AllContainMatchText = this.AllContainMatchText, // No cloning
            OneContainMatchText = this.OneContainMatchText, // No cloning
            RegexMatchText = this.RegexMatchText, // No cloning
            Text = this.Text
        };
        
        return cloned;
    }
}
