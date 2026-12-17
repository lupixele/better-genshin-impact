// Ported from QuestVoice 1fc59d9c; retains Genshin Impact business algorithm, see QuestVoiceSessionFactory for host adaptation.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Ocr;

namespace BetterGenshinImpact.GameTask.QuestVoice.Features.Ocr;

/// <summary>SceneCatalog: Genshin Impact’s automatic dubbing business type. </summary>
public sealed class SceneCatalog
{
    /// <summary>Save the current round status or configuration corresponding to Options and do not reuse it across sessions. </summary>
    private static readonly JsonSerializerOptions _options = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 32,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver
        {
            Modifiers = { info => { foreach (var property in info.Properties.Where(p => p.Set is not null)) property.IsRequired = true; } }
        }
    };

    /// <summary>Asynchronously read and strictly verify external configuration or layout. </summary>
    public async Task<LoadedSceneCatalog> LoadAsync(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
            // Resource limits are parser safety bounds, not scene-classification thresholds.
            if (stream.Length > 1_000_000) throw Invalid("Catalog file is too large.");
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
            var bytes = buffer.ToArray();
            using var json = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 32 });
            CheckDuplicateProperties(json.RootElement);
            var definition = JsonSerializer.Deserialize<SceneCatalogDefinition>(bytes, _options)
                ?? throw Invalid("Directory cannot be empty.");
            Validate(definition);
            cancellationToken.ThrowIfCancellationRequested();
            return new(definition.AlgorithmVersion, Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), definition);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            throw new OcrException(OcrErrorCode.Configuration, $"Unable to read automatic scene directory: {exception.Message}", exception);
        }
    }

    /// <summary>CheckDuplicateProperties: Execute the corresponding verification or calculation steps in SceneCatalog. </summary>
    private static void CheckDuplicateProperties(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw Invalid($"Duplicate fields: {property.Name}");
                CheckDuplicateProperties(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
            foreach (var child in element.EnumerateArray()) CheckDuplicateProperties(child);
    }

    /// <summary>Verify the boundaries, references and parameter relationships of the configuration. </summary>
    private static void Validate(SceneCatalogDefinition c)
    {
        if (string.IsNullOrWhiteSpace(c.AlgorithmVersion) || c.Width <= 0 || c.Height <= 0 || (long)c.Width * c.Height > 80_000_000
            || c.Transform is null || c.Colors is null || c.Geometry is null || c.Layouts is not { Length: > 0 }
            || c.Separators is not { Length: > 0 }) throw Invalid("Missing version, size, or catalog definition.");
        var t = c.Transform;
        if (!double.IsFinite(t.MinScale) || !double.IsFinite(t.MaxScale) || t.MinScale <= 0 || t.MaxScale < t.MinScale
            || !Fraction(t.AspectTolerance) || t.AspectTolerance >= 1 || t.MaximumPixels <= 0 || t.MaximumPixels > 80_000_000
            || t.BorderDepth <= 0 || t.BorderDepth >= Math.Min(c.Width, c.Height) / 2
            || t.BorderDarkMaximum is < 0 or > 255 || !Fraction(t.BorderDarkFraction) || t.BorderDarkFraction == 0)
            throw Invalid("Illegal screen transformation parameter.");
        foreach (var color in new[] { c.Colors.NameGold, c.Colors.SeparatorGold, c.Colors.White })
        {
            if (color is null || new[] { color.MinRed, color.MinGreen, color.MinBlue, color.MaxBlue, color.MaxSpread }.Any(v => v is < 0 or > 255)
                || color.MaxBlue < color.MinBlue || new[] { color.MinRedGreen, color.MinGreenBlue, color.MinRedBlue }.Any(v => v is < -255 or > 255))
                throw Invalid("Illegal color range.");
        }
        Rect(c.NameArea, c); Rect(c.TitleArea, c); Rect(c.TextArea, c);
        if (c.NameArea.Bottom > c.TitleArea.Top || c.NameArea.Bottom > c.TextArea.Top)
            throw Invalid("NameArea must be above TitleArea and TextArea and cannot overlap.");
        var g = c.Geometry;
        if (new[] { g.ComponentMinimumPixels, g.ComponentMaximumWidth, g.ComponentMinimumHeight, g.ComponentMaximumHeight,
            g.NameMinimumPixels, g.NameMinimumTallComponents, g.NameTallHeight, g.TitleMinimumPixels, g.TitleMinimumTallComponents,
            g.TitleTallHeight, g.BodyMinimumPixels, g.BodyMinimumComponents, g.BodyTallHeight, g.BodyMinimumTallComponents,
            g.PunctuationMinimumComponents, g.PunctuationMinimumPixels, g.PunctuationBaselineDepth, g.RubyMinimumPixels,
            g.RubyMinimumComponents, g.RubyMinimumHeight, g.RubyMaximumHeight, g.ExtraMinimumAlignedComponents,
            g.BodyCenterTolerance }.Any(v => v <= 0 || v > Math.Max(c.Width, c.Height))
            || g.ExtraPixelAllowance < 0 || g.BandTolerance < 0 || !Fraction(g.ExtraPixelFraction)
            || g.ComponentMinimumHeight > g.ComponentMaximumHeight || g.RubyMinimumHeight > g.RubyMaximumHeight)
            throw Invalid("Illegal glyph geometry parameter.");
        var separatorKinds = new HashSet<bool>();
        foreach (var separator in c.Separators)
        {
            if (separator is null) throw Invalid("Empty separator definition.");
            Rect(separator.Bounds, c);
            if (c.NameArea.Bottom > separator.Bounds.Top)
                throw Invalid("NameArea must be above Separators.Bounds and cannot overlap.");
            if (!separatorKinds.Add(separator.HasTitle) || separator.CenterGap < 0 || separator.CenterGap >= separator.Bounds.Width / 2
                || separator.MinimumSideRun <= 0 || separator.MinimumSideRun > separator.Bounds.Width / 2
                || separator.MinimumRows <= 0 || separator.MaximumThickness < separator.MinimumRows
                || separator.MaximumThickness > separator.Bounds.Height || separator.MinimumContrast is <= 0 or > 765
                || separator.ContrastOffset <= 0 || separator.Bounds.Top < separator.ContrastOffset
                || separator.Bounds.Bottom + separator.ContrastOffset > c.Height) throw Invalid("Illegal or duplicate separator.");
        }
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var layout in c.Layouts)
        {
            if (layout is null || string.IsNullOrWhiteSpace(layout.Id) || !ids.Add(layout.Id)
                || layout.Bands is not { Length: > 0 } || layout.Dialogue is not { Length: > 0 }
                || layout.Bands.Any(band => band is null)
                || !separatorKinds.Contains(layout.HasTitle)) throw Invalid("Missing or duplicate layout.");
            Rect(layout.Speaker, c);
            if (layout.Speaker != c.NameArea)
                throw Invalid($"Layout {layout.Id}: Speaker ROI must completely cover the NameArea and cannot extend beyond the NameArea.");
            foreach (var rect in layout.Dialogue)
            {
                Rect(rect, c);
                if (rect.Left != c.TextArea.Left || rect.Right != c.TextArea.Right)
                    throw Invalid($"Layout {layout.Id}: The Dialogue ROI must completely cover the TextArea horizontally and cannot exceed the text band.");
            }
            var bodyIndex = 0;
            var previousBottom = -1;
            foreach (var band in layout.Bands)
            {
                if (band is null || band.Top < c.TextArea.Top || band.Bottom > c.TextArea.Bottom || band.Top >= band.Bottom
                    || band.Top < previousBottom || band.Kind is not ("Body" or "Ruby")) throw Invalid("Illegal or overlapping glyph strips.");
                previousBottom = band.Bottom;
                var acceptedTop = (long)band.Top - g.BandTolerance;
                var acceptedBottom = (long)band.Bottom + g.BandTolerance;
                if (acceptedTop < c.TextArea.Top || acceptedBottom > c.TextArea.Bottom)
                    throw Invalid($"Layout {layout.Id}: BandTolerance The expanded glyph band must be located within a TextArea.");
                if (band.Kind != "Body") continue;
                if (bodyIndex >= layout.Dialogue.Length) throw Invalid("The number of text strips and ROIs does not match.");
                var rect = layout.Dialogue[bodyIndex++];
                if (rect.Top > acceptedTop || rect.Bottom < acceptedBottom)
                    throw Invalid($"Layout {layout.Id}: The Dialogue ROI must completely cover the BandTolerance expanded text band.");
                if (!Contains(c.TextArea, rect) || rect.Top <= c.Separators.Single(s => s.HasTitle == layout.HasTitle).Bounds.Bottom
                    || (layout.HasTitle && rect.Top <= c.TitleArea.Bottom)
                    || layout.Bands.Any(other => other != band && other.Top < rect.Bottom && other.Bottom > rect.Top))
                    throw Invalid($"Layout {layout.Id}: Body ROI overlaps dividers, titles, or other glyph bands.");
            }
            if (bodyIndex != layout.Dialogue.Length) throw Invalid("The number of text strips and ROIs does not match.");
        }
    }

    /// <summary>Fraction: Execute the corresponding verification or calculation step in SceneCatalog. </summary>
    private static bool Fraction(double value) => double.IsFinite(value) && value is >= 0 and <= 1;
    /// <summary>Contains: Execute the corresponding verification or calculation steps in SceneCatalog. </summary>
    private static bool Contains(PixelRect outer, PixelRect inner) => inner.Left >= outer.Left && inner.Top >= outer.Top
        && inner.Right <= outer.Right && inner.Bottom <= outer.Bottom;
    /// <summary>Rect: Execute the corresponding verification or calculation step in SceneCatalog. </summary>
    private static void Rect(PixelRect? rect, SceneCatalogDefinition c)
    {
        if (rect is null || rect.Left < 0 || rect.Top < 0 || rect.Right > c.Width || rect.Bottom > c.Height
            || rect.Left >= rect.Right || rect.Top >= rect.Bottom) throw Invalid("The layout coordinates are out of bounds or empty.");
    }
    /// <summary>Invalid: Execute the corresponding verification or calculation step in SceneCatalog. </summary>
    private static OcrException Invalid(string reason) => new(OcrErrorCode.Configuration, reason);
}
