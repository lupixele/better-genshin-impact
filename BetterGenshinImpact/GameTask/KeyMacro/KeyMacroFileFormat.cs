using BetterGenshinImpact.GameTask.KeyMacro.Script;
using BetterGenshinImpact.Model;
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace BetterGenshinImpact.GameTask.KeyMacro;

/// <summary>
/// Contents of the macro file: settings and scripts at the beginning of the file
/// </summary>
/// <param name="Hotkey">Shortcut key string, empty string means not set </param>
/// <param name="HotkeyType">Shortcut key type</param>
/// <param name="TriggerMode">Trigger method</param>
/// <param name="Enabled"> Is </param> enabled?
/// <param name="Script">Script (without setting line) </param>
public sealed record KeyMacroFileContent(
    string Hotkey,
    HotKeyTypeEnum HotkeyType,
    KeyMacroTriggerMode TriggerMode,
    bool Enabled,
    string Script);

/// <summary>
/// Macro file format: The consecutive "//@key value" lines at the beginning are settings, and the rest are scripts. The setting line itself is also a comment, and the entire file is still a legal script.
/// </summary>
public static partial class KeyMacroFileFormat
{
    /// <summary>
    /// set line:// @key value
    /// </summary>
    [GeneratedRegex(@"^\s*//\s*@(\w+)\s*(.*?)\s*$")]
    private static partial Regex HeaderLineRegex();

    /// <summary>
    /// Parse the file contents. Only hotkey, hotkeyType, mode, and enabled are recognized; when the first line is not the content of these settings, the script starts from this line.
    /// Use default value if setting value is invalid
    /// </summary>
    public static KeyMacroFileContent Parse(string content)
    {
        var hotkey = string.Empty;
        var hotkeyType = HotKeyTypeEnum.KeyboardMonitor;
        var mode = KeyMacroTriggerMode.Once;
        var enabled = true;

        var lines = content.TrimStart('\uFEFF').Split('\n');
        var bodyStart = 0;
        for (; bodyStart < lines.Length; bodyStart++)
        {
            var match = HeaderLineRegex().Match(lines[bodyStart].TrimEnd('\r'));
            if (!match.Success)
            {
                break;
            }

            var value = match.Groups[2].Value;
            var key = match.Groups[1].Value;
            if (key.Equals("hotkey", StringComparison.OrdinalIgnoreCase))
            {
                hotkey = NormalizeHotkey(value);
            }
            else if (key.Equals("hotkeyType", StringComparison.OrdinalIgnoreCase))
            {
                if (Enum.TryParse<HotKeyTypeEnum>(value, true, out var parsedType) && Enum.IsDefined(parsedType))
                {
                    hotkeyType = parsedType;
                }
            }
            else if (key.Equals("mode", StringComparison.OrdinalIgnoreCase))
            {
                mode = ParseMode(value) ?? mode;
            }
            else if (key.Equals("enabled", StringComparison.OrdinalIgnoreCase))
            {
                if (bool.TryParse(value, out var parsedEnabled))
                {
                    enabled = parsedEnabled;
                }
            }
            else
            {
                // Unrecognized @ lines belong to scripts (ordinary comments) and do not swallow user content
                break;
            }
        }

        var bodyLines = new List<string>();
        for (var i = bodyStart; i < lines.Length; i++)
        {
            bodyLines.Add(lines[i].TrimEnd('\r'));
        }

        // The newline at the end of the file does not belong to the script
        while (bodyLines.Count > 0 && bodyLines[^1].Length == 0)
        {
            bodyLines.RemoveAt(bodyLines.Count - 1);
        }

        return new KeyMacroFileContent(hotkey, hotkeyType, mode, enabled, string.Join(KeyMacroScriptWriter.NewLine, bodyLines));
    }

    /// <summary>
    /// Generate file content: set line + script, CRLF newline, end with newline
    /// </summary>
    public static string Format(KeyMacroFileContent content)
    {
        var builder = new StringBuilder();
        builder.Append("// @hotkey");
        if (content.Hotkey.Length > 0)
        {
            builder.Append(' ').Append(content.Hotkey);
        }

        builder.Append(KeyMacroScriptWriter.NewLine);
        builder.Append("// @hotkeyType ").Append(content.HotkeyType).Append(KeyMacroScriptWriter.NewLine);
        builder.Append("// @mode ").Append(FormatMode(content.TriggerMode)).Append(KeyMacroScriptWriter.NewLine);
        builder.Append("// @enabled ").Append(content.Enabled ? "true" : "false").Append(KeyMacroScriptWriter.NewLine);

        var script = content.Script.Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd('\n');
        if (script.Length > 0)
        {
            builder.Append(script.Replace("\n", KeyMacroScriptWriter.NewLine)).Append(KeyMacroScriptWriter.NewLine);
        }

        return builder.ToString();
    }

    /// <summary>
    /// Generate file content from macro definition
    /// </summary>
    public static string Format(KeyMacroDefinition definition)
    {
        return Format(new KeyMacroFileContent(definition.Hotkey, definition.HotkeyType, definition.TriggerMode,
            definition.Enabled, definition.Script));
    }

    /// <summary>
    /// How to write the trigger method in the file
    /// </summary>
    public static string FormatMode(KeyMacroTriggerMode mode) => mode switch
    {
        KeyMacroTriggerMode.Hold => "hold",
        KeyMacroTriggerMode.Toggle => "toggle",
        _ => "once"
    };

    /// <summary>
    /// Parse the trigger method, return null if it cannot be recognized
    /// </summary>
    private static KeyMacroTriggerMode? ParseMode(string value) => value.Trim().ToLowerInvariant() switch
    {
        "once" => KeyMacroTriggerMode.Once,
        "hold" => KeyMacroTriggerMode.Hold,
        "toggle" => KeyMacroTriggerMode.Toggle,
        _ => null
    };

    /// <summary>
    /// Verify the shortcut key string: if it can be parsed, the standard writing method will be returned; if it cannot be parsed, it will be regarded as not set.
    /// </summary>
    private static string NormalizeHotkey(string value)
    {
        try
        {
            var hotKey = HotKey.FromString(value);
            return hotKey.IsEmpty ? string.Empty : hotKey.ToString();
        }
        catch (ArgumentException)
        {
            return string.Empty;
        }
    }
}
