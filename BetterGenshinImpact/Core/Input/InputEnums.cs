namespace BetterGenshinImpact.Core.Input;

/// <summary>
/// Entirely switchable input backend
/// </summary>
public enum InputBackendKind
{
    /// <summary>
    /// Windows keyboard and mouse: SendInput in the foreground + PostMessage in the background
    /// </summary>
    Win32,

    /// <summary>
    /// Yunyuanshen web version JS SDK
    /// </summary>
    WebSdk,

    /// <summary>
    /// Handle (reserved)
    /// </summary>
    Gamepad,
}

/// <summary>
/// Mouse buttons used inside the input layer.
/// Do not reuse WPF’s System.Windows.Input.MouseButton and Fischless’ MouseButton to avoid duplication of names
/// </summary>
public enum InputMouseButton
{
    Left,
    Right,
    Middle,
    X1,
    X2,
}
