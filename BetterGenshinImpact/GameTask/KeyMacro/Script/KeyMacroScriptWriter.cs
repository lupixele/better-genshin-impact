using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BetterGenshinImpact.GameTask.KeyMacro.Script;

/// <summary>
/// Write the steps back to the script text: one instruction per line, comments as whole-line comments, and comments as end-of-line comments.
/// </summary>
public static class KeyMacroScriptWriter
{
    /// <summary>
    /// Script newline character. Macro files use CRLF according to Windows convention
    /// </summary>
    public const string NewLine = "\r\n";

    /// <summary>
    /// Script the sequence of steps
    /// </summary>
    public static string Write(IEnumerable<KeyMacroStep> steps)
    {
        return string.Join(NewLine, steps.Select(FormatLine));
    }

    /// <summary>
    /// The script line corresponding to a step
    /// </summary>
    public static string FormatLine(KeyMacroStep step)
    {
        if (step.Kind == KeyMacroCommandKind.Comment)
        {
            return string.IsNullOrWhiteSpace(step.Text) ? "//" : "// " + step.Text.Trim();
        }

        var command = FormatCommand(step);
        return string.IsNullOrWhiteSpace(step.Note) ? command : $"{command}  // {step.Note.Trim()}";
    }

    /// <summary>
    /// Standard writing of an instruction, without comments
    /// </summary>
    public static string FormatCommand(KeyMacroStep step)
    {
        var name = KeyMacroCommandCatalog.GetName(step.Kind);
        return step.Kind switch
        {
            KeyMacroCommandKind.KeyDown or KeyMacroCommandKind.KeyUp or KeyMacroCommandKind.KeyPress
                => $"{name}({KeyMacroKeys.GetName(step.Key)})",
            KeyMacroCommandKind.Click when step.HasPosition
                => $"{name}({KeyMacroKeys.GetButtonName(step.Button)}, {step.X}, {step.Y})",
            KeyMacroCommandKind.MouseDown or KeyMacroCommandKind.MouseUp or KeyMacroCommandKind.Click
                => $"{name}({KeyMacroKeys.GetButtonName(step.Button)})",
            KeyMacroCommandKind.MoveBy or KeyMacroCommandKind.MoveTo => $"{name}({step.X}, {step.Y})",
            KeyMacroCommandKind.Scroll => $"{name}({step.Amount})",
            KeyMacroCommandKind.Wait => $"{name}({FormatSeconds(step.WaitMs)})",
            _ => string.Empty
        };
    }

    /// <summary>
    /// Convert milliseconds to seconds, remove the extra 0 at the end (350 → 0.35)
    /// </summary>
    public static string FormatSeconds(int milliseconds)
    {
        return (milliseconds / 1000.0).ToString("0.###", CultureInfo.InvariantCulture);
    }
}
