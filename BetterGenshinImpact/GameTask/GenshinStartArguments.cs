using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace BetterGenshinImpact.GameTask;

/// <summary>
/// Genshin Impact display mode startup parameters
/// </summary>
public enum GenshinDisplayMode
{
    /// <summary>
    /// If not specified, the in-game settings will be used.
    /// </summary>
    Default,

    /// <summary>
    /// Windowed: -screen-fullscreen 0
    /// </summary>
    Windowed,

    /// <summary>
    /// Borderless window: -popupwindow
    /// </summary>
    Borderless,

    /// <summary>
    /// Full screen: -screen-fullscreen 1
    /// </summary>
    Fullscreen,

    /// <summary>
    /// Exclusive full screen: -window-mode exclusive -screen-fullscreen 1
    /// </summary>
    ExclusiveFullscreen
}

/// <summary>
/// Visualization options parsed from the startup parameter string. Parameters that are not recognized by the interface are left as they are at <see cref="ExtraArguments"/>
/// </summary>
public sealed record GenshinStartOptions
{
    public GenshinDisplayMode DisplayMode { get; init; }

    public int? Width { get; init; }

    public int? Height { get; init; }

    /// <summary>
    /// Monitor serial number, starting from 1
    /// </summary>
    public int? Monitor { get; init; }

    public string ExtraArguments { get; init; } = string.Empty;
}

/// <summary>
/// Analysis and splicing of startup parameters of Genshin Impact (Unity independent player)
/// </summary>
public static class GenshinStartArguments
{
    public const string PopupWindow = "-popupwindow";
    public const string ScreenFullscreen = "-screen-fullscreen";
    public const string WindowMode = "-window-mode";
    public const string ScreenWidth = "-screen-width";
    public const string ScreenHeight = "-screen-height";
    public const string MonitorArg = "-monitor";

    /// <summary>
    /// These parameters will allow the game to overwrite the resolution, full-screen mode, and monitor settings in the registry.
    /// </summary>
    private static readonly string[] DisplayRelatedArguments =
        [PopupWindow, ScreenFullscreen, WindowMode, ScreenWidth, ScreenHeight, MonitorArg];

    public static GenshinStartOptions Parse(string? arguments)
    {
        var tokens = Tokenize(arguments);
        var extras = new List<string>();
        var displayTokens = new List<string>();
        var hasPopup = false;
        string? fullscreen = null;
        string? windowMode = null;
        int? width = null, height = null, monitor = null;

        for (var i = 0; i < tokens.Count; i++)
        {
            var (name, inlineValue) = SplitInlineValue(tokens[i]);
            switch (name.ToLowerInvariant())
            {
                case PopupWindow when inlineValue == null:
                    hasPopup = true;
                    displayTokens.Add(tokens[i]);
                    continue;
                case ScreenFullscreen when TryTakeValue(tokens, ref i, inlineValue, displayTokens, static v => v is "0" or "1", out var v):
                    fullscreen = v;
                    continue;
                case WindowMode when TryTakeValue(tokens, ref i, inlineValue, displayTokens, static _ => true, out var v):
                    windowMode = v;
                    continue;
                case ScreenWidth when TryTakeInt(tokens, ref i, inlineValue, out var v):
                    width = v;
                    continue;
                case ScreenHeight when TryTakeInt(tokens, ref i, inlineValue, out var v):
                    height = v;
                    continue;
                case MonitorArg when TryTakeInt(tokens, ref i, inlineValue, out var v):
                    monitor = v;
                    continue;
                default:
                    extras.Add(tokens[i]);
                    break;
            }
        }

        // Only the combinations that can be restored to their original state are recognized, and the remaining combinations are given to "other parameters" to avoid changing the meaning written by the user.
        var displayMode = (hasPopup, fullscreen, windowMode?.ToLowerInvariant()) switch
        {
            (false, null, null) => GenshinDisplayMode.Default,
            (true, null, null) => GenshinDisplayMode.Borderless,
            (false, "0", null) => GenshinDisplayMode.Windowed,
            (false, "1", null) => GenshinDisplayMode.Fullscreen,
            (false, "1", "exclusive") => GenshinDisplayMode.ExclusiveFullscreen,
            _ => (GenshinDisplayMode?)null
        };

        if (displayMode == null)
        {
            extras.InsertRange(0, displayTokens);
        }

        return new GenshinStartOptions
        {
            DisplayMode = displayMode ?? GenshinDisplayMode.Default,
            Width = width,
            Height = height,
            Monitor = monitor,
            ExtraArguments = string.Join(' ', extras)
        };
    }

    public static string Build(GenshinStartOptions options)
    {
        var parts = new List<string>();
        switch (options.DisplayMode)
        {
            case GenshinDisplayMode.Windowed:
                parts.Add($"{ScreenFullscreen} 0");
                break;
            case GenshinDisplayMode.Borderless:
                parts.Add(PopupWindow);
                break;
            case GenshinDisplayMode.Fullscreen:
                parts.Add($"{ScreenFullscreen} 1");
                break;
            case GenshinDisplayMode.ExclusiveFullscreen:
                parts.Add($"{WindowMode} exclusive {ScreenFullscreen} 1");
                break;
        }

        if (options.Width is > 0)
        {
            parts.Add($"{ScreenWidth} {options.Width.Value.ToString(CultureInfo.InvariantCulture)}");
        }

        if (options.Height is > 0)
        {
            parts.Add($"{ScreenHeight} {options.Height.Value.ToString(CultureInfo.InvariantCulture)}");
        }

        if (options.Monitor is > 0)
        {
            parts.Add($"{MonitorArg} {options.Monitor.Value.ToString(CultureInfo.InvariantCulture)}");
        }

        var extra = options.ExtraArguments?.Trim();
        if (!string.IsNullOrEmpty(extra))
        {
            parts.Add(extra);
        }

        return string.Join(' ', parts);
    }

    /// <summary>
    /// Whether the startup parameters contain parameters that will override the game's display settings (resolution, full-screen mode, monitor)
    /// </summary>
    public static bool ContainsDisplayArguments(string? arguments)
    {
        return Tokenize(arguments)
            .Select(t => SplitInlineValue(t).Name)
            .Any(name => DisplayRelatedArguments.Contains(name, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Split by whitespace, whitespace within double quotation marks is not split; quotation marks are retained in the result to ensure that it is consistent with the original text after being spelled back.
    /// </summary>
    internal static List<string> Tokenize(string? arguments)
    {
        var tokens = new List<string>();
        if (string.IsNullOrWhiteSpace(arguments))
        {
            return tokens;
        }

        var current = new StringBuilder();
        var inQuotes = false;
        foreach (var c in arguments)
        {
            if (c == '"')
            {
                inQuotes = !inQuotes;
                current.Append(c);
            }
            else if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (current.Length > 0)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                }
            }
            else
            {
                current.Append(c);
            }
        }

        if (current.Length > 0)
        {
            tokens.Add(current.ToString());
        }

        return tokens;
    }

    private static (string Name, string? Value) SplitInlineValue(string token)
    {
        if (!token.StartsWith('-'))
        {
            return (token, null);
        }

        var index = token.IndexOf('=');
        return index > 0 ? (token[..index], token[(index + 1)..]) : (token, null);
    }

    /// <summary>
    /// Read the parameter value (-name value or -name=value), and consume token only when the value is accepted by accept
    /// </summary>
    private static bool TryTakeValue(List<string> tokens, ref int i, string? inlineValue, List<string> consumed,
        Func<string, bool> accept, out string value)
    {
        var raw = inlineValue ?? (i + 1 < tokens.Count && !tokens[i + 1].StartsWith('-') ? tokens[i + 1] : null);
        value = raw?.Trim('"') ?? string.Empty;
        if (raw == null || !accept(value))
        {
            return false;
        }

        consumed.Add(tokens[i]);
        if (inlineValue == null)
        {
            consumed.Add(tokens[i + 1]);
            i++;
        }

        return true;
    }

    private static bool TryTakeInt(List<string> tokens, ref int i, string? inlineValue, out int value)
    {
        var raw = inlineValue ?? (i + 1 < tokens.Count ? tokens[i + 1] : null);
        if (raw != null && int.TryParse(raw.Trim('"'), NumberStyles.None, CultureInfo.InvariantCulture, out value) && value > 0)
        {
            if (inlineValue == null)
            {
                i++;
            }

            return true;
        }

        value = 0;
        return false;
    }
}
