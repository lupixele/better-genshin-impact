using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition.ONNX;
using BetterGenshinImpact.GameTask.GetGridIcons;
using BetterGenshinImpact.Service;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Microsoft.VisualBasic.FileIO;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace BetterGenshinImpact.GameTask.Common.Job;

/// <summary>
/// Item icon ONNX match candidate.
/// </summary>
/// <param name="Name">Candidate name. </param>
/// <param name="Score">Match score. </param>
/// <param name="QualityLevel">Candidate rarity; -1 if unknown or not supported. </param>
internal sealed record ItemIconCandidate(string Name, double Score, int QualityLevel)
{
    /// <summary>
    /// Empty candidate when there is no valid match.
    /// </summary>
    public static readonly ItemIconCandidate Empty = new(string.Empty, double.MinValue, -1);
}

/// <summary>
/// Item icon identifier. The implementation class holds heavy resources such as ONNX sessions,
/// A new instance is created from <see cref="ItemIconRecognizerFactory"/> and the caller is responsible for using up Dispose.
/// </summary>
public interface IItemIconRecognizer : IDisposable
{
    string? Recognize(Mat icon);
}

/// <summary>
/// Item icon identifier factory. Creates a new instance of the recognizer according to the specified pattern.
/// </summary>
public static class ItemIconRecognizerFactory
{
    /// <summary>
    /// Create a recognizer with the current global setting (OtherConfig.ItemIconRecognitionMode).
    /// </summary>
    public static IItemIconRecognizer CreateConfigured()
    {
        // There is no creator of the static factory who can pass parameters and temporarily read the configuration root (see section 5 of task-context-removal.md)
        return Create(ConfigService.Config!.OtherConfig.ItemIconRecognitionMode);
    }

    /// <summary>
    /// Creates a new instance of the recognizer for the specified pattern; the caller is responsible for using up Dispose.
    /// </summary>
    public static IItemIconRecognizer Create(ItemIconRecognitionMode mode)
    {
        return mode switch
        {
            ItemIconRecognitionMode.GridIcon => new GridIconRecognizer(),
            ItemIconRecognitionMode.Item => new ItemRecognizer(),
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unsupported item icon recognition mode")
        };
    }
}

internal sealed class GridIconRecognizer : IItemIconRecognizer
{
    private readonly InferenceSession _session;
    private readonly Dictionary<string, float[]> _prototypes;

    public GridIconRecognizer()
    {
        _session = GridIconsAccuracyTestTask.LoadModel(out _prototypes);
    }

    public string? Recognize(Mat icon)
    {
        return GridIconsAccuracyTestTask.Infer(icon, _session, _prototypes).Item1;
    }

    public void Dispose()
    {
        _session.Dispose();
    }
}

internal sealed class ItemRecognizer : IItemIconRecognizer
{
    private const int InputSize = 125;
    private const double MatchThreshold = 0.75;

    private readonly InferenceSession _session;
    private readonly List<IconPrototype> _prototypes;

    /// <summary>
    /// Icon characteristics loaded from prototype table.
    /// </summary>
    /// <param name="Name">Display name. </param>
    /// <param name="QualityLevel">The rarity of holy relics; -1 for non-holy relics. </param>
    /// <param name="IsRelic">Whether it is a holy relic. </param>
    /// <param name="Embedding">Icon feature vector. </param>
    private sealed record IconPrototype(string Name, int QualityLevel, bool IsRelic, float[] Embedding);

    /// <summary>
    /// Initialize the item icon model and prototype table.
    /// </summary>
    public ItemRecognizer()
    {
        _session = BgiOnnxFactory.CreateCpuOnlyInferenceSession(BgiOnnxModel.ItemIcon);
        try
        {
            _prototypes = LoadIconPrototypes();
        }
        catch
        {
            _session.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Returns the highest scoring match result for the item icon model.
    /// </summary>
    /// <param name="mat">125×125 BGR icon image. </param>
    /// <returns>Highest scoring icon candidate. </returns>
    /// <exception cref="ArgumentOutOfRangeException">The icon size is not 125×125. </exception>
    private ItemIconCandidate Match(Mat mat)
    {
        if (mat.Size().Width != InputSize || mat.Size().Height != InputSize)
        {
            throw new ArgumentOutOfRangeException(nameof(mat), $"The input icon size must be {InputSize}x{InputSize}.");
        }

        using Mat rgb = mat.CvtColor(ColorConversionCodes.BGR2RGB);
        var tensor = new DenseTensor<float>(new[] { 1, 3, InputSize, InputSize });
        for (int y = 0; y < rgb.Height; y++)
        {
            for (int x = 0; x < rgb.Width; x++)
            {
                var pixel = rgb.At<Vec3b>(y, x);
                tensor[0, 0, y, x] = (pixel[0] / 255f - 0.5f) / 0.5f;
                tensor[0, 1, y, x] = (pixel[1] / 255f - 0.5f) / 0.5f;
                tensor[0, 2, y, x] = (pixel[2] / 255f - 0.5f) / 0.5f;
            }
        }

        var inputs = new List<NamedOnnxValue> { NamedOnnxValue.CreateFromTensor("input_image", tensor) };
        using var results = _session.Run(inputs);
        var embedding = results.First(r => r.Name == "embedding");
        float[] feature = embedding.AsEnumerable<float>().ToArray();
        NormalizeVectorInPlace(feature, "Item icon model character vector");

        return _prototypes
            // Each prototype is dot producted with model features; both sides are L2 normalized, and the dot product is cosine similarity.
            .Select(prototype =>
            {
                double score = 0;
                for (int i = 0; i < feature.Length; i++)
                {
                    score += prototype.Embedding[i] * feature[i];
                }

                return new
                {
                    prototype.Name,
                    prototype.QualityLevel,
                    prototype.IsRelic,
                    Score = score
                };
            })
            // Holy relics need to retain the same name and different star levels; other items do not support rarity detection.
            .GroupBy(c => new
            {
                c.Name,
                QualityLevel = c.IsRelic ? c.QualityLevel : -1
            })
            // Only the highest-scoring prototype is retained for each display name as the item score.
            .Select(g => g.OrderByDescending(c => c.Score).First())
            .OrderByDescending(c => c.Score)
            .Select(c => new ItemIconCandidate(c.Name, c.Score, c.IsRelic ? c.QualityLevel : -1))
            .FirstOrDefault() ?? ItemIconCandidate.Empty;
    }

    public string? Recognize(Mat icon)
    {
        var candidate = Match(icon);
        return candidate.Score >= MatchThreshold ? candidate.Name : null;
    }

    public void Dispose()
    {
        _session.Dispose();
    }

    /// <summary>
    /// Loads icon characteristics from the current icon prototype CSV.
    /// </summary>
    /// <returns>Icon prototype list. </returns>
    private static List<IconPrototype> LoadIconPrototypes()
    {
        using var parser = new TextFieldParser(Global.Absolute(@"Assets\Model\ItemV2\item.csv"), Encoding.UTF8)
        {
            TextFieldType = FieldType.Delimited,
            HasFieldsEnclosedInQuotes = true,
            TrimWhiteSpace = false
        };
        parser.SetDelimiters(",");

        var headers = parser.ReadFields();
        if (headers == null)
        {
            throw new InvalidDataException("ItemV2/item.csv 为空或缺少表头行。");
        }
        int nameIndex = Array.FindIndex(headers, h => string.Equals(h?.Trim(), "item_name", StringComparison.OrdinalIgnoreCase));
        int itemClassIdIndex = Array.FindIndex(headers, h => string.Equals(h?.Trim(), "item_class_id", StringComparison.OrdinalIgnoreCase));
        int qualityLevelIndex = Array.FindIndex(headers, h => string.Equals(h?.Trim(), "quality_level", StringComparison.OrdinalIgnoreCase));
        int embeddingIndex = Array.FindIndex(headers, h => string.Equals(h?.Trim(), "embedding", StringComparison.OrdinalIgnoreCase));

        if (nameIndex < 0 || itemClassIdIndex < 0 || qualityLevelIndex < 0 || embeddingIndex < 0)
        {
            throw new InvalidDataException("ItemV2/item.csv 缺少必要字段：item_name、item_class_id、quality_level 或 embedding。");
        }

        List<IconPrototype> prototypes = [];
        while (!parser.EndOfData)
        {
            var columns = parser.ReadFields();
            if (columns == null)
            {
                continue;
            }

            if (columns.Length <= Math.Max(Math.Max(nameIndex, itemClassIdIndex), Math.Max(qualityLevelIndex, embeddingIndex)))
            {
                throw new InvalidDataException("ItemV2/item.csv 存在字段数量不足的数据行。");
            }
            prototypes.Add(ParseIconPrototype(columns, nameIndex, itemClassIdIndex, qualityLevelIndex, embeddingIndex));
        }

        return prototypes;
    }

    /// <summary>
    /// Parse CSV rows into icon prototypes.
    /// </summary>
    /// <param name="columns">CSV Current row field. </param>
    /// <param name="nameIndex">Name column index. </param>
    /// <param name="itemClassIdIndex">Categorical column index. </param>
    /// <param name="qualityLevelIndex">Rarity column index. </param>
    /// <param name="embeddingIndex">embedding column index. </param>
    /// <returns>Icon prototype. </returns>
    private static IconPrototype ParseIconPrototype(string[] columns, int nameIndex, int itemClassIdIndex, int qualityLevelIndex, int embeddingIndex)
    {
        string name = columns[nameIndex].Trim();
        string classId = columns[itemClassIdIndex].Trim();
        bool isRelic = classId.StartsWith("relic:", StringComparison.OrdinalIgnoreCase);
        int qualityLevel = isRelic && int.TryParse(columns[qualityLevelIndex].Trim(), out var parsedQualityLevel)
            ? parsedQualityLevel
            : -1;
        string embedding = columns[embeddingIndex].Trim();
        var bytes = Convert.FromBase64String(embedding);
        int totalFloats = bytes.Length / sizeof(float);
        float[] flatData = new float[totalFloats];
        Buffer.BlockCopy(bytes, 0, flatData, 0, bytes.Length);
        NormalizeVectorInPlace(flatData, $"Item icon prototype vector {name}");
        return new IconPrototype(name, qualityLevel, isRelic, flatData);
    }

    /// <summary>
    /// Do L2 normalization on the vector.
    /// </summary>
    /// <param name="vector">The vector to be normalized. </param>
    /// <param name="name">The vector name in the exception message. </param>
    /// <exception cref="InvalidDataException">The L2 norm of the vector is 0. </exception>
    private static void NormalizeVectorInPlace(float[] vector, string name)
    {
        double norm2 = 0;
        foreach (float value in vector)
        {
            norm2 += (double)value * value;
        }

        double norm = Math.Sqrt(norm2);
        if (norm <= 1e-12)
        {
            throw new InvalidDataException($"The L2 norm of {name} is 0.");
        }

        for (int i = 0; i < vector.Length; i++)
        {
            vector[i] = (float)(vector[i] / norm);
        }
    }
}
