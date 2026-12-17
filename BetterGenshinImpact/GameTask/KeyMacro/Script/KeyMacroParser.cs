using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Vanara.PInvoke;

namespace BetterGenshinImpact.GameTask.KeyMacro.Script;

/// <summary>
/// Keystroke macro script parser. It is implemented independently and does not rely on the parsing code of combat strategy.
/// Writing rules: one or more instructions per line (separated by , or ;), the entire line // or # is a comment, the end of the line // is a comment, not case sensitive
/// </summary>
public static class KeyMacroParser
{
    /// <summary>
    /// The maximum number of seconds allowed to wait
    /// </summary>
    public const double MaxWaitSeconds = 3600;

    /// <summary>
    /// The width of the game screen used for absolute coordinates. Consistent with GameRegion1080PPosMove and moveMouseTo of JS script, subject to 1920×1080
    /// </summary>
    public const int GameWidth = 1920;

    /// <summary>
    /// The height of the game screen used in absolute coordinates
    /// </summary>
    public const int GameHeight = 1080;

    /// <summary>
    /// Wrapper directives and aliases in combat strategies. Key macros do not support them and give a clear prompt instead of "unknown command" when they appear
    /// </summary>
    private static readonly HashSet<string> CombatCommandNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "attack", "charge", "walk", "w", "a", "s", "d", "dash", "jump", "j", "skill", "e", "burst", "q",
        "round", "ready", "check", "aim", "r", "Basic attack", "Normal Attack", "Blow", "walk", "sprint", "jump", "Finish", "Detection", "aim"
    };

    /// <summary>
    /// Alias ​​of basic commands in combat strategy → Writing method in key macro
    /// </summary>
    private static readonly Dictionary<string, string> RenamedCommands = new(StringComparer.OrdinalIgnoreCase)
    {
        ["after"] = "wait",
        ["wait"] = "wait",
        ["verticalscroll"] = "scroll"
    };

    /// <summary>
    /// parse script
    /// </summary>
    /// <param name="script">Script text, can be null</param>
    /// <param name="options">Parse option, if it is null, no shortcut key related check will be done</param>
    /// <returns>Analysis result</returns>
    public static KeyMacroDocument Parse(string? script, KeyMacroParseOptions? options = null)
    {
        options ??= KeyMacroParseOptions.Default;
        if (string.IsNullOrEmpty(script))
        {
            var empty = new List<KeyMacroDiagnostic>();
            CheckDocument([], empty, options);
            return new KeyMacroDocument([], empty);
        }

        var steps = new List<KeyMacroStep>();
        var diagnostics = new List<KeyMacroDiagnostic>();
        var lines = script.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            ParseLine(lines[i].TrimEnd('\r'), i + 1, steps, diagnostics, options);
        }

        CheckDocument(steps, diagnostics, options);
        return new KeyMacroDocument(steps, diagnostics);
    }

    /// <summary>
    /// Parse a line: split out comments, split instructions by , and ; and parse them one by one
    /// </summary>
    private static void ParseLine(string rawLine, int lineNumber, List<KeyMacroStep> steps,
        List<KeyMacroDiagnostic> diagnostics, KeyMacroParseOptions options)
    {
        // 1. Full-width symbols are replaced literally by half-width symbols, the length remains unchanged, and the column positions are consistent with the original text.
        var line = Normalize(rawLine);

        // 2. Remove comments: # Only make comments for the entire line; // are all comments after // (// will not appear in any parameters)
        string? comment = null;
        var code = line;
        if (line.TrimStart().StartsWith('#'))
        {
            comment = line.TrimStart()[1..].Trim();
            code = string.Empty;
        }
        else
        {
            var commentIndex = line.IndexOf("//", StringComparison.Ordinal);
            if (commentIndex >= 0)
            {
                comment = line[(commentIndex + 2)..].Trim();
                code = line[..commentIndex];
            }
        }

        if (string.IsNullOrWhiteSpace(code))
        {
            if (comment != null)
            {
                steps.Add(new KeyMacroStep
                {
                    Kind = KeyMacroCommandKind.Comment,
                    Text = comment,
                    Line = lineNumber,
                    Column = 0,
                    Length = line.Length
                });
            }

            return;
        }

        // 3. Parse the instructions one by one, and use the end-of-line comment as a comment on the last valid instruction in the line.
        var lastStepIndex = -1;
        foreach (var (start, text) in SplitTokens(code))
        {
            var step = ParseToken(text, lineNumber, start, diagnostics, options);
            if (step != null)
            {
                steps.Add(step);
                lastStepIndex = steps.Count - 1;
            }
        }

        if (!string.IsNullOrEmpty(comment) && lastStepIndex >= 0)
        {
            steps[lastStepIndex] = steps[lastStepIndex] with { Note = comment };
        }
    }

    /// <summary>
    /// Replace full-width brackets, commas, and semicolons with half-width brackets
    /// </summary>
    private static string Normalize(string line)
    {
        return line.Replace('（', '(').Replace('）', ')').Replace('，', ',').Replace('；', ';');
    }

    /// <summary>
    /// Split the instructions according to , and ; outside the brackets, return the starting column and text of each instruction after removing the leading and trailing blanks, skip the empty paragraphs
    /// </summary>
    private static IEnumerable<(int Start, string Text)> SplitTokens(string code)
    {
        var depth = 0;
        var segmentStart = 0;
        for (var i = 0; i <= code.Length; i++)
        {
            var atEnd = i == code.Length;
            if (!atEnd)
            {
                var c = code[i];
                if (c == '(')
                {
                    depth++;
                }
                else if (c == ')' && depth > 0)
                {
                    depth--;
                }

                if (depth != 0 || (c != ',' && c != ';'))
                {
                    continue;
                }
            }

            var raw = code[segmentStart..i];
            var text = raw.Trim();
            if (text.Length > 0)
            {
                yield return (segmentStart + (raw.Length - raw.TrimStart().Length), text);
            }

            segmentStart = i + 1;
        }
    }

    /// <summary>
    /// Parse an instruction. Logs an error and returns null if not recognized
    /// </summary>
    private static KeyMacroStep? ParseToken(string text, int line, int column, List<KeyMacroDiagnostic> diagnostics,
        KeyMacroParseOptions options)
    {
        void Error(string message) =>
            diagnostics.Add(new KeyMacroDiagnostic(KeyMacroDiagnosticSeverity.Error, line, column, text.Length, message));

        // Separate the command name and parameters
        string name;
        string? argText = null;
        var open = text.IndexOf('(');
        if (open < 0)
        {
            if (text.Contains(')'))
            {
                Error("Incomplete brackets, missing '('");
                return null;
            }

            name = text;
        }
        else
        {
            var close = text.IndexOf(')', open);
            if (close < 0)
            {
                Error("Incomplete brackets, missing ')'");
                return null;
            }

            if (close < text.Length - 1)
            {
                Error("Multiple instructions must be separated by commas or newlines.");
                return null;
            }

            if (text.IndexOf('(', open + 1) >= 0)
            {
                Error("Parentheses cannot be nested");
                return null;
            }

            name = text[..open].Trim();
            argText = text[(open + 1)..close];
        }

        if (name.Length == 0)
        {
            Error("Missing command name");
            return null;
        }

        if (name.Any(char.IsWhiteSpace))
        {
            Error("Multiple instructions must be separated by commas or newlines.");
            return null;
        }

        if (!KeyMacroCommandCatalog.TryGet(name, out var info))
        {
            Error(GetUnknownCommandMessage(name));
            return null;
        }

        var args = string.IsNullOrWhiteSpace(argText)
            ? []
            : argText.Split(',').Select(a => a.Trim()).ToArray();
        var step = new KeyMacroStep { Kind = info.Kind, Line = line, Column = column, Length = text.Length };

        // Verify parameters by instruction type
        switch (info.Kind)
        {
            case KeyMacroCommandKind.KeyDown:
            case KeyMacroCommandKind.KeyUp:
            case KeyMacroCommandKind.KeyPress:
            {
                if (args.Length != 1 || args[0].Length == 0)
                {
                    Error($"{info.Name} requires a key, such as {info.Example}");
                    return null;
                }

                if (KeyMacroKeys.IsMouseKeyName(args[0]))
                {
                    Error("Please use click, mousedown, mouseup commands for mouse keys.");
                    return null;
                }

                if (!KeyMacroKeys.TryParseKey(args[0], out var vk))
                {
                    Error($"Unrecognized key '{args[0]}'");
                    return null;
                }

                if (options.HotkeyKey == vk)
                {
                    Error($"It cannot contain its own shortcut key {KeyMacroKeys.GetDisplayName(vk)}, and the keys issued by the macro will trigger itself again.");
                    return null;
                }

                return step with { Key = vk };
            }
            case KeyMacroCommandKind.MouseDown:
            case KeyMacroCommandKind.MouseUp:
            case KeyMacroCommandKind.Click:
            {
                // click can be written as click(mouse button, x, y); mousedown and mouseup only have mouse buttons.
                var isClick = info.Kind == KeyMacroCommandKind.Click;
                if (isClick ? (args.Length is 2 or > 3) : args.Length > 1)
                {
                    Error(isClick
                        ? "The parameter of click is the mouse button, or the mouse button plus coordinates, such as click(left) or click(left, 960, 540)"
                        : $"{info.Name} can only have one mouse button, such as {info.Example}");
                    return null;
                }

                var button = KeyMacroMouseButton.Left;
                if (args.Length >= 1 && !KeyMacroKeys.TryParseButton(args[0], out button))
                {
                    Error($"Unrecognized mouse button '{args[0]}', available: left, right, middle, x1, x2");
                    return null;
                }

                if (options.HotkeyButton == button)
                {
                    Error($"It cannot contain its own shortcut key {KeyMacroKeys.GetButtonDisplayName(button)}, and the keys issued by the macro will trigger itself again.");
                    return null;
                }

                if (args.Length < 3)
                {
                    return step with { Button = button };
                }

                if (!TryParsePosition(args[1], args[2], "click(left, 960, 540)", out var clickX, out var clickY, out var clickError))
                {
                    Error(clickError);
                    return null;
                }

                return step with { Button = button, HasPosition = true, X = clickX, Y = clickY };
            }
            case KeyMacroCommandKind.MoveBy:
            {
                if (args.Length != 2 || !TryParseInt(args[0], out var x) || !TryParseInt(args[1], out var y))
                {
                    Error("moveby requires two integers, for example moveby(100, 0)");
                    return null;
                }

                return step with { X = x, Y = y };
            }
            case KeyMacroCommandKind.MoveTo:
            {
                if (args.Length != 2)
                {
                    Error("moveto requires two integer coordinates, for example moveto(960, 540)");
                    return null;
                }

                if (!TryParsePosition(args[0], args[1], "moveto(960, 540)", out var x, out var y, out var moveError))
                {
                    Error(moveError);
                    return null;
                }

                return step with { X = x, Y = y };
            }
            case KeyMacroCommandKind.Scroll:
            {
                if (args.Length != 1 || !TryParseInt(args[0], out var amount))
                {
                    Error("scroll requires an integer, positive numbers go up, for example scroll(1)");
                    return null;
                }

                if (amount == 0)
                {
                    Error("The number of scroll cells cannot be 0");
                    return null;
                }

                return step with { Amount = amount };
            }
            case KeyMacroCommandKind.Wait:
            {
                if (args.Length != 1
                    || !double.TryParse(args[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
                    || !double.IsFinite(seconds))
                {
                    Error("wait takes a number of seconds, for example wait(0.5)");
                    return null;
                }

                if (seconds < 0 || seconds > MaxWaitSeconds)
                {
                    Error($"The number of seconds to wait must be between 0 and {MaxWaitSeconds}");
                    return null;
                }

                return step with { WaitMs = (int)Math.Round(seconds * 1000) };
            }
            default:
                Error($"Unknown command {name}");
                return null;
        }
    }

    /// <summary>
    /// Parse integer parameters
    /// </summary>
    private static bool TryParseInt(string text, out int value)
    {
        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>
    /// Parse the game screen coordinates: two integers, ranging from 0–1920, 0–1080 (consistent with the range check of the JS script moveMouseTo)
    /// </summary>
    /// <param name="xText">Abscissa text</param>
    /// <param name="yText">Vertical coordinate text</param>
    /// <param name="example">Example writing prompt when error occurs</param>
    /// <param name="x">Abscissa </param>
    /// <param name="y">Vertical coordinate </param>
    /// <param name="error">Failure reason</param>
    private static bool TryParsePosition(string xText, string yText, string example, out int x, out int y, out string error)
    {
        y = 0;
        if (!TryParseInt(xText, out x) || !TryParseInt(yText, out y))
        {
            error = $"The coordinates require two integers, for example {example}";
            return false;
        }

        if (x < 0 || x > GameWidth || y < 0 || y > GameHeight)
        {
            error = $"The coordinates must be within {GameWidth}×{GameHeight} on the game screen: x is 0–{GameWidth}, y is 0–{GameHeight}";
            return false;
        }

        error = string.Empty;
        return true;
    }

    /// <summary>
    /// Tips for unknown commands: Combat strategy command instructions are not supported; suggestions are given when spelling is close
    /// </summary>
    private static string GetUnknownCommandMessage(string name)
    {
        if (RenamedCommands.TryGetValue(name, out var renamed))
        {
            return $"Please use {renamed} instead of {name} in the key macro";
        }

        if (CombatCommandNames.Contains(name))
        {
            return $"Combat strategy commands {name} are not supported, and key macros only support basic keyboard and mouse commands.";
        }

        var lower = name.ToLowerInvariant();
        var suggestion = KeyMacroCommandCatalog.All
            .Select(c => (c.Name, Distance: GetEditDistance(lower, c.Name)))
            .Where(c => c.Distance <= 2)
            .OrderBy(c => c.Distance)
            .Select(c => c.Name)
            .FirstOrDefault();
        return suggestion != null ? $"Unknown command {name}, do you want to write {suggestion}?" : $"Unknown command {name}";
    }

    /// <summary>
    /// Edit distance (Levenshtein) for spelling suggestions
    /// </summary>
    private static int GetEditDistance(string a, string b)
    {
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++)
        {
            previous[j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
            }

            (previous, current) = (current, previous);
        }

        return previous[b.Length];
    }

    /// <summary>
    /// Overall inspection: no instructions, lack of waiting in cycle mode, no release after pressing
    /// </summary>
    private static void CheckDocument(List<KeyMacroStep> steps, List<KeyMacroDiagnostic> diagnostics, KeyMacroParseOptions options)
    {
        var commands = steps.Where(s => s.IsCommand).ToList();
        if (commands.Count == 0)
        {
            if (!diagnostics.Any(d => d.IsError))
            {
                diagnostics.Add(new KeyMacroDiagnostic(KeyMacroDiagnosticSeverity.Warning, 0, 0, 0, "There are no instructions yet"));
            }

            return;
        }

        if (options.Mode != KeyMacroTriggerMode.Once && commands.All(c => c.Kind != KeyMacroCommandKind.Wait || c.WaitMs == 0))
        {
            diagnostics.Add(new KeyMacroDiagnostic(KeyMacroDiagnosticSeverity.Warning, 0, 0, 0,
                "There is no waiting in each round in loop mode, and there is only 10 milliseconds between each round during execution."));
        }

        // Simulate the pressed state in sequence and find the keys that have not been released until the end
        var heldKeys = new Dictionary<User32.VK, KeyMacroStep>();
        var heldButtons = new Dictionary<KeyMacroMouseButton, KeyMacroStep>();
        foreach (var command in commands)
        {
            switch (command.Kind)
            {
                case KeyMacroCommandKind.KeyDown:
                    heldKeys.TryAdd(command.Key, command);
                    break;
                case KeyMacroCommandKind.KeyUp:
                case KeyMacroCommandKind.KeyPress:
                    heldKeys.Remove(command.Key);
                    break;
                case KeyMacroCommandKind.MouseDown:
                    heldButtons.TryAdd(command.Button, command);
                    break;
                case KeyMacroCommandKind.MouseUp:
                case KeyMacroCommandKind.Click:
                    heldButtons.Remove(command.Button);
                    break;
            }
        }

        foreach (var (key, step) in heldKeys)
        {
            diagnostics.Add(new KeyMacroDiagnostic(KeyMacroDiagnosticSeverity.Warning, step.Line, step.Column, step.Length,
                $"{KeyMacroKeys.GetDisplayName(key)} There is no release after pressing. It will be released automatically when the macro ends or stops."));
        }

        foreach (var (button, step) in heldButtons)
        {
            diagnostics.Add(new KeyMacroDiagnostic(KeyMacroDiagnosticSeverity.Warning, step.Line, step.Column, step.Length,
                $"The mouse {KeyMacroKeys.GetButtonDisplayName(button)} is not released after being pressed. It will be released automatically when the macro ends or stops."));
        }
    }
}
