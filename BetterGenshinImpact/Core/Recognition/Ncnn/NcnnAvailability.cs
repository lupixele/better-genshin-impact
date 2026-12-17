using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition.ONNX;

namespace BetterGenshinImpact.Core.Recognition.Ncnn;

/// <summary>The ready state of a single ncnn model product. </summary>
public sealed record NcnnAssetItem(string DisplayName, string Usage, bool Ready, string Detail);

/// <summary>ncnn product readiness status grouped by purpose. </summary>
public sealed record NcnnAssetGroup(string Name, int ReadyCount, int TotalCount, IReadOnlyList<NcnnAssetItem> Items)
{
    public bool IsReady => ReadyCount == TotalCount;
    public string Summary => $"{Name} {ReadyCount}/{TotalCount}";
}

/// <summary>
///     Availability detection of ncnn backend: only file system check is performed, and <c>ncnn_shim.dll</c> is not loaded.
///     (The library is statically linked to Vulkan and intentionally not unloaded, and probing should not trigger loading and pipeline initialization).
/// </summary>
public sealed class NcnnAvailability
{
    private static readonly (BgiOnnxModel Model, string Display, string Usage)[] YoloModels =
    [
        (BgiOnnxModel.BgiWorld, "World object detection", "Pickup · End of battle detection"),
        (BgiOnnxModel.BgiFish, "Fish detection", "automatic fishing"),
        (BgiOnnxModel.BgiMine, "Ore testing", "Mining"),
        (BgiOnnxModel.BgiTree, "Ancient tree detection", "Auto Domain"),
        (BgiOnnxModel.BgiQClassify, "Q skill classification", "Auto Combat"),
        (BgiOnnxModel.BgiAvatarSide, "Team avatar classification", "Auto Combat"),
        (BgiOnnxModel.BgiEClassify, "E Skill Classification", "Auto Combat")
    ];

    /// <summary>OCR model directory (absolute path), shared by diagnostic detection and assembly paths. </summary>
    public static string OcrModelDirectory => NcnnModelPaths.OcrModelDirectory;

    private NcnnAvailability(bool shimReady, string shimPath, IReadOnlyList<NcnnAssetGroup> groups)
    {
        ShimReady = shimReady;
        ShimPath = shimPath;
        Groups = groups;
    }

    public bool ShimReady { get; }
    public string ShimPath { get; }
    public IReadOnlyList<NcnnAssetGroup> Groups { get; }
    public int ReadyCount => Groups.Sum(group => group.ReadyCount);
    public int TotalCount => Groups.Sum(group => group.TotalCount);
    public bool IsReady => ShimReady && ReadyCount == TotalCount;

    public string Summary
    {
        get
        {
            if (!ShimReady) return "ncnn 运行库缺失 · 必须补齐 ncnn_shim.dll（需含 create_ex / infer_ex 的新版本）";
            var ocrReady = Groups.Where(group => group.Name.StartsWith("OCR", StringComparison.Ordinal)).Sum(group => group.ReadyCount);
            var ocrTotal = Groups.Where(group => group.Name.StartsWith("OCR", StringComparison.Ordinal)).Sum(group => group.TotalCount);
            var yoloReady = ReadyCount - ocrReady;
            var yoloTotal = TotalCount - ocrTotal;
            return IsReady
                ? $"ncnn is ready · OCR{ocrReady}/{ocrTotal} · YOLO {yoloReady}/{yoloTotal}"
                : $"ncnn part of the product is missing · OCR{ocrReady}/{ocrTotal} · YOLO {yoloReady}/{yoloTotal}";
        }
    }

    public static NcnnAvailability Detect()
    {
        // shim uses NuGet native package standard parsing (naked name loading), and availability is subject to export detection.
        var shimReady = NcnnShim.IsSupported();
        var shimText = "NuGet 包 BetterGI.NcnnShim（runtimes/win-x64/native/ncnn_shim.dll）";
        var ocrDir = NcnnModelPaths.OcrModelDirectory;

        return new NcnnAvailability(shimReady, shimText,
        [
            BuildGroup("OCR text detection", [BuildItem(
                ocrDir, "det_dyn", "Text Detection · Dynamic Shapes", "All OCR text positioning")]),
            BuildGroup("OCR text recognition", [BuildItem(
                ocrDir, "rec_dyn", "Text recognition · dynamic shapes", "Decoding OCR results")]),
            BuildGroup("YOLO detection and classification", YoloModels.Select(def => BuildItem(
                NcnnModelPaths.YoloModelDirectory(def.Model),
                Path.GetFileNameWithoutExtension(def.Model.ModalPath), def.Display, def.Usage)))
        ]);
    }

    private static NcnnAssetGroup BuildGroup(string name, IEnumerable<NcnnAssetItem> items)
    {
        var list = items.ToArray();
        return new NcnnAssetGroup(name, list.Count(item => item.Ready), list.Length, list);
    }

    private static NcnnAssetItem BuildItem(string directory, string stem, string display, string usage)
    {
        var paramPath = Path.Combine(directory, stem + ".param");
        var modelPath = Path.Combine(directory, stem + ".bin");
        var hasParam = File.Exists(paramPath);
        var hasModel = File.Exists(modelPath);
        var ready = hasParam && hasModel;
        return new NcnnAssetItem(display, usage, ready, ready
            ? "ncnn is ready"
            : !hasParam && !hasModel ? "Product missing" : "The product is incomplete");
    }
}
