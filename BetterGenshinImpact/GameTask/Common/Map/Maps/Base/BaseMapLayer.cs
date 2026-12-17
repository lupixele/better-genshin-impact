using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition.OpenCv.FeatureMatch;
using BetterGenshinImpact.Core.Recognition.OpenCv.Model;
using BetterGenshinImpact.Helpers;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using OpenCvSharp;

namespace BetterGenshinImpact.GameTask.Common.Map.Maps.Base;

/// <summary>
/// Characteristics of each layer
/// The whole layer and the group layer are shared, and the name, logo, group and template matching <see cref="BaseMapLayerByTemplateMatch"/> have the same meaning.
/// </summary>
public class BaseMapLayer(SceneBaseMap baseMap)
{
    /// <summary>
    /// Human-readable name, mainly used for logging and diagnostics
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// stable unique identifier
    /// </summary>
    public string LayerId { get; set; } = string.Empty;

    /// <summary>
    /// The stable identifier of the group it belongs to
    /// </summary>
    public string LayerGroupId { get; set; } = string.Empty;

    /// <summary>
    /// Hierarchy
    /// </summary>
    public int Floor { get; set; } = 0;

    /// <summary>
    /// Whether the layer is created from the grouped layering list. It only describes the organization of the layers and does not limit the matching algorithm.
    /// </summary>
    public bool IsGroupLayer { get; private init; }

    /// <summary>
    /// The cropping range of the group layer and the coordinates of the entire image. Features only come from this range
    /// </summary>
    public Rect CropRect { get; private init; }

    /// <summary>
    /// The actual highlighted range of grouping and layering, the coordinates of the entire image. Smaller than the clipping range, used to determine whether the point is near the layer
    /// </summary>
    public Rect HighlightRect { get; private init; }

    /// <summary>
    /// All features of the current layer
    /// The entire layer is 32-bit floating point; the grouped layers maintain 8-bit storage and need to be called <see cref="EnsureFeatureLoaded"/> first.
    /// </summary>
    public Mat TrainDescriptors { get; set; } = new();

    /// <summary>
    /// All feature points of the current layer, coordinates of the entire image
    /// </summary>
    public KeyPoint[] TrainKeyPoints { get; set; } = [];

    /// <summary>
    /// Feature blocks after cutting
    /// </summary>
    public KeyPointFeatureBlock[][] SplitBlocks { get; set; } = [];

    /// <summary>
    /// The most recently merged feature block
    /// </summary>
    private KeyPointFeatureBlock? _lastMergedBlock = null;

    /// <summary>
    /// The first load of grouped hierarchical features, the result is whether it is successful or not. After failure, it will no longer be read repeatedly, and the entire layer will be null.
    /// </summary>
    private Lazy<bool>? _groupLayerFeature;

    /// <summary>
    /// Load hierarchical map information from local files
    /// Path Assets\Map
    /// - Teyvat
    ///     - Teyvat_0_2048_SIFT.kp.bin
    ///     - Teyvat_0_2048_SIFT.mat.png
    ///     - Teyvat_-1_2048_SIFT.kp.bin
    ///     - Teyvat_-1_2048_SIFT.mat.png
    /// </summary>
    /// <param name="baseMap"></param>
    /// <returns></returns>
    public static List<BaseMapLayer> LoadLayers(SceneBaseMap baseMap)
    {
        var layers = new List<BaseMapLayer>();
        var layerDir = Path.Combine(Global.Absolute(@"Assets\Map\"), baseMap.Type.ToString());
        if (!Directory.Exists(layerDir))
        {
            return layers;
        }

        var files = Directory.GetFiles(layerDir);
        var validFiles = files.Where(f => (f.EndsWith(".kp.bin") || f.EndsWith(".mat.png"))
                                          && !f.EndsWith("Teyvat_0_256_SIFT.kp.bin")
                                          && !f.EndsWith("Teyvat_0_256_SIFT.mat.png"));
        // Group by floor after parsing, then create BaseMapLayer by floor
        var groupedFiles = validFiles.GroupBy(file =>
        {
            var fileName = Path.GetFileNameWithoutExtension(file);
            var parts = fileName.Split('_');
            if (parts.Length < 3)
            {
                throw new Exception($"There is an unresolved file name in the hierarchical map data folder: {fileName}");
            }

            return int.TryParse(parts[1], out var floor) ? floor : throw new Exception($"There is an unresolved file name in the hierarchical map data folder: {fileName}");
        });

        // Maps that already have grouping and stratification only load the whole map features of layer 0, and layers -1 and -2 are replaced by grouping and stratification.
        if (baseMap.GroupLayers.Count > 0)
        {
            groupedFiles = groupedFiles.Where(group => group.Key == 0);
        }

        foreach (var group in groupedFiles)
        {
            var floor = group.Key;
            var layer = new BaseMapLayer(baseMap)
            {
                Floor = floor,
                Name = floor == 0 ? $"{baseMap.Type} Main map" : $"{baseMap.Type} Floor {floor}",
                LayerId = $"{baseMap.Type}_{floor}",
                LayerGroupId = baseMap.Type.ToString()
            };

            // Find signature file path
            var kpFilePath = group.First(f => f.EndsWith(".kp.bin"));
            var matFilePath = group.First(f => f.EndsWith(".mat.png"));

            SpeedTimer speedTimer = new($"Loading {Path.GetFileNameWithoutExtension(kpFilePath)} map features");
            // Load feature data
            layer.TrainKeyPoints = FeatureStorageHelper.LoadKeyPointArray(kpFilePath) ?? throw new Exception($"Failed to load map data, file: {kpFilePath}");
            speedTimer.Record("Feature points");
            layer.TrainDescriptors = FeatureStorageHelper.LoadDescriptorMat(matFilePath) ?? throw new Exception($"Failed to load map data, file: {matFilePath}");
            speedTimer.Record("Feature description");

            // Cut feature data
            if (baseMap.SplitRow > 0 || baseMap.SplitCol > 0)
            {
                layer.SplitBlocks = KeyPointFeatureBlockHelper.SplitFeatures(baseMap.MapSize, baseMap.SplitRow, baseMap.SplitCol, layer.TrainKeyPoints, layer.TrainDescriptors);
                speedTimer.Record("Cut feature points");
            }

            speedTimer.DebugPrint();

            layers.Add(layer);
        }

        // Sort this list from 0, -1, -2
        layers.Sort((a, b) =>
        {
            if (a.Floor == b.Floor)
            {
                return 0;
            }

            return a.Floor < b.Floor ? 1 : -1;
        });
        return layers;
    }

    /// <summary>
    /// Load grouped layers from layers_sift.json, only the manifest is read, features are loaded on first use
    /// </summary>
    /// <param name="baseMap">The map to which the list belongs</param>
    /// <returns>Group hierarchical list. Returns an empty list</returns> when the list does not exist or is unavailable
    public static IReadOnlyList<BaseMapLayer> LoadGroupLayers(SceneBaseMap baseMap)
    {
        // The directory name belongs to the current resource format. After loading, it is named using GroupLayer and is not bound to SIFT.
        var directory = Path.Combine(Global.Absolute(@"Assets\Map\"), baseMap.Type.ToString(), "layers_sift");
        var manifestPath = Path.Combine(directory, "layers_sift.json");
        if (!File.Exists(manifestPath))
        {
            return [];
        }

        try
        {
            var manifest = JsonConvert.DeserializeObject<GroupLayerManifest>(File.ReadAllText(manifestPath))
                           ?? throw new InvalidDataException("List is empty");
            if (manifest.FormatVersion != GroupLayerManifest.SupportedFormatVersion ||
                manifest.MapType != baseMap.Type.ToString() ||
                manifest.ReferenceWidth != baseMap.MapSize.Width || manifest.ReferenceHeight != baseMap.MapSize.Height)
            {
                throw new InvalidDataException(
                    $"Manifest version {manifest.FormatVersion}, map {manifest.MapType}, basemap {manifest.ReferenceWidth}x{manifest.ReferenceHeight} does not match the current map");
            }

            return manifest.Fragments.Select(fragment => CreateGroupLayer(baseMap, directory, fragment)).ToList();
        }
        catch (Exception e)
        {
            SceneBaseMap.Logger?.LogWarning("[SIFT] {MapType} 的分层地图不可用：{Message}", baseMap.Type, e.Message);
            return [];
        }
    }

    /// <summary>
    /// Create a grouping hierarchy based on the manifest without reading the signature file at this time
    /// </summary>
    private static BaseMapLayer CreateGroupLayer(SceneBaseMap baseMap, string directory, GroupLayerFragmentManifest fragment)
    {
        var layer = new BaseMapLayer(baseMap)
        {
            Name = fragment.Name,
            LayerId = fragment.Id,
            LayerGroupId = fragment.GroupId,
            Floor = fragment.Floor,
            IsGroupLayer = true,
            CropRect = new Rect(fragment.CropX, fragment.CropY, fragment.CropWidth, fragment.CropHeight),
            HighlightRect = new Rect(fragment.HighlightX, fragment.HighlightY, fragment.HighlightWidth, fragment.HighlightHeight)
        };
        layer._groupLayerFeature = new Lazy<bool>(() => layer.LoadGroupLayerFeature(
            Path.Combine(directory, fragment.KeyPointFile),
            Path.Combine(directory, fragment.DescriptorFile),
            fragment.FeatureCount));
        return layer;
    }

    /// <summary>
    /// Make sure the feature is loaded. The file is read when the grouping and layering is first called and is always retained. The entire layer is loaded when it is created.
    /// </summary>
    /// <returns>Returns true if the feature is available. Returns false when the file is missing or damaged, and only prompts once </returns>
    public bool EnsureFeatureLoaded() => _groupLayerFeature?.Value ?? true;

    /// <summary>
    /// Read the grouped and layered features and convert the coordinates in the cropped image into the coordinates of the whole image
    /// </summary>
    private bool LoadGroupLayerFeature(string keyPointPath, string descriptorPath, int featureCount)
    {
        try
        {
            var keyPoints = FeatureStorageHelper.LoadKeyPointArray(keyPointPath) ?? throw new FileNotFoundException("Missing feature point file", keyPointPath);
            for (var i = 0; i < keyPoints.Length; i++)
            {
                keyPoints[i].Pt.X += CropRect.X;
                keyPoints[i].Pt.Y += CropRect.Y;
            }

            // The descriptor maintains 8-bit storage, occupies a quarter of the floating point, and is less than 100 MB after all layers are loaded.
            var descriptors = new Mat(descriptorPath, ImreadModes.Grayscale);
            if (keyPoints.Length != featureCount || descriptors.Rows != featureCount)
            {
                var message = $"The number of features is inconsistent, list {featureCount}, feature points {keyPoints.Length}, descriptor {descriptors.Rows}";
                descriptors.Dispose();
                throw new InvalidDataException(message);
            }

            TrainDescriptors.Dispose();
            (TrainKeyPoints, TrainDescriptors) = (keyPoints, descriptors);
            return true;
        }
        catch (Exception e)
        {
            SceneBaseMap.Logger?.LogWarning("[SIFT] 分层地图 {Name}（{LayerId}）加载失败，已跳过：{Message}", Name, LayerId, e.Message);
            return false;
        }
    }
    
    public static BaseMapLayer LoadLayer(SceneBaseMap baseMap, string kpFilePath, string matFilePath)
    {
        var layer = new BaseMapLayer(baseMap)
        {
            Floor = 0,
            Name = $"{baseMap.Type} Main map",
            LayerId = $"{baseMap.Type}_0",
            LayerGroupId = baseMap.Type.ToString(),
            TrainKeyPoints = FeatureStorageHelper.LoadKeyPointArray(kpFilePath) ?? throw new Exception($"Failed to load map data, file: {kpFilePath}"),
            TrainDescriptors = FeatureStorageHelper.LoadDescriptorMat(matFilePath) ?? throw new Exception($"Failed to load map data, file: {matFilePath}")
        };
        return layer;
    }

    /// <summary>
    /// Select the segmented feature blocks to merge
    /// </summary>
    /// <param name="prevX"></param>
    /// <param name="prevY"></param>
    /// <returns></returns>
    public (KeyPoint[], Mat) ChooseBlocks(float prevX, float prevY)
    {
        if (baseMap.SplitRow <= 0 || baseMap.SplitCol <= 0 || SplitBlocks.Length == 0)
        {
            return (TrainKeyPoints, TrainDescriptors);
        }

        var (cellRow, cellCol) = KeyPointFeatureBlockHelper.GetCellIndex(baseMap.MapSize, baseMap.SplitRow, baseMap.SplitCol, prevX, prevY);
        Debug.WriteLine($"The current coordinates ({prevX},{prevY}) are in the feature block ({cellRow},{cellCol})");
        // Masking and pathfinding will use the same map instance at the same time, and local variables will be obtained first to avoid feature points and descriptors coming from different blocks.
        var mergedBlock = _lastMergedBlock;
        if (mergedBlock == null || mergedBlock.MergedCenterCellRow != cellRow || mergedBlock.MergedCenterCellCol != cellCol)
        {
            Debug.WriteLine($"---------Switch to new feature blocks ({cellRow},{cellCol}) and merge feature points--------");
            mergedBlock = KeyPointFeatureBlockHelper.MergeNeighboringFeatures(SplitBlocks, TrainDescriptors, cellRow, cellCol);
            _lastMergedBlock = mergedBlock;
        }

        return (mergedBlock.KeyPointArray, mergedBlock.Descriptor!);
    }
}