using System.Collections.Generic;
using Newtonsoft.Json;

namespace BetterGenshinImpact.GameTask.Common.Map.Maps.Base;

/// <summary>
/// Grouped hierarchical map list.
/// The current data source is <c>layers_sift.json</c>. The type name is not bound to the specific matching algorithm, which facilitates subsequent reuse to other matching methods.
/// </summary>
internal sealed class GroupLayerManifest
{
    /// <summary>The manifest version supported by the main program. </summary>
    public const int SupportedFormatVersion = 6;

    /// <summary>Manifest version. </summary>
    [JsonProperty("formatVersion")]
    public int FormatVersion { get; set; }

    /// <summary>The map type to which the list belongs. </summary>
    [JsonProperty("mapType")]
    public string MapType { get; set; } = string.Empty;

    /// <summary>The width of the underlay used by the manifest. </summary>
    [JsonProperty("referenceWidth")]
    public int ReferenceWidth { get; set; }

    /// <summary>Height of the underlay used by the manifest. </summary>
    [JsonProperty("referenceHeight")]
    public int ReferenceHeight { get; set; }

    /// <summary>All grouped hierarchical fragments in the list. </summary>
    [JsonProperty("fragments")]
    public List<GroupLayerFragmentManifest> Fragments { get; set; } = [];
}

/// <summary>Inventory data for a single grouped hierarchical fragment. The coordinates are all reference base image pixels. </summary>
internal sealed class GroupLayerFragmentManifest
{
    /// <summary>The stable and unique identifier of the fragment, which is also the name prefix of the current resource file. </summary>
    [JsonProperty("id")]
    public string Id { get; set; } = string.Empty;

    /// <summary>The hierarchical area identifier to which the fragment belongs. </summary>
    [JsonProperty("groupId")]
    public string GroupId { get; set; } = string.Empty;

    /// <summary> Human-readable name used for logging and diagnostics. </summary>
    [JsonProperty("name")]
    public string Name { get; set; } = string.Empty;

    /// The floor number corresponding to the <summary> segment. </summary>
    [JsonProperty("floor")]
    public int Floor { get; set; }

    /// <summary>The X coordinate of the upper left corner of the clipping range. </summary>
    [JsonProperty("cropX")]
    public int CropX { get; set; }

    /// <summary>The Y coordinate of the upper left corner of the clipping range. </summary>
    [JsonProperty("cropY")]
    public int CropY { get; set; }

    /// <summary>The width of the clipping range. </summary>
    [JsonProperty("cropWidth")]
    public int CropWidth { get; set; }

    /// <summary>The height of the clipping range. </summary>
    [JsonProperty("cropHeight")]
    public int CropHeight { get; set; }

    /// <summary>The X coordinate of the upper left corner of the actual highlighted range of the current floor. </summary>
    [JsonProperty("highlightX")]
    public int HighlightX { get; set; }

    /// <summary>The Y coordinate of the upper left corner of the actual highlighted range of the current floor. </summary>
    [JsonProperty("highlightY")]
    public int HighlightY { get; set; }

    /// <summary>The width of the actual highlighted range of the current floor. </summary>
    [JsonProperty("highlightWidth")]
    public int HighlightWidth { get; set; }

    /// <summary>The height of the actual highlighted range of the current floor. </summary>
    [JsonProperty("highlightHeight")]
    public int HighlightHeight { get; set; }

    /// <summary>The number of feature points recorded in the current feature resource. </summary>
    [JsonProperty("featureCount")]
    public int FeatureCount { get; set; }

    /// <summary>The path to the keypoint file relative to the manifest directory. </summary>
    [JsonProperty("keyPointFile")]
    public string KeyPointFile { get; set; } = string.Empty;

    /// <summary>The path to the feature description file relative to the manifest directory. </summary>
    [JsonProperty("descriptorFile")]
    public string DescriptorFile { get; set; } = string.Empty;
}
