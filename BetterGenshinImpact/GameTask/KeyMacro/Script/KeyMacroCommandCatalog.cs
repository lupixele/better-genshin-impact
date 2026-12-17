using System;
using System.Collections.Generic;
using System.Linq;

namespace BetterGenshinImpact.GameTask.KeyMacro.Script;

/// <summary>
/// Description of a command, used by parsing, completion, and syntax checkers
/// </summary>
/// <param name="Name">Command name (lowercase) </param>
/// <param name="Kind">Instruction type</param>
/// <param name="Signature">Parameter writing method, such as keypress(key)</param>
/// <param name="Example">Example, insert </param> when clicking quick check
/// <param name="Description">One sentence explanation</param>
public sealed record KeyMacroCommandInfo(string Name, KeyMacroCommandKind Kind, string Signature, string Example, string Description);

/// <summary>
/// All commands supported by key macros. There are only basic keyboard and mouse commands and wait, and no packaging commands for combat strategies are included.
/// </summary>
public static class KeyMacroCommandCatalog
{
    /// <summary>
    /// All instructions, arranged in order of quick search display
    /// </summary>
    public static IReadOnlyList<KeyMacroCommandInfo> All { get; } =
    [
        new("keypress", KeyMacroCommandKind.KeyPress, "keypress(key)", "keypress(e)", "Press the keyboard key"),
        new("keydown", KeyMacroCommandKind.KeyDown, "keydown(key)", "keydown(e)", "Press and hold the keyboard key"),
        new("keyup", KeyMacroCommandKind.KeyUp, "keyup(key)", "keyup(e)", "Release the keyboard key"),
        new("click", KeyMacroCommandKind.Click, "click(鼠标键[, x, y])", "click(left)",
            "Click the mouse buttons: left, right, middle, x1, x2; you can add coordinates, such as click(left, 960, 540). Move to the position first and then click."),
        new("mousedown", KeyMacroCommandKind.MouseDown, "mousedown(mouse button)", "mousedown(left)", "Press and hold the mouse button"),
        new("mouseup", KeyMacroCommandKind.MouseUp, "mouseup (mouse button)", "mouseup(left)", "Release mouse button"),
        new("moveby", KeyMacroCommandKind.MoveBy, "moveby(x, y)", "moveby(100, 0)", "relative mouse movement"),
        new("moveto", KeyMacroCommandKind.MoveTo, "moveto(x, y)", "moveto(960, 540)", "The mouse moves absolutely to the coordinates of the game screen, subject to 1920×1080"),
        new("scroll", KeyMacroCommandKind.Scroll, "scroll(number of grids)", "scroll(1)", "Scroll wheel, positive number up"),
        new("wait", KeyMacroCommandKind.Wait, "wait(seconds)", "wait(0.1)", "Wait, unit seconds")
    ];

    /// <summary>
    /// Command name → Command description (not case sensitive)
    /// </summary>
    private static readonly Dictionary<string, KeyMacroCommandInfo> ByName =
        All.ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Instruction type → Instruction description
    /// </summary>
    private static readonly Dictionary<KeyMacroCommandKind, KeyMacroCommandInfo> ByKind = All.ToDictionary(c => c.Kind);

    /// <summary>
    /// Search by command name
    /// </summary>
    public static bool TryGet(string name, out KeyMacroCommandInfo info) => ByName.TryGetValue(name.Trim(), out info!);

    /// <summary>
    /// Instruction name corresponding to the instruction type; comment returns empty string
    /// </summary>
    public static string GetName(KeyMacroCommandKind kind) => ByKind.TryGetValue(kind, out var info) ? info.Name : string.Empty;
}
