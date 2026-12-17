using BetterGenshinImpact.Core.Recognition;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;

namespace BetterGenshinImpact.Service;

public sealed record RecognitionTemplateDraft
{
    public const double DefaultThreshold = 0.8;
    public const TemplateMatchModes DefaultTemplateMatchMode = TemplateMatchModes.CCoeffNormed;
    public const string DefaultMaskColor = "#00FF00";
    public const int DefaultBinaryThreshold = 128;
    public const int DefaultMaxMatchCount = -1;
    public const SearchAnchorMode DefaultSearchAnchorMode = SearchAnchorMode.Auto;
    public const int DefaultSearchExpand = 10;

    public required string JsonPath { get; init; }

    public required string AssetsRootPath { get; init; }

    public required string ObjectName { get; init; }

    public required string TemplateFileName { get; init; }

    public required Rect Selection { get; init; }

    public required int ReferenceWidth { get; init; }

    public required int ReferenceHeight { get; init; }

    public double Threshold { get; init; } = DefaultThreshold;

    public TemplateMatchModes TemplateMatchMode { get; init; } = DefaultTemplateMatchMode;

    public bool Use3Channels { get; init; }

    public bool UseMask { get; init; }

    public string MaskColor { get; init; } = DefaultMaskColor;

    public bool UseBinaryMatch { get; init; }

    public int BinaryThreshold { get; init; } = DefaultBinaryThreshold;

    public int MaxMatchCount { get; init; } = DefaultMaxMatchCount;

    public bool DrawOnWindow { get; init; }

    public SearchAnchorMode SearchAnchorMode { get; init; } = DefaultSearchAnchorMode;

    /// <summary>
    /// Refers to the independent search box in the canvas coordinate system; when empty, the template selection is used as the base search box.
    /// </summary>
    public Rect? ReferenceSearchBox { get; init; }

    public int SearchExpandWidth { get; init; } = DefaultSearchExpand;

    public int SearchExpandHeight { get; init; } = DefaultSearchExpand;

    /// <summary>
    /// The four-sided expansion ratio calculated based on the width and height of the current screenshot, 0.05 means 5%; when there is a value, it takes precedence over pixel expansion.
    /// </summary>
    public SearchExpandRatio? SearchExpandPercent { get; init; }
}

public sealed record RecognitionTemplateSavePlan(
    string JsonPath,
    string ImagePath,
    string JsonContent,
    Rect Selection,
    int ReferenceWidth,
    int ReferenceHeight,
    IReadOnlyList<string> Conflicts);

/// <summary>
/// Responsible for verifying and writing the Recognition template image and JSON configuration consistently.
/// </summary>
public sealed class RecognitionTemplateAssetService
{
    private static readonly UTF8Encoding Utf8WithoutBom = new(false);
    private const string FallbackResolutionFolder = "1920x1080";

    public RecognitionTemplateSavePlan Prepare(RecognitionTemplateDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);

        var jsonPath = NormalizeJsonPath(draft.JsonPath);
        var assetsRootPath = NormalizeDirectoryPath(draft.AssetsRootPath, "Assets root directory");
        var objectName = draft.ObjectName.Trim();
        var templateFileName = draft.TemplateFileName.Trim();

        ValidateObjectName(objectName);
        ValidateTemplateFileName(templateFileName);
        ValidateRecognitionParameters(draft);

        var resolutionDirectory = Path.GetFullPath(Path.Combine(assetsRootPath, FallbackResolutionFolder));
        var imagePath = Path.GetFullPath(Path.Combine(resolutionDirectory, templateFileName));
        EnsureChildPath(resolutionDirectory, imagePath);

        var root = LoadOrCreateRoot(jsonPath);
        var objects = GetOrCreateObjects(root);
        var conflicts = FindConflicts(objects, objectName, templateFileName, imagePath);

        objects[objectName] = BuildObjectConfig(draft, templateFileName);
        var jsonContent = root.ToString(Formatting.Indented) + Environment.NewLine;

        // Deserialize once with the existing type to detect in advance the incompatibility between the generated structure and the current Recognition.json model.
        _ = JsonConvert.DeserializeObject<RecognitionObjectJsonFile>(jsonContent)
            ?? throw new InvalidOperationException("The generated Recognition.json configuration cannot be parsed.");

        return new RecognitionTemplateSavePlan(
            jsonPath,
            imagePath,
            jsonContent,
            draft.Selection,
            draft.ReferenceWidth,
            draft.ReferenceHeight,
            conflicts);
    }

    public void Commit(RecognitionTemplateSavePlan plan, Mat screenshot)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(screenshot);

        if (screenshot.Width != plan.ReferenceWidth || screenshot.Height != plan.ReferenceHeight)
        {
            throw new InvalidOperationException("The size of the screenshot has changed, please reopen the template material production window.");
        }

        ValidateSelection(plan.Selection, screenshot.Width, screenshot.Height);

        using var cropped = new Mat(screenshot, plan.Selection);
        if (!Cv2.ImEncode(".png", cropped, out var imageBytes))
        {
            throw new IOException("Template image encoding failed.");
        }

        var jsonDirectory = Path.GetDirectoryName(plan.JsonPath)
                            ?? throw new InvalidOperationException("Recognition.json path is missing a parent directory.");
        var imageDirectory = Path.GetDirectoryName(plan.ImagePath)
                             ?? throw new InvalidOperationException("The template image path is missing a parent directory.");
        Directory.CreateDirectory(jsonDirectory);
        Directory.CreateDirectory(imageDirectory);

        var operationId = Guid.NewGuid().ToString("N");
        var jsonTempPath = Path.Combine(jsonDirectory, $".{Path.GetFileName(plan.JsonPath)}.{operationId}.tmp");
        var imageTempPath = Path.Combine(imageDirectory, $".{Path.GetFileName(plan.ImagePath)}.{operationId}.tmp");
        var jsonBackupPath = jsonTempPath + ".bak";
        var imageBackupPath = imageTempPath + ".bak";
        var jsonExisted = File.Exists(plan.JsonPath);
        var imageExisted = File.Exists(plan.ImagePath);
        var jsonCommitted = false;
        var imageCommitted = false;
        var keepJsonBackup = false;
        var keepImageBackup = false;

        try
        {
            File.WriteAllText(jsonTempPath, plan.JsonContent, Utf8WithoutBom);
            File.WriteAllBytes(imageTempPath, imageBytes);

            if (jsonExisted)
            {
                File.Copy(plan.JsonPath, jsonBackupPath, true);
            }

            if (imageExisted)
            {
                File.Copy(plan.ImagePath, imageBackupPath, true);
            }

            // Submit the image first to ensure that the referenced file already exists when JSON takes effect.
            File.Move(imageTempPath, plan.ImagePath, true);
            imageCommitted = true;

            File.Move(jsonTempPath, plan.JsonPath, true);
            jsonCommitted = true;
        }
        catch (Exception writeException)
        {
            var jsonRestored = RestoreFile(plan.JsonPath, jsonBackupPath, jsonExisted, jsonCommitted);
            var imageRestored = RestoreFile(plan.ImagePath, imageBackupPath, imageExisted, imageCommitted);
            keepJsonBackup = !jsonRestored && File.Exists(jsonBackupPath);
            keepImageBackup = !imageRestored && File.Exists(imageBackupPath);
            if (!jsonRestored || !imageRestored)
            {
                throw new IOException(
                    $"Template material writing failed and could not be fully rolled back. Please check the destination file; the backup files retained are: {jsonBackupPath}, {imageBackupPath}",
                    writeException);
            }

            throw;
        }
        finally
        {
            TryDelete(jsonTempPath);
            TryDelete(imageTempPath);
            if (!keepJsonBackup)
            {
                TryDelete(jsonBackupPath);
            }

            if (!keepImageBackup)
            {
                TryDelete(imageBackupPath);
            }
        }
    }

    public static string GetImageOutputPath(string assetsRootPath, string templateFileName)
    {
        if (string.IsNullOrWhiteSpace(assetsRootPath) || string.IsNullOrWhiteSpace(templateFileName))
        {
            return string.Empty;
        }

        try
        {
            return Path.GetFullPath(Path.Combine(assetsRootPath.Trim(), FallbackResolutionFolder, templateFileName.Trim()));
        }
        catch
        {
            return string.Empty;
        }
    }

    private static JObject LoadOrCreateRoot(string jsonPath)
    {
        if (!File.Exists(jsonPath))
        {
            return new JObject
            {
                ["version"] = 1,
                ["objects"] = new JObject()
            };
        }

        var json = File.ReadAllText(jsonPath, Encoding.UTF8);
        try
        {
            return JObject.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"Recognition.json format error: {ex.Message}", ex);
        }
    }

    private static JObject GetOrCreateObjects(JObject root)
    {
        if (root["objects"] is JObject objects)
        {
            return objects;
        }

        if (root["objects"] != null)
        {
            throw new InvalidOperationException("The objects of Recognition.json must be JSON objects.");
        }

        objects = new JObject();
        root["objects"] = objects;
        return objects;
    }

    private static IReadOnlyList<string> FindConflicts(JObject objects, string objectName, string templateFileName, string imagePath)
    {
        var conflicts = new List<string>();
        if (objects.Property(objectName, StringComparison.Ordinal) != null)
        {
            conflicts.Add($"Object configuration '{objectName}' already exists");
        }

        if (File.Exists(imagePath))
        {
            conflicts.Add($"Template image '{imagePath}' already exists");
        }

        var otherReferences = objects.Properties()
            .Where(property => !string.Equals(property.Name, objectName, StringComparison.Ordinal))
            .Where(property => property.Value is JObject objectConfig
                               && string.Equals(
                                   objectConfig["template"]?.Value<string>(),
                                   templateFileName,
                                   StringComparison.OrdinalIgnoreCase))
            .Select(property => property.Name)
            .ToList();
        if (otherReferences.Count > 0)
        {
            conflicts.Add($"The template image is also referenced by these objects: {string.Join('、', otherReferences)}");
        }

        return conflicts;
    }

    private static JObject BuildObjectConfig(RecognitionTemplateDraft draft, string templateFileName)
    {
        var config = new JObject
        {
            ["type"] = RecognitionTypes.TemplateMatch.ToString(),
            ["template"] = templateFileName,
            ["reference"] = new JObject
            {
                ["size"] = new JArray(draft.ReferenceWidth, draft.ReferenceHeight),
                ["bbox"] = $"rect({draft.Selection.X}, {draft.Selection.Y}, {draft.Selection.Width}, {draft.Selection.Height})"
            }
        };

        if (draft.Threshold != RecognitionTemplateDraft.DefaultThreshold)
        {
            config["threshold"] = draft.Threshold;
        }

        if (draft.Use3Channels)
        {
            config["use3Channels"] = true;
        }

        if (draft.TemplateMatchMode != RecognitionTemplateDraft.DefaultTemplateMatchMode)
        {
            config["templateMatchMode"] = draft.TemplateMatchMode.ToString();
        }

        if (draft.UseMask)
        {
            config["useMask"] = true;
            var maskColor = draft.MaskColor.Trim();
            if (ColorTranslator.FromHtml(maskColor).ToArgb() != Color.FromArgb(0, 255, 0).ToArgb())
            {
                config["maskColor"] = maskColor;
            }
        }

        if (draft.DrawOnWindow)
        {
            config["draw"] = true;
        }

        if (draft.MaxMatchCount != RecognitionTemplateDraft.DefaultMaxMatchCount)
        {
            config["maxMatchCount"] = draft.MaxMatchCount;
        }

        if (draft.UseBinaryMatch)
        {
            config["useBinaryMatch"] = true;
            if (draft.BinaryThreshold != RecognitionTemplateDraft.DefaultBinaryThreshold)
            {
                config["binaryThreshold"] = draft.BinaryThreshold;
            }
        }

        var search = new JObject();
        if (draft.SearchAnchorMode != RecognitionTemplateDraft.DefaultSearchAnchorMode)
        {
            search["anchor"] = draft.SearchAnchorMode.ToString();
        }

        if (draft.ReferenceSearchBox is { } searchBox)
        {
            search["box"] = $"rect({searchBox.X}, {searchBox.Y}, {searchBox.Width}, {searchBox.Height})";
        }

        if (draft.SearchExpandPercent is { } expandPercent)
        {
            search["expandPercent"] = BuildExpandPercentArray(expandPercent);
        }
        else if (draft.SearchExpandWidth != RecognitionTemplateDraft.DefaultSearchExpand
                 || draft.SearchExpandHeight != RecognitionTemplateDraft.DefaultSearchExpand)
        {
            search["expand"] = new JArray(draft.SearchExpandWidth, draft.SearchExpandHeight);
        }

        if (search.HasValues)
        {
            config["search"] = search;
        }

        return config;
    }

    /// <summary>
    /// Generates the shortest percent-expanded array in order of XAML Thickness:
    /// If the four sides are the same, 1 item will be output, and if the left, right, top, and bottom are the same, 2 items will be output respectively. Otherwise, 4 items will be output if the left, up, right, and bottom keys are the same.
    /// </summary>
    private static JArray BuildExpandPercentArray(SearchExpandRatio ratio)
    {
        // Compress parameters only if the values ​​are indeed the same, to avoid losing small but clearly configured four-sided differences in order to shorten the JSON.
        if (ratio.Left.Equals(ratio.Top)
            && ratio.Left.Equals(ratio.Right)
            && ratio.Left.Equals(ratio.Bottom))
        {
            return new JArray(ratio.Left);
        }

        if (ratio.Left.Equals(ratio.Right) && ratio.Top.Equals(ratio.Bottom))
        {
            return new JArray(ratio.Left, ratio.Top);
        }

        return new JArray(ratio.Left, ratio.Top, ratio.Right, ratio.Bottom);
    }

    private static string NormalizeJsonPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("Please select or enter the path to the Recognition.json file.");
        }

        var fullPath = Path.GetFullPath(path.Trim());
        if (!string.Equals(Path.GetExtension(fullPath), ".json", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Recognition configuration files must use the .json extension.");
        }

        return fullPath;
    }

    private static string NormalizeDirectoryPath(string path, string displayName)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException($"Please select or enter {displayName}.");
        }

        return Path.GetFullPath(path.Trim());
    }

    private static void ValidateObjectName(string objectName)
    {
        if (string.IsNullOrWhiteSpace(objectName))
        {
            throw new ArgumentException("Please enter the object Key.");
        }
    }

    private static void ValidateTemplateFileName(string templateFileName)
    {
        if (string.IsNullOrWhiteSpace(templateFileName))
        {
            throw new ArgumentException("Please enter the template image file name.");
        }

        if (!string.Equals(Path.GetFileName(templateFileName), templateFileName, StringComparison.Ordinal)
            || templateFileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new ArgumentException("The template image must be a file name and cannot contain directories or illegal characters.");
        }

        if (!string.Equals(Path.GetExtension(templateFileName), ".png", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Template images must use the .png extension.");
        }
    }

    private static void ValidateRecognitionParameters(RecognitionTemplateDraft draft)
    {
        ValidateSelection(draft.Selection, draft.ReferenceWidth, draft.ReferenceHeight, "template selection");
        if (draft.Threshold is < 0 or > 1)
        {
            throw new ArgumentException("Template matching threshold must be between 0 and 1.");
        }

        if (draft.ReferenceSearchBox is { } searchBox)
        {
            ValidateSelection(searchBox, draft.ReferenceWidth, draft.ReferenceHeight, "Custom search box");
        }

        if (draft.SearchExpandPercent is { } expandPercent)
        {
            if (!expandPercent.IsValid)
            {
                throw new ArgumentException("Search expansion scales must all be finite, non-negative decimals.");
            }
        }
        else if (draft.SearchExpandWidth < 0 || draft.SearchExpandHeight < 0)
        {
            throw new ArgumentException("Search extension pixels cannot be less than 0.");
        }

        var effectiveSearchRegion = GetEffectiveSearchRegion(draft);
        if (effectiveSearchRegion.Width < draft.Selection.Width
            || effectiveSearchRegion.Height < draft.Selection.Height)
        {
            throw new ArgumentException("The search area must be able to accommodate the template selection after applying expansion and cropping.");
        }

        if (draft.MaxMatchCount != -1 && draft.MaxMatchCount < 1)
        {
            throw new ArgumentException("The maximum number of matches can only be -1 or an integer greater than 0.");
        }

        if (draft.BinaryThreshold is < 0 or > 255)
        {
            throw new ArgumentException("The binarization threshold must be between 0 and 255.");
        }

        if (draft.UseMask)
        {
            if (string.IsNullOrWhiteSpace(draft.MaskColor))
            {
                throw new ArgumentException("The mask color must be filled in when masking is enabled.");
            }

            try
            {
                _ = ColorTranslator.FromHtml(draft.MaskColor.Trim());
            }
            catch (Exception ex)
            {
                throw new ArgumentException("The mask color must be a valid HTML color, such as #00FF00.", ex);
            }
        }
    }

    private static void ValidateSelection(Rect selection, int imageWidth, int imageHeight, string displayName = "template selection")
    {
        if (imageWidth <= 0 || imageHeight <= 0)
        {
            throw new ArgumentException("The reference canvas size is invalid.");
        }

        if (selection.Width <= 0 || selection.Height <= 0)
        {
            throw new ArgumentException($"The width and height of {displayName} must be greater than 0.");
        }

        if (selection.X < 0 || selection.Y < 0
            || selection.Right > imageWidth || selection.Bottom > imageHeight)
        {
            throw new ArgumentException($"{displayName}Exceeds the screenshot range.");
        }
    }

    /// <summary>
    /// Calculates the final search area on the editor reference canvas for verification before saving.
    /// Percent expansion takes precedence over pixel expansion, and the calculation rules are consistent with runtime recognition.
    /// </summary>
    private static Rect GetEffectiveSearchRegion(RecognitionTemplateDraft draft)
    {
        var baseRegion = draft.ReferenceSearchBox ?? draft.Selection;
        double left;
        double top;
        double right;
        double bottom;
        if (draft.SearchExpandPercent is { } ratio)
        {
            left = draft.ReferenceWidth * ratio.Left;
            top = draft.ReferenceHeight * ratio.Top;
            right = draft.ReferenceWidth * ratio.Right;
            bottom = draft.ReferenceHeight * ratio.Bottom;
        }
        else
        {
            left = right = draft.SearchExpandWidth;
            top = bottom = draft.SearchExpandHeight;
        }

        var x1 = (int)Math.Round(Math.Clamp(baseRegion.Left - left, 0d, draft.ReferenceWidth));
        var y1 = (int)Math.Round(Math.Clamp(baseRegion.Top - top, 0d, draft.ReferenceHeight));
        var x2 = (int)Math.Round(Math.Clamp(baseRegion.Right + right, 0d, draft.ReferenceWidth));
        var y2 = (int)Math.Round(Math.Clamp(baseRegion.Bottom + bottom, 0d, draft.ReferenceHeight));
        return new Rect(x1, y1, Math.Max(0, x2 - x1), Math.Max(0, y2 - y1));
    }

    private static void EnsureChildPath(string directory, string childPath)
    {
        var directoryPrefix = directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                              + Path.DirectorySeparatorChar;
        if (!childPath.StartsWith(directoryPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("The template image path exceeds the target resource directory.");
        }
    }

    private static bool RestoreFile(string destinationPath, string backupPath, bool existed, bool committed)
    {
        if (!committed)
        {
            return true;
        }

        try
        {
            if (existed)
            {
                if (!File.Exists(backupPath))
                {
                    return false;
                }

                File.Copy(backupPath, destinationPath, true);
            }
            else if (!existed && File.Exists(destinationPath))
            {
                File.Delete(destinationPath);
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Failure to clean temporary files does not overwrite the main save results.
        }
    }
}
