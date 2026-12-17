using Newtonsoft.Json;
using System.Collections.Generic;

namespace BetterGenshinImpact.Core.Recognition;

/// <summary>
/// `Recognition.json` File root object.
/// </summary>
public sealed class RecognitionObjectJsonFile
{
    /// <summary>
    /// Configuration file version number.
    /// The current implementation consistently uses `1`.
    /// </summary>
    [JsonProperty("version")]
    public int Version { get; set; } = 1;

    /// <summary>
    /// Public variable table.
    /// The value is an expression string, which can be reused in expressions such as `roi` and `reference.bbox`.
    /// Commonly used built-in variables include `cw`, `ch`, `cx`, `cy`, and `s`.
    /// </summary>
    [JsonProperty("vars")]
    public Dictionary<string, string> Vars { get; set; } = [];

    /// <summary>
    /// Common area expression table.
    /// The value is an expression string that returns `Rect`, other fields can be referenced via `@别名`.
    /// Commonly used to reuse ROI definitions.
    /// </summary>
    [JsonProperty("regions")]
    public Dictionary<string, string> Regions { get; set; } = [];

    /// <summary>
    /// Public template alias table.
    /// The value is the template image file name or path, `template` can be referenced through `@别名`.
    /// </summary>
    [JsonProperty("templates")]
    public Dictionary<string, string> Templates { get; set; } = [];

    /// <summary>
    /// Identify a collection of objects.
    /// Key is the object name, which is `objectName` when calling `RecognitionAssets.Get(taskName, objectName, ...)`.
    /// </summary>
    [JsonProperty("objects")]
    public Dictionary<string, RecognitionObjectJsonConfig> Objects { get; set; } = [];
}

/// <summary>
/// JSON configuration of a single identification object.
/// </summary>
public sealed class RecognitionObjectJsonConfig
{
    /// <summary>
    /// Optional runtime name.
    /// When not filled in:
    /// Template matching takes the template file name by default (excluding extension);
    /// Other types default to the object name under objects.
    /// </summary>
    [JsonProperty("name")]
    public string? Name { get; set; }

    /// <summary>
    /// Identify the type.
    /// The text must be consistent with the `RecognitionTypes` enumeration name, such as `TemplateMatch`, `OcrMatch`, `ColorMatch`.
    /// </summary>
    [JsonProperty("type")]
    public string? Type { get; set; }

    /// <summary>
    /// Template image file name, relative path, or template alias.
    /// Only `TemplateMatch` is used; supports writing `@模板别名`.
    /// </summary>
    [JsonProperty("template")]
    public string? Template { get; set; }

    /// <summary>
    /// Template image loading mode.
    /// The text must be consistent with the OpenCV `ImreadModes` enumeration name; if left blank, the default is `Color`.
    /// </summary>
    [JsonProperty("templateMode")]
    public string? TemplateMode { get; set; }

    /// <summary>
    /// Region of Interest (ROI).
    /// The value is an expression string that returns `Rect`, which can also be written as `@区域别名`.
    /// </summary>
    [JsonProperty("roi")]
    public string? Roi { get; set; }

    /// <summary>
    /// Template matching threshold.
    /// Commonly used only for template matching; if left blank, the default value of `RecognitionObject` will be used.
    /// </summary>
    [JsonProperty("threshold")]
    public double? Threshold { get; set; }

    /// <summary>
    /// Whether to enable three-channel template matching.
    /// Only used by `TemplateMatch`.
    /// </summary>
    [JsonProperty("use3Channels")]
    public bool? Use3Channels { get; set; }

    /// <summary>
    /// Template matching algorithm.
    /// The text must be consistent with the OpenCV `TemplateMatchModes` enumeration name, such as `CCoeffNormed`, `CCorrNormed`.
    /// </summary>
    [JsonProperty("templateMatchMode")]
    public string? TemplateMatchMode { get; set; }

    /// <summary>
    /// Whether to enable template masking.
    /// Only used by `TemplateMatch`.
    /// </summary>
    [JsonProperty("useMask")]
    public bool? UseMask { get; set; }

    /// <summary>
    /// Mask color, using HTML color format, such as `#00FF00`.
    /// Used to generate a mask when `useMask=true`.
    /// </summary>
    [JsonProperty("maskColor")]
    public string? MaskColor { get; set; }

    /// <summary>
    /// Whether to draw a debugging box when recognition is successful.
    /// </summary>
    [JsonProperty("draw")]
    public bool? Draw { get; set; }

    /// <summary>
    /// Debug box color, using HTML color format, such as `#FF0000`.
    /// </summary>
    [JsonProperty("drawColor")]
    public string? DrawColor { get; set; }

    /// <summary>
    /// Debug box line width.
    /// </summary>
    [JsonProperty("drawWidth")]
    public float? DrawWidth { get; set; }

    /// <summary>
    /// The maximum number of results returned for a single template match.
    /// Only `TemplateMatch` is used; `-1` means no limit.
    /// </summary>
    [JsonProperty("maxMatchCount")]
    public int? MaxMatchCount { get; set; }

    /// <summary>
    /// Whether to perform binarization first and then perform template matching.
    /// Only used by `TemplateMatch`.
    /// </summary>
    [JsonProperty("useBinaryMatch")]
    public bool? UseBinaryMatch { get; set; }

    /// <summary>
    /// Binarization threshold.
    /// Used when `useBinaryMatch=true`.
    /// </summary>
    [JsonProperty("binaryThreshold")]
    public int? BinaryThreshold { get; set; }

    /// <summary>
    /// Color conversion method.
    /// The text must be consistent with the OpenCV `ColorConversionCodes` enumeration name, such as `BGR2RGB`, `BGR2HSV`, `BGR2GRAY`.
    /// </summary>
    [JsonProperty("colorCode")]
    public string? ColorCode { get; set; }

    /// <summary>
    /// Color lower bound.
    /// Used for color range identification such as `ColorMatch`/`ColorRangeAndOcr`, the length supports 1 to 4 numbers.
    /// </summary>
    [JsonProperty("lowerColor")]
    public List<double>? LowerColor { get; set; }

    /// <summary>
    /// Color upper bound.
    /// Used for color range identification such as `ColorMatch`/`ColorRangeAndOcr`, the length supports 1 to 4 numbers.
    /// </summary>
    [JsonProperty("upperColor")]
    public List<double>? UpperColor { get; set; }

    /// <summary>
    /// Minimum number of hits required for color matching.
    /// Mainly used for `ColorMatch`.
    /// </summary>
    [JsonProperty("matchCount")]
    public int? MatchCount { get; set; }

    /// <summary>
    /// OCR engine.
    /// The text must match the `OcrEngineTypes` enumeration name; currently it is usually written `Paddle`.
    /// </summary>
    [JsonProperty("ocrEngine")]
    public string? OcrEngine { get; set; }

    /// <summary>
    /// OCR result replacement table.
    /// Key is the desired text, and Value is a set of misrecognized spellings that will be replaced with the text.
    /// </summary>
    [JsonProperty("replace")]
    public Dictionary<string, List<string>> Replace { get; set; } = [];

    /// <summary>
    /// OCR all-inclusive matching.
    /// Success is achieved when all text in the list is hit.
    /// </summary>
    [JsonProperty("allContains")]
    public List<string> AllContains { get; set; } = [];

    /// <summary>
    /// OCR any contains match.
    /// Hitting any text in the list is considered successful.
    /// </summary>
    [JsonProperty("oneContains")]
    public List<string> OneContains { get; set; } = [];

    /// <summary>
    /// OCR regular match list.
    /// Success occurs when all regular expressions in the list are hit.
    /// </summary>
    [JsonProperty("regex")]
    public List<string> Regex { get; set; } = [];

    /// <summary>
    /// OCR target text.
    /// Commonly used for multi-OCR result filtering, or used with other OCR matching configurations.
    /// </summary>
    [JsonProperty("text")]
    public string? Text { get; set; }

    /// <summary>
    /// Template reference information.
    /// Used to describe the template source screenshot size and original bounding box to facilitate subsequent positioning or search expansion.
    /// </summary>
    [JsonProperty("reference")]
    public RecognitionReferenceJsonConfig? Reference { get; set; }

    /// <summary>
    /// Search extension configuration.
    /// Used to specify anchor points and extension ranges.
    /// </summary>
    [JsonProperty("search")]
    public RecognitionSearchJsonConfig? Search { get; set; }
}

/// <summary>
/// Template reference information configuration.
/// </summary>
public sealed class RecognitionReferenceJsonConfig
{
    /// <summary>
    /// Template source screenshot size, format is `[width, height]`.
    /// </summary>
    [JsonProperty("size")]
    public List<int>? Size { get; set; }

    /// <summary>
    /// The bounding box of the template in the source screenshot, whose value is an expression string that returns `Rect`.
    /// </summary>
    [JsonProperty("bbox")]
    public string? Bbox { get; set; }
}

/// <summary>
/// See canvas anchor search configuration.
/// </summary>
public sealed class RecognitionSearchJsonConfig
{
    /// <summary>
    /// Search anchor point.
    /// The text must match the `SearchAnchorMode` enumeration name.
    /// </summary>
    [JsonProperty("anchor")]
    public string? Anchor { get; set; }

    /// <summary>
    /// Refer to the independent search box in the canvas coordinate system, the value is an expression that returns `Rect`, `@区域别名` is also supported.
    /// When not configured, use `reference.bbox` as the base search box.
    /// </summary>
    [JsonProperty("box")]
    public string? Box { get; set; }

    /// <summary>
    /// The search size for additional expansion around the anchor point, in the format `[width, height]`.
    /// When `expandPercent` is configured, this field does not take effect.
    /// </summary>
    [JsonProperty("expand")]
    public List<int>? Expand { get; set; }

    /// <summary>
    /// The search expansion ratio calculated based on the width and height of the current screenshot. The decimal directly represents the ratio. For example, `0.05` means 5%.
    /// The number of parameters supports 1, 2, and 4, and the order follows XAML `Thickness`:
    /// `[all]`、`[horizontal, vertical]`、`[left, top, right, bottom]`。
    /// The ratio is allowed to be greater than 1, and the final area will be cropped to the current screenshot boundary.
    /// This field takes precedence over pixel `expand`, explicit `[0]` turns off the default pixel expansion.
    /// </summary>
    [JsonProperty("expandPercent")]
    public List<double>? ExpandPercent { get; set; }
}
