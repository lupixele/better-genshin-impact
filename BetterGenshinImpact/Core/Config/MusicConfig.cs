using CommunityToolkit.Mvvm.ComponentModel;
using System;
using System.Collections.Generic;

namespace BetterGenshinImpact.Core.Config;

/// <summary>
/// Performance mode switch. Used with <see cref="MusicConfig.PlayMode"/>,
/// Use string constants instead of enumerations to prevent Newtonsoft from being unable to roll back after writing the enumeration number into the configuration file.
/// </summary>
public static class MusicPlayModeNames
{
    /// <summary>Automatic playing (default, keep the behavior before modification) </summary>
    public const string Auto = "Auto";

    /// <summary>Guided follow-up</summary>
    public const string Guided = "Guided";
}

[Serializable]
public partial class MusicConfig : ObservableObject
{
    /// <summary>
    /// Score scan root directory
    /// </summary>
    [ObservableProperty]
    private string _musicFolder = string.Empty;

    /// <summary>
    /// Use background PostMessage performance by default
    /// </summary>
    [ObservableProperty]
    private string _inputMode = "BackgroundPostMessage";

    /// <summary>
    /// play mode
    /// </summary>
    [ObservableProperty]
    private string _playbackMode = "Sequential";

    /// <summary>
    /// Performance mode: Auto=automatic playing (BetterGI automatic key pressing), Guided=guided follow-up (only the guidance circle is displayed, and the player plays by himself)
    /// </summary>
    [ObservableProperty]
    private string _playMode = MusicPlayModeNames.Auto;

    /// <summary>
    /// play speed
    /// </summary>
    [ObservableProperty]
    private double _speed = 1.0;

    /// <summary>
    /// Whether to override the score's base tempo with a custom BPM
    /// </summary>
    [ObservableProperty]
    private bool _useCustomBpm;

    /// <summary>
    /// Custom BPM
    /// </summary>
    [ObservableProperty]
    private double _customBpm = 120;

    /// <summary>
    /// Whether to automatically switch to the output instrument of the current track before playing
    /// </summary>
    [ObservableProperty]
    private bool _autoSwitchInstrument;

    /// <summary>
    /// Default output instrument file
    /// </summary>
    [ObservableProperty]
    private string _selectedInstrumentProfile = "The Poetry of Scenery";

    /// <summary>
    /// Guided follow-up: the number of key presses included in each section (chords pressed at the same time count as one)
    /// </summary>
    [ObservableProperty]
    private int _guidedSegmentSize = 5;

    /// <summary>
    /// Guided follow-up: whether to display an overlay on top of the game window
    /// </summary>
    [ObservableProperty]
    private bool _guidedOverlayEnabled = true;

    /// <summary>
    /// Guided follow-up: only accept keystroke judgment when the game window is in the foreground
    /// </summary>
    [ObservableProperty]
    private bool _guidedRequireGameActive = true;

    /// <summary>
    /// Guided follow-up: The paragraph must be played in the order of "from left to right".
    /// When it is turned on, only the key that is currently played counts, and subsequent keys that are pressed in advance do not count (the screen will prompt which one to press first);
    /// Turn it off to return to "any order within the section" - as long as there are still unfinished keys in this section, pressing it counts.
    /// </summary>
    [ObservableProperty]
    private bool _guidedStrictOrder = true;

    /// <summary>
    /// Guided follow-up: the duration of the flashing prompt when the wrong key is pressed (milliseconds)
    /// </summary>
    [ObservableProperty]
    private int _guidedErrorFlashMilliseconds = 260;

    /// <summary>
    /// Guided follow-up: The player automatically exits the guide after pressing the wrong button several times in a row.
    /// </summary>
    [ObservableProperty]
    private int _guidedMaxConsecutiveErrors = 0;

    /// <summary>
    /// Guided follow-up: At the beginning, the actual position of the keys is automatically recognized from the game screen (recommended to be turned on).
    /// The recognized position will be written back to the key parameters below, so you don’t need to configure 1080P / 2K / 4K yourself; if you turn it off, you will only use the numbers in the configuration.
    /// </summary>
    [ObservableProperty]
    private bool _guidedAutoDetectKeys = true;

    /// <summary>
    /// Guided follow-up: Key parameters of the guide circle (1080P benchmark, horizontally converted according to the screen width, vertically based on the screen height)
    /// </summary>
    [ObservableProperty]
    private MusicGuidedKeyLayoutConfig _guidedKeyLayout = new();
}

/// <summary>
/// Key parameters of the guide circle.
///
/// The guide circle is drawn on the actual positions of the 21 keys on the Genshin Impact performance interface, so the numbers here copy the key positions.
/// The unit is "1080P standard" pixels. In actual use, it is converted by screen width/1920 in horizontal direction and screen height/1080 in vertical direction.
/// Therefore, 1080P, 2K, 4K (and 16:10, 21:9) can be automatically adapted, and there is no need to configure them separately according to resolution:
///   BaseX / BaseY = the center of the circle of the leftmost key in the top row (Q W E R T Y U);
///   ColumnSpacing = the horizontal spacing between the center of circles of adjacent bonds in the same row;
///   RowSpacing = the vertical spacing between two adjacent rows;
///   RowIndent = The overall rightward offset of each next row (actually measured, the three rows of Genshin Impact are aligned up and down, and the default is 0).
/// The key arrangement is fixed to the three rows of the Genshin Impact performance interface: Q W E R T Y U (treble) / A S D F G H J (midrange) / Z X C V B N M (bass).
///
/// The default value is based on a screenshot of the actual performance interface of 2560×1440 and converted to 1080P after measuring the center of the circle of 21 keys;
/// In addition, before each boot, <c>MusicKeyAutoDetector</c> will be used to automatically measure the key position from the game screen and write it back here.
/// So under normal circumstances, it can be registered when opened. If the circle is still out of alignment, **it can be corrected on the spot during the boot process**:
/// Ctrl+R to re-recognize the keys; or hold down Ctrl and press the direction keys to move as a whole, [ ] to adjust the key spacing, . to adjust the row spacing, and PgUp/PgDn to adjust the circle size
/// (Shift accelerates and Enter displays the current value). The adjusted value takes effect immediately and is automatically written back to the configuration.
/// </summary>
[Serializable]
public partial class MusicGuidedKeyLayoutConfig : ObservableObject
{
    /// <summary>
    /// Center point X of the leftmost key (Q) in the top row (1080P benchmark)
    /// </summary>
    [ObservableProperty]
    private double _baseX = 458.6;

    /// <summary>
    /// Center Y of the leftmost key (Q) in the top row (1080P benchmark)
    /// </summary>
    [ObservableProperty]
    private double _baseY = 674.9;

    /// <summary>
    /// The horizontal distance between the center of circles of adjacent keys in the same row (1080P benchmark)
    /// </summary>
    [ObservableProperty]
    private double _columnSpacing = 167.4;

    /// <summary>
    /// Vertical spacing between the centers of two adjacent rows (1080P benchmark)
    /// </summary>
    [ObservableProperty]
    private double _rowSpacing = 134.5;

    /// <summary>
    /// The overall rightward offset of each next row (1080P benchmark; the three rows of Genshin Impact are aligned up and down, so the default is 0)
    /// </summary>
    [ObservableProperty]
    private double _rowIndent = 0;

    /// <summary>
    /// Guide circle radius (1080P base pixels). Default 52 = measured radius of the key button, the circle fits exactly on the edge of the key.
    /// </summary>
    [ObservableProperty]
    private double _ringRadius = 52;

    /// <summary>
    /// Guide circle line width (1080P base pixel)
    /// </summary>
    [ObservableProperty]
    private double _ringThickness = 4;

    /// <summary>
    /// Additional offset for a single key, using key characters from the instrument file (e.g. "Q"),
    /// When fine-tuning, just write the keys that need to be corrected, for example { "Q": { "X": -6, "Y": 4 } }
    /// </summary>
    [ObservableProperty]
    private Dictionary<string, GuidedKeyOffset> _keyOffsets = [];

    /// <summary>
    /// Are the above numbers "fine-tuned by the players themselves"?
    /// When true, the keys will no longer be automatically recognized every time you start booting (the recognition will overwrite the manually adjusted positions).
    /// The circle will be fixed with the saved set of parameters; if you want to re-recognize it, press Ctrl+R (this will automatically change back to false after the recognition is successful).
    /// </summary>
    [ObservableProperty]
    private bool _manualCalibrated;

    public MusicGuidedKeyLayoutConfig Clone()
    {
        return new MusicGuidedKeyLayoutConfig
        {
            BaseX = BaseX,
            BaseY = BaseY,
            ColumnSpacing = ColumnSpacing,
            RowSpacing = RowSpacing,
            RowIndent = RowIndent,
            RingRadius = RingRadius,
            RingThickness = RingThickness,
            KeyOffsets = new Dictionary<string, GuidedKeyOffset>(KeyOffsets, StringComparer.OrdinalIgnoreCase),
            ManualCalibrated = ManualCalibrated
        };
    }
}

/// <summary>
/// The amount of offset fine-tuning for a single key (1080P base pixels)
/// </summary>
[Serializable]
public partial class GuidedKeyOffset : ObservableObject
{
    [ObservableProperty]
    private double _x;

    [ObservableProperty]
    private double _y;
}
