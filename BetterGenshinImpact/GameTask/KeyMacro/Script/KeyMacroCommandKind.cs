namespace BetterGenshinImpact.GameTask.KeyMacro.Script;

/// <summary>
/// Key macro step type: an instruction or a line of comments
/// </summary>
public enum KeyMacroCommandKind
{
    /// <summary>
    /// whole line comment
    /// </summary>
    Comment,

    /// <summary>
    /// Press and hold a keyboard key: keydown(k)
    /// </summary>
    KeyDown,

    /// <summary>
    /// Release the keyboard key: keyup(k)
    /// </summary>
    KeyUp,

    /// <summary>
    /// Press a keyboard key: keypress(k)
    /// </summary>
    KeyPress,

    /// <summary>
    /// Press and hold the mouse button: mousedown(b)
    /// </summary>
    MouseDown,

    /// <summary>
    /// Release the mouse button: mouseup(b)
    /// </summary>
    MouseUp,

    /// <summary>
    /// Click the mouse button: click(b), which can bring the game screen coordinates click(b, x, y)
    /// </summary>
    Click,

    /// <summary>
    /// Relative mouse movement: moveby(x, y)
    /// </summary>
    MoveBy,

    /// <summary>
    /// The mouse moves absolutely to the game screen coordinates: moveto(x, y), the coordinates are based on 1920×1080
    /// </summary>
    MoveTo,

    /// <summary>
    /// Scroll wheel: scroll(n)
    /// </summary>
    Scroll,

    /// <summary>
    /// Wait: wait (seconds)
    /// </summary>
    Wait
}

/// <summary>
/// Mouse keys supported by key macros
/// </summary>
public enum KeyMacroMouseButton
{
    /// <summary>
    /// left click
    /// </summary>
    Left,

    /// <summary>
    /// Right click
    /// </summary>
    Right,

    /// <summary>
    /// middle button
    /// </summary>
    Middle,

    /// <summary>
    /// Side button 1
    /// </summary>
    X1,

    /// <summary>
    /// Side button 2
    /// </summary>
    X2
}
