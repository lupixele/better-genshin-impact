using Vanara.PInvoke;

namespace BetterGenshinImpact.GameTask.KeyMacro.Script;

/// <summary>
/// A step parsed: a valid instruction or a line of comments.
/// Only the parameters corresponding to <see cref="Kind"/> are meaningful, and the remaining parameters remain at their default values.
/// </summary>
public sealed record KeyMacroStep
{
    /// <summary>
    /// step type
    /// </summary>
    public KeyMacroCommandKind Kind { get; init; }

    /// <summary>
    /// Keyboard command keys
    /// </summary>
    public User32.VK Key { get; init; }

    /// <summary>
    /// Mouse keys for mouse commands
    /// </summary>
    public KeyMacroMouseButton Button { get; init; }

    /// <summary>
    /// The lateral displacement of moveby; the abscissa coordinate of moveto and click with coordinates (1920×1080 game screen coordinates)
    /// </summary>
    public int X { get; init; }

    /// <summary>
    /// The longitudinal displacement of moveby; the vertical coordinate of moveto and click with coordinates (1920×1080 game screen coordinates)
    /// </summary>
    public int Y { get; init; }

    /// <summary>
    /// Whether click contains coordinates. When using coordinates, first move to (<see cref="X"/>, <see cref="Y"/>) and then click
    /// </summary>
    public bool HasPosition { get; init; }

    /// <summary>
    /// The number of scroll cells, positive numbers go up
    /// </summary>
    public int Amount { get; init; }

    /// <summary>
    /// length of wait (milliseconds)
    /// </summary>
    public int WaitMs { get; init; }

    /// <summary>
    /// The text of the comment step (without // or #)
    /// </summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>
    /// The end-of-line comment of the line where the instruction is located, or null if there is none
    /// </summary>
    public string? Note { get; init; }

    /// <summary>
    /// The line number, starting from 1
    /// </summary>
    public int Line { get; init; }

    /// <summary>
    /// Starting column within the row, starting from 0
    /// </summary>
    public int Column { get; init; }

    /// <summary>
    /// Number of characters occupied within the line
    /// </summary>
    public int Length { get; init; }

    /// <summary>
    /// Whether it is a directive (not a comment)
    /// </summary>
    public bool IsCommand => Kind != KeyMacroCommandKind.Comment;
}
