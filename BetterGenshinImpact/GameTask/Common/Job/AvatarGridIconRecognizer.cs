using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition.ONNX;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Microsoft.VisualBasic.FileIO;
using Newtonsoft.Json;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace BetterGenshinImpact.GameTask.Common.Job;

/// <summary>
/// Character avatar model identification candidates.
/// </summary>
/// <param name="CharacterName">The standard name of the character. </param>
/// <param name="ElementType">Role element type, element_type from avatar.csv. </param>
/// <param name="Score">The cosine similarity between the candidate and the input avatar embedding. </param>
internal sealed record AvatarGridIconCandidate(string CharacterName, string ElementType, double Score)
{
    /// <summary>
    /// Empty result used when no valid candidate was matched.
    /// </summary>
    public static readonly AvatarGridIconCandidate Empty = new(string.Empty, string.Empty, double.MinValue);
}

/// <summary>
/// Character avatar recognizer.
/// </summary>
/// <remarks>
/// Use <c>Assets\Model\AvatarGridIcon\avatar.onnx</c> to extract avatar features,
/// Then perform cosine similarity identification with the character prototype vector in <c>Assets\Model\AvatarGridIcon\avatar.csv</c>.
/// The element classification output order is defined by ONNX custom metadata <c>element_types</c>.
/// </remarks>
internal sealed class AvatarGridIconRecognizer : IDisposable
{
    private const int InputSize = 115;
    private const int ElementRoiSize = 48;
    private const int ElementInputSize = 64;
    private const string PrototypePath = @"Assets\Model\AvatarGridIcon\avatar.csv";
    private const string ElementTypesMetadataKey = "element_types";

    private readonly InferenceSession _session;
    private readonly List<AvatarPrototype> _prototypes;
    private readonly string[] _elementTypes;

    private sealed record AvatarPrototype(string CharacterName, string ElementType, string WeaponType, float[] Embedding);

    /// <summary>
    /// Initialize the avatar ONNX model session and load the character avatar prototype table.
    /// </summary>
    public AvatarGridIconRecognizer()
    {
        _session = App.ServiceProvider.GetRequiredService<BgiOnnxFactory>()
            .CreateInferenceSession(BgiOnnxModel.AvatarGridIcon);
        try
        {
            _prototypes = LoadPrototypes();
            _elementTypes = ParseElementTypes(_session.ModelMetadata.CustomMetadataMap);
        }
        catch
        {
            _session.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Identify a role grid and return the role candidate with the highest similarity.
    /// </summary>
    /// <param name="mat">Character avatar grid cropped image, BGR format; the method will internally resize to 115x115. </param>
    /// <returns>Identify candidates based on the highest score after aggregation of character names. </returns>
    public AvatarGridIconCandidate Recognize(Mat mat)
    {
        var (imageTensor, elementImageTensor) = CreateInputTensors(mat);
        return Recognize(imageTensor, elementImageTensor, false);
    }

    /// <summary>
    /// Use independently cropped avatars and element icons to identify characters; override element types in the prototype table with element classification headers when needed.
    /// </summary>
    public AvatarGridIconCandidate Recognize(Mat avatarMat, Mat elementMat, bool recognizeElementType)
    {
        using Mat resizedAvatar = avatarMat.Resize(new Size(InputSize, InputSize));
        using Mat resizedElement = elementMat.Resize(new Size(ElementInputSize, ElementInputSize));
        var imageTensor = CreateNormalizedRgbTensor(resizedAvatar);
        var elementImageTensor = CreateNormalizedRgbTensor(resizedElement);
        return Recognize(imageTensor, elementImageTensor, recognizeElementType);
    }

    private AvatarGridIconCandidate Recognize(
        DenseTensor<float> imageTensor,
        DenseTensor<float> elementImageTensor,
        bool recognizeElementType)
    {
        var inputs = new List<NamedOnnxValue>
        {
            NamedOnnxValue.CreateFromTensor("input_image", imageTensor),
            NamedOnnxValue.CreateFromTensor("input_element_image", elementImageTensor)
        };
        using var results = _session.Run(inputs);
        float[] feature = results.First(r => r.Name == "embedding").AsEnumerable<float>().ToArray();
        NormalizeVectorInPlace(feature);

        var candidate = _prototypes
            // The embeddings on both sides have been L2 normalized, and the dot product is the cosine similarity.
            .Select(prototype =>
            {
                double score = 0;
                for (int i = 0; i < feature.Length; i++)
                {
                    score += prototype.Embedding[i] * feature[i];
                }

                return new AvatarGridIconCandidate(prototype.CharacterName, prototype.ElementType, score);
            })
            .GroupBy(candidate => candidate.CharacterName)
            .Select(group => group.OrderByDescending(candidate => candidate.Score).First())
            .OrderByDescending(candidate => candidate.Score)
            .FirstOrDefault() ?? AvatarGridIconCandidate.Empty;

        if (!recognizeElementType || candidate == AvatarGridIconCandidate.Empty)
        {
            return candidate;
        }

        var logits = results.First(result => result.Name == "element_logits").AsEnumerable<float>().ToArray();
        var predictedElementType = PredictElementType(logits, _elementTypes);
        return candidate with { ElementType = predictedElementType };
    }

    internal static string[] ParseElementTypes(IReadOnlyDictionary<string, string> metadata)
    {
        if (!metadata.TryGetValue(ElementTypesMetadataKey, out string? serializedElementTypes))
        {
            throw new InvalidOperationException(
                $"Character avatar model is missing required metadata: {ElementTypesMetadataKey}");
        }

        string[]? elementTypes;
        try
        {
            elementTypes = JsonConvert.DeserializeObject<string[]>(serializedElementTypes);
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException(
                $"Character avatar model metadata {ElementTypesMetadataKey} is not a valid JSON string array.",
                exception);
        }

        if (elementTypes is null || elementTypes.Length == 0)
        {
            throw new InvalidOperationException(
                $"Character avatar model metadata {ElementTypesMetadataKey} must be a non-empty string array.");
        }

        if (elementTypes.Any(string.IsNullOrWhiteSpace))
        {
            throw new InvalidOperationException(
                $"Character avatar model metadata {ElementTypesMetadataKey} cannot contain empty tags.");
        }

        return elementTypes;
    }

    internal static string PredictElementType(IReadOnlyList<float> logits, IReadOnlyList<string> elementTypes)
    {
        if (logits.Count == 0 || logits.Count != elementTypes.Count)
        {
            throw new InvalidOperationException(
                $"The number of output elements of the character avatar model is abnormal: logits={logits.Count}, elements={elementTypes.Count}");
        }

        int predictedIndex = 0;
        for (int index = 1; index < logits.Count; index++)
        {
            if (logits[index] > logits[predictedIndex])
            {
                predictedIndex = index;
            }
        }
        return elementTypes[predictedIndex];
    }

    /// <summary>
    /// Two input tensors, avatars and element icons, are generated according to the model training protocol.
    /// </summary>
    /// <remarks>
    /// The full avatar scales to 115x115; the element input must be cropped 48x48 from the upper left corner of the image and scaled to 64x64.
    /// Both inputs perform BGR→RGB and [-1,1] normalization, and the elemental input cannot be replaced by a complete avatar.
    /// </remarks>
    internal static (DenseTensor<float> Image, DenseTensor<float> ElementImage) CreateInputTensors(Mat mat)
    {
        using Mat resized = mat.Resize(new Size(InputSize, InputSize));
        using Mat elementRoi = resized.SubMat(0, ElementRoiSize, 0, ElementRoiSize);
        using Mat resizedElementRoi = elementRoi.Resize(new Size(ElementInputSize, ElementInputSize));
        return (CreateNormalizedRgbTensor(resized), CreateNormalizedRgbTensor(resizedElementRoi));
    }

    private static DenseTensor<float> CreateNormalizedRgbTensor(Mat bgr)
    {
        using Mat rgb = bgr.CvtColor(ColorConversionCodes.BGR2RGB);
        var tensor = new DenseTensor<float>(new[] { 1, 3, rgb.Height, rgb.Width });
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

        return tensor;
    }

    /// <summary>
    /// Get the element type of the specified role
    /// </summary>
    /// <param name="characterName">The standard name of the character. </param>
    /// <returns>Character element type. </returns>
    public string GetElementType(string characterName)
    {
        return _prototypes.First(prototype => prototype.CharacterName == characterName).ElementType;
    }

    /// <summary>
    /// Gets the weapon filter type for the specified character.
    /// </summary>
    /// <param name="characterName">The standard name of the character. </param>
    /// <returns><c>avatar.csv</c> of <c>weapon_type</c>, for example "one-handed sword". </returns>
    public string GetWeaponType(string characterName)
    {
        return _prototypes.First(prototype => prototype.CharacterName == characterName).WeaponType;
    }

    /// <summary>
    /// Load character avatar prototype vector from avatar.csv.
    /// </summary>
    /// <returns>Character avatar prototype list. </returns>
    private static List<AvatarPrototype> LoadPrototypes()
    {
        using var parser = new TextFieldParser(Global.Absolute(PrototypePath), Encoding.UTF8)
        {
            TextFieldType = FieldType.Delimited,
            HasFieldsEnclosedInQuotes = true,
            TrimWhiteSpace = false
        };
        parser.SetDelimiters(",");

        var headers = parser.ReadFields()!;
        int characterNameIndex = Array.FindIndex(headers, h => string.Equals(h?.Trim(), "character_name", StringComparison.OrdinalIgnoreCase));
        int elementTypeIndex = Array.FindIndex(headers, h => string.Equals(h?.Trim(), "element_type", StringComparison.OrdinalIgnoreCase));
        int weaponTypeIndex = Array.FindIndex(headers, h => string.Equals(h?.Trim(), "weapon_type", StringComparison.OrdinalIgnoreCase));
        int embeddingIndex = Array.FindIndex(headers, h => string.Equals(h?.Trim(), "embedding", StringComparison.OrdinalIgnoreCase));

        List<AvatarPrototype> prototypes = [];
        while (!parser.EndOfData)
        {
            var columns = parser.ReadFields()!;
            var bytes = Convert.FromBase64String(columns[embeddingIndex].Trim());
            int totalFloats = bytes.Length / sizeof(float);
            float[] embedding = new float[totalFloats];
            Buffer.BlockCopy(bytes, 0, embedding, 0, bytes.Length);
            NormalizeVectorInPlace(embedding);
            prototypes.Add(new AvatarPrototype(
                columns[characterNameIndex].Trim(),
                columns[elementTypeIndex].Trim(),
                columns[weaponTypeIndex].Trim(),
                embedding));
        }

        return prototypes;
    }

    /// <summary>
    /// Perform L2 normalization on the embedding vector to facilitate subsequent calculation of cosine similarity using dot product.
    /// </summary>
    /// <param name="vector">The vector to be normalized. </param>
    private static void NormalizeVectorInPlace(float[] vector)
    {
        double norm2 = 0;
        foreach (float value in vector)
        {
            norm2 += (double)value * value;
        }

        double norm = Math.Sqrt(norm2);
        for (int i = 0; i < vector.Length; i++)
        {
            vector[i] = (float)(vector[i] / norm);
        }
    }

    /// <summary>
    /// Release the ONNX inference session.
    /// </summary>
    public void Dispose()
    {
        _session.Dispose();
    }
}
