using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition.ONNX;
using BetterGenshinImpact.GameTask.Common.Map.Maps.Base;
using Microsoft.Extensions.Logging;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Newtonsoft.Json;
using OpenCvSharp;

namespace BetterGenshinImpact.GameTask.Common.Map.MiniMap;

/// <summary>Minimap area classifier. Enter a small map and return the most likely search range within the current map based on probability, without involving feature matching. </summary>
internal sealed class MiniMapRegionClassifier
{
    /// <summary>Category mapping file. </summary>
    private const string RoutesPath = @"Assets\Model\Map\minimap_routes.json";

    /// <summary>Model input side length. </summary>
    private const int InputSize = 128;

    /// <summary>A globally shared instance. It is null when the resource is missing or does not match. It will only be loaded and prompted once when it is used for the first time. </summary>
    private static readonly Lazy<MiniMapRegionClassifier?> SharedLazy = new(TryLoad);

    /// <summary>CPU inference session, can be called concurrently. </summary>
    private readonly InferenceSession _session;

    /// <summary>The search range and order of each category are consistent with the model output. </summary>
    private readonly MiniMapRegion[] _regions;

    /// <summary>Load the model and mapping, and throw an exception when the two do not match. </summary>
    private MiniMapRegionClassifier()
    {
        var routes = JsonConvert.DeserializeObject<MiniMapRoutes>(File.ReadAllText(Global.Absolute(RoutesPath)))
                     ?? throw new InvalidDataException("Category mapping file is empty");
        SurfaceGrid = routes.SurfaceGrid;
        _regions = routes.Classes.Select(key => CreateRegion(key, routes)).ToArray();

        // Classification is only executed when there is no previous point, and the time consumption is much less than that of feature matching. A single thread is used to avoid idling of the thread pool.
        _session = BgiOnnxFactory.CreateCpuOnlyInferenceSession(BgiOnnxModel.MiniMapClassify, options =>
        {
            options.IntraOpNumThreads = 1;
            options.InterOpNumThreads = 1;
        });

        // The order of categories determines the search scope and cannot be used if it is inconsistent with the model. The format of names is {0: 'a', 1: 'b'}
        var names = Regex.Matches(_session.ModelMetadata.CustomMetadataMap["names"], @"\d+:\s*'([^']*)'")
            .Select(match => match.Groups[1].Value);
        if (!names.SequenceEqual(routes.Classes))
        {
            _session.Dispose();
            throw new InvalidDataException("The classification model is inconsistent with the categories of the category mapping file");
        }
    }

    /// <summary>A globally shared instance. null if the resource is missing or does not match. </summary>
    public static MiniMapRegionClassifier? Shared => SharedLazy.Value;

    /// <summary>The division method of map table numbers needs to be checked with the map before use. </summary>
    public MiniMapSurfaceGrid SurfaceGrid { get; }

    /// <summary>Specifies whether the map has multiple zones. Classification is meaningless when there is only one partition. </summary>
    public bool HasMultipleRegions(MapTypes mapType) => _regions.Count(region => region.MapType == mapType) > 1;

    /// <summary>Returns the partitions with the highest probability in the current map, arranged from high to low. </summary>
    /// <param name="miniMap">The mini map is connected to a square and has three BGR channels. </param>
    /// <param name="mapType">Current map. Filter by map first and then take the top few to avoid the spots being taken up by other maps. </param>
    /// <param name="count"> Returns the quantity. </param>
    public IReadOnlyList<MiniMapRegion> Classify(Mat miniMap, MapTypes mapType, int count)
    {
        // Consistent with the training data: the circle is filled with black, interpolated and scaled by area, RGB channel, pixel value normalized to 0~1
        using var mask = new Mat(miniMap.Size(), MatType.CV_8UC1, Scalar.Black);
        Cv2.Circle(mask, miniMap.Width / 2, miniMap.Height / 2, miniMap.Width / 2, Scalar.White, -1);
        using var masked = new Mat(miniMap.Size(), miniMap.Type(), Scalar.Black);
        miniMap.CopyTo(masked, mask);
        using var resized = new Mat();
        Cv2.Resize(masked, resized, new Size(InputSize, InputSize), interpolation: InterpolationFlags.Area);
        using var blob = OpenCvSharp.Dnn.CvDnn.BlobFromImage(resized, 1.0 / 255, swapRB: true, crop: false);

        var input = new float[3 * InputSize * InputSize];
        Marshal.Copy(blob.Data, input, 0, input.Length);
        using var results = _session.Run(
        [
            NamedOnnxValue.CreateFromTensor("images", new DenseTensor<float>(input, [1, 3, InputSize, InputSize]))
        ]);

        // The output is already probability, no need to do Softmax anymore
        var probabilities = results[0].AsEnumerable<float>().ToArray();
        return _regions
            .Select((region, index) => (Region: region, Probability: probabilities[index]))
            .Where(item => item.Region.MapType == mapType)
            .OrderByDescending(item => item.Probability)
            .Take(count)
            .Select(item => item.Region)
            .ToList();
    }

    /// <summary>Convert the category mapping into a search scope, merge the categories and expand all members. </summary>
    private static MiniMapRegion CreateRegion(string classKey, MiniMapRoutes routes)
    {
        if (routes.SurfaceGrid.Cells.TryGetValue(classKey, out var cells))
        {
            return new MiniMapRegion(classKey, MapTypesExtensions.ParseFromName(routes.SurfaceGrid.MapType), cells, []);
        }

        // Members of the same category are all on the same map
        var members = routes.Routes[classKey].Members;
        var mapType = members[0].MapType ?? throw new InvalidDataException($"Category {classKey} Missing map or map table number");
        var layers = members
            .Where(member => member.GroupId != null)
            .SelectMany(member => member.Floors.Select(floor => (member.GroupId!, floor.Floor)))
            .ToList();
        return new MiniMapRegion(classKey, MapTypesExtensions.ParseFromName(mapType), [], layers);
    }

    /// <summary>Disable classification when loading fails, and change positioning to full image matching. </summary>
    private static MiniMapRegionClassifier? TryLoad()
    {
        try
        {
            return new MiniMapRegionClassifier();
        }
        catch (Exception e)
        {
            SceneBaseMap.Logger?.LogWarning("Minimap area classification is not available, full map matching will be used: {Message}", e.Message);
            return null;
        }
    }
}
