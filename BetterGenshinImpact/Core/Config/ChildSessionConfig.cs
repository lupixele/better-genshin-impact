using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.Core.Config;

[Serializable]
public partial class ChildSessionConfig : ObservableObject
{
    /// <summary>
    /// The position (physical pixel coordinates) of the desktop clone in normal window mode.
    /// </summary>
    [ObservableProperty]
    private WindowPositionConfig? _normalWindowPosition;

    /// <summary>
    /// The position (physical pixel coordinates) of the desktop clone small window mode.
    /// </summary>
    [ObservableProperty]
    private WindowPositionConfig? _smallWindowPosition;

    /// <summary>
    /// Whether the desktop clone window is on top.
    /// </summary>
    [ObservableProperty]
    private bool _topmostEnabled = false;

    /// <summary>
    /// Whether the RDP screen adapts to the window. Uses 1:1 display when off.
    /// </summary>
    [ObservableProperty]
    private bool _smartSizingEnabled = true;

    /// <summary>
    /// Whether the desktop clone window maintains the 16:9 aspect ratio.
    /// </summary>
    [ObservableProperty]
    private bool _keepAspectRatio = true;

    /// <summary>
    /// Whether system key combinations such as Alt+Tab and Windows key are sent to the desktop clone.
    /// </summary>
    [ObservableProperty]
    private bool _sendSystemShortcutsToRemote = true;

    /// <summary>
    /// Whether the desktop clone enables gaming mouse mode. Normal mouse mode is used by default.
    /// </summary>
    [ObservableProperty]
    private bool _gameMouseModeEnabled = false;

    /// <summary>
    /// Whether the RDP audio of the desktop clone is muted will not affect other programs on the main desktop.
    /// </summary>
    [ObservableProperty]
    private bool _audioMuted = false;

    /// <summary>
    /// Whether the desktop clone is in viewing mode. After turning it on, the keyboard and mouse will not take effect in the desktop clone, only the screen will be displayed.
    /// </summary>
    [ObservableProperty]
    private bool _watchModeEnabled = false;
}

[Serializable]
public sealed class WindowPositionConfig
{
    public int Left { get; set; }

    public int Top { get; set; }

    public WindowPositionConfig()
    {
    }

    public WindowPositionConfig(int left, int top)
    {
        Left = left;
        Top = top;
    }
}
