using System;
using System.Collections.Generic;
using System.Linq;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.Music.Model;

namespace BetterGenshinImpact.GameTask.Music.Service;

/// <summary>
/// The position of a key in the "overlay canvas coordinate system" (0,0 = upper left corner of the game screen, unit = game screen pixels).
/// X / Y is the center of the guide circle, and Size is the diameter of the guide circle.
/// </summary>
public readonly record struct GuidedKeyPosition(double X, double Y, double Size, int Row, int Column);

/// <summary>
/// Calculate where to draw the guide circle: **Draw directly on the actual positions of the 21 keys on the Genshin Impact performance interface**.
///
/// User request (overturning the previous version’s approach of “drawing an independent prompt board on the upper side of the screen”): No need for another window/prompt board,
/// Just put a prompt circle above the game's own keys. So here I no longer arrange the keyboard myself, but the position of the keys on the screen
/// Copy it once - see <see cref="MusicGuidedKeyLayoutConfig"/> (1080P benchmark) for parameters.
///
/// Conversion rules (the numbers in the configuration are all "1080P baseline" pixels):
/// - Horizontal: x = BaseX / 1920 × screen width + column number × (ColumnSpacing / 1920 × screen width);
/// - Vertical: y = BaseY / 1080 × screen height + row number × (RowSpacing / 1080 × screen height);
/// - Circle size: scale according to min (horizontal ratio, vertical ratio) to ensure that the guide circle is a perfect circle and as big as the piano key;
/// - So 1080P / 2K / 4K are automatically proportionally adapted, and non-16:9 windows such as 16:10 and 21:9 will not pull the keys astray
///   (This set of formulas under 16:9 is completely equivalent to "overall proportional amplification");
/// - When starting up, <see cref="MusicKeyAutoDetector"/> will be used to measure the actual position of the keys from the game screen.
///   These parameters are written back, so even if the parameters themselves are inaccurate, they will be corrected on the spot.
/// - The key arrangement is fixed to the three rows of the Genshin Impact performance interface (regardless of <see cref="InstrumentProfile"/>):
///       Q W E R T Y U
///       A S D F G H J
///       Z X C V B N M
///   The three rows are aligned up and down (actually Genshin Impact is arranged like this, and the three rows of BaseX are the same). Use them when they need to be staggered.
///   <see cref="MusicGuidedKeyLayoutConfig.RowIndent"/> Move right row by row. Keys that the current instrument does not have will not be drawn.
///   (The column numbers are still taken according to the fixed arrangement above and will not be squeezed).
/// </summary>
public static class MusicKeyLayout
{
    /// <summary>The base resolution of layout parameters (the numbers in the configuration are all pixels at this size) </summary>
    public const double ReferenceWidth = 1920d;

    /// <inheritdoc cref="ReferenceWidth" />
    public const double ReferenceHeight = 1080d;

    /// <summary>Standard 21 keys: top to bottom = pitch from high to low, column number = order of keys in that row </summary>
    private static readonly char[][] CanonicalRows =
    [
        ['Q', 'W', 'E', 'R', 'T', 'Y', 'U'],
        ['A', 'S', 'D', 'F', 'G', 'H', 'J'],
        ['Z', 'X', 'C', 'V', 'B', 'N', 'M']
    ];

    public static IReadOnlyDictionary<char, GuidedKeyPosition> Resolve(
        InstrumentProfile profile,
        double canvasWidth,
        double canvasHeight)
    {
        return Resolve(profile, new MusicGuidedKeyLayoutConfig(), canvasWidth, canvasHeight);
    }

    /// <summary>
    /// Parse the position of each key. Keys that are not present in the current instrument will not appear in the results (the upper layer will list them in the prompt panel and will not be lost silently).
    /// </summary>
    public static IReadOnlyDictionary<char, GuidedKeyPosition> Resolve(
        InstrumentProfile profile,
        MusicGuidedKeyLayoutConfig layout,
        double canvasWidth,
        double canvasHeight)
    {
        var positions = new Dictionary<char, GuidedKeyPosition>();
        if (canvasWidth <= 0 || canvasHeight <= 0)
        {
            return positions;
        }

        var keys = CollectKeys(profile);
        if (keys.Count == 0)
        {
            return positions;
        }

        // The numbers in the configuration are 1080P base pixels: horizontally according to the screen width and vertically according to the screen height.
        // In this way, 1080P / 2K / 4K can be automatically adapted (at 16:9, it is equivalent to the overall proportional enlargement).
        var scaleX = canvasWidth / ReferenceWidth;
        var scaleY = canvasHeight / ReferenceHeight;
        var ringScale = Math.Min(scaleX, scaleY);
        var columnSpacing = Math.Max(4, layout.ColumnSpacing) * scaleX;
        var rowSpacing = Math.Max(4, layout.RowSpacing) * scaleY;
        var rowIndent = layout.RowIndent * scaleX;
        var size = Math.Max(8, layout.RingRadius) * 2 * ringScale;

        for (var rowIndex = 0; rowIndex < CanonicalRows.Length; rowIndex++)
        {
            var row = CanonicalRows[rowIndex];
            for (var column = 0; column < row.Length; column++)
            {
                var key = row[column];
                if (!keys.Contains(key))
                {
                    continue;
                }

                var x = layout.BaseX * scaleX + column * columnSpacing + rowIndex * rowIndent;
                var y = layout.BaseY * scaleY + rowIndex * rowSpacing;
                ApplyOffset(layout, key, scaleX, scaleY, ref x, ref y);
                positions[key] = new GuidedKeyPosition(x, y, size, rowIndex, column);
            }
        }

        // Keys that are not in the standard 21 keys (custom instrument file): have no corresponding real keys and are not circled.
        return positions;
    }

    /// <summary>
    /// The keys that actually exist in the instrument file; when the file is empty, it returns to the standard 21 keys to ensure that the guide can be drawn.
    /// </summary>
    private static HashSet<char> CollectKeys(InstrumentProfile profile)
    {
        var keys = new HashSet<char>();
        foreach (var mapping in profile.Mappings)
        {
            if (!string.IsNullOrEmpty(mapping.Key))
            {
                keys.Add(char.ToUpperInvariant(mapping.Key[0]));
            }
        }

        if (keys.Count == 0)
        {
            foreach (var key in CanonicalRows.SelectMany(x => x))
            {
                keys.Add(key);
            }
        }

        return keys;
    }

    private static void ApplyOffset(
        MusicGuidedKeyLayoutConfig layout,
        char key,
        double scaleX,
        double scaleY,
        ref double x,
        ref double y)
    {
        if (layout.KeyOffsets.Count == 0)
        {
            return;
        }

        if (layout.KeyOffsets.TryGetValue(key.ToString(), out var offset))
        {
            x += offset.X * scaleX;
            y += offset.Y * scaleY;
        }
    }
}
