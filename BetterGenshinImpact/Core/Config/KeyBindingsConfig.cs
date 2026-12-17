using CommunityToolkit.Mvvm.ComponentModel;
using System;
using System.Windows.Forms;
using System.Windows.Input;
using Windows.Networking.PushNotifications;
using static Vanara.PInvoke.User32;

namespace BetterGenshinImpact.Core.Config;

/// <summary>
/// Genshin Impact key binding configuration
/// </summary>
[Serializable]
public partial class KeyBindingsConfig:ObservableObject
{

    /// <summary>
    /// Whether to enable global key mapping
    /// </summary>
    [ObservableProperty]
    private bool _globalKeyMappingEnabled = false;

    #region Actions（操作）

    /// <summary>
    /// Move Forward
    /// </summary>
    [ObservableProperty]
    private KeyId _moveForward = KeyId.W;

    /// <summary>
    /// Move Backward
    /// </summary>
    [ObservableProperty]
    private KeyId _moveBackward = KeyId.S;

    /// <summary>
    /// Move Left
    /// </summary>
    [ObservableProperty]
    private KeyId _moveLeft = KeyId.A;

    /// <summary>
    /// Move Right
    /// </summary>
    [ObservableProperty]
    private KeyId _moveRight = KeyId.D;

    /// <summary>
    /// Switch Walk/Run; Move Down in Certain Modes
    /// </summary>
    [ObservableProperty]
    private KeyId _switchToWalkOrRun = KeyId.LeftCtrl;

    /// <summary>
    /// Normal Attack
    /// </summary>
    [ObservableProperty]
    private KeyId _normalAttack = KeyId.MouseLeftButton;

    /// <summary>
    /// Elemental Skill
    /// </summary>
    [ObservableProperty]
    private KeyId _elementalSkill = KeyId.E;

    /// <summary>
    /// Elemental Burst
    /// </summary>
    [ObservableProperty]
    private KeyId _elementalBurst = KeyId.Q;

    /// <summary>
    /// Sprint (Keyboard)
    /// </summary>
    [ObservableProperty]
    private KeyId _sprintKeyboard = KeyId.LeftShift;

    /// <summary>
    /// Sprint (Mouse)
    /// </summary>
    [ObservableProperty]
    private KeyId _sprintMouse = KeyId.MouseRightButton;

    /// <summary>
    /// Switch Aiming Mode
    /// </summary>
    [ObservableProperty]
    private KeyId _switchAimingMode = KeyId.R;

    /// <summary>
    /// Jump; Move Up in Certain Modes
    /// </summary>
    [ObservableProperty]
    private KeyId _jump = KeyId.Space;

    /// <summary>
    /// Drop
    /// </summary>
    [ObservableProperty]
    private KeyId _drop = KeyId.X;

    /// <summary>
    /// Pick Up/Interact (Auto Pickup is managed by the AutoPick module)
    /// </summary>
    [ObservableProperty]
    private KeyId _pickUpOrInteract = KeyId.F;

    /// <summary>
    /// Quick-use Gadget
    /// </summary>
    [ObservableProperty]
    private KeyId _quickUseGadget = KeyId.Z;

    /// <summary>
    /// Interaction in Certain Modes
    /// </summary>
    [ObservableProperty]
    private KeyId _interactionInSomeMode = KeyId.T;

    /// <summary>
    /// Start Quest Tracking
    /// </summary>
    [ObservableProperty]
    private KeyId _questNavigation = KeyId.V;

    /// <summary>
    /// Abandon Challenge
    /// </summary>
    [ObservableProperty]
    private KeyId _abandonChallenge = KeyId.P;

    /// <summary>
    /// Switch Party Member 1
    /// </summary>
    [ObservableProperty]
    private KeyId _switchMember1 = KeyId.D1;

    /// <summary>
    /// Switch Party Member 2
    /// </summary>
    [ObservableProperty]
    private KeyId _switchMember2 = KeyId.D2;

    /// <summary>
    /// Switch Party Member 3
    /// </summary>
    [ObservableProperty]
    private KeyId _switchMember3 = KeyId.D3;

    /// <summary>
    /// Switch Party Member 4
    /// </summary>
    [ObservableProperty]
    private KeyId _switchMember4 = KeyId.D4;

    /// <summary>
    /// Switch Party Member 5
    /// </summary>
    [ObservableProperty]
    private KeyId _switchMember5 = KeyId.D5;

    /// <summary>
    /// Open Shortcut Wheel
    /// </summary>
    [ObservableProperty]
    private KeyId _shortcutWheel = KeyId.Tab;

    #endregion

    #region Menus（菜单）

    /// <summary>
    /// Open Inventory
    /// </summary>
    [ObservableProperty]
    private KeyId _openInventory = KeyId.B;

    /// <summary>
    /// Open Character Screen
    /// </summary>
    [ObservableProperty]
    private KeyId _openCharacterScreen = KeyId.C;

    /// <summary>
    /// Open Map
    /// </summary>
    [ObservableProperty]
    private KeyId _openMap = KeyId.M;

    /// <summary>
    /// Open Paimon Menu
    /// </summary>
    [ObservableProperty]
    private KeyId _openPaimonMenu = KeyId.Escape;

    /// <summary>
    /// Open Adventurer's Handbook
    /// </summary>
    [ObservableProperty]
    private KeyId _openAdventurerHandbook = KeyId.F1;

    /// <summary>
    /// Open Co-Op Screen
    /// </summary>
    [ObservableProperty]
    private KeyId _openCoOpScreen = KeyId.F2;

    /// <summary>
    /// Open Wish Screen
    /// </summary>
    [ObservableProperty]
    private KeyId _openWishScreen = KeyId.F3;

    /// <summary>
    /// Open Battle Pass Screen
    /// </summary>
    [ObservableProperty]
    private KeyId _openBattlePassScreen = KeyId.F4;

    /// <summary>
    /// Open Events Menu
    /// </summary>
    [ObservableProperty]
    private KeyId _openTheEventsMenu = KeyId.F5;

    /// <summary>
    /// Open Gameplay Systems (Cat's Tail Tavern in the Serenitea Pot)
    /// </summary>
    [ObservableProperty]
    private KeyId _openTheSettingsMenu = KeyId.F6;

    /// <summary>
    /// Open Furnishing Screen (Serenitea Pot)
    /// </summary>
    [ObservableProperty]
    private KeyId _openTheFurnishingScreen = KeyId.F7;

    /// <summary>
    /// Open Stellar Reunion (While Eligible)
    /// </summary>
    [ObservableProperty]
    private KeyId _openStellarReunion = KeyId.F8;

    /// <summary>
    /// Toggle Quest Menu
    /// </summary>
    [ObservableProperty]
    private KeyId _openQuestMenu = KeyId.J;

    /// <summary>
    /// Open Notification Details
    /// </summary>
    [ObservableProperty]
    private KeyId _openNotificationDetails = KeyId.Y;

    /// <summary>
    /// Open Chat Screen
    /// </summary>
    [ObservableProperty]
    private KeyId _openChatScreen = KeyId.Enter;

    /// <summary>
    /// Open Special Environment Information
    /// </summary>
    [ObservableProperty]
    private KeyId _openSpecialEnvironmentInformation = KeyId.U;

    /// <summary>
    /// View Tutorial Details
    /// </summary>
    [ObservableProperty]
    private KeyId _checkTutorialDetails = KeyId.G;

    /// <summary>
    /// Hold to Open Elemental Sight
    /// </summary>
    [ObservableProperty]
    private KeyId _elementalSight = KeyId.MouseMiddleButton;

    /// <summary>
    /// Show Cursor
    /// </summary>
    [ObservableProperty]
    private KeyId _showCursor = KeyId.LeftAlt;

    /// <summary>
    /// Open Party Setup Screen
    /// </summary>
    [ObservableProperty]
    private KeyId _openPartySetupScreen = KeyId.L;

    /// <summary>
    /// Open Friends Screen
    /// </summary>
    [ObservableProperty]
    private KeyId _openFriendsScreen = KeyId.O;

    /// <summary>
    /// Hide Main UI
    /// </summary>
    [ObservableProperty]
    private KeyId _hideUI = KeyId.Slash;

    #endregion

}

public static class KeyIdConverter
{

    /// <summary>
    /// Convert KeyId to a string (multi-language support can be provided in the future), and the display of key names should be as consistent as possible with Genshin Impact UI.
    /// </summary>
    /// <param name="value"></param>
    /// <returns></returns>
    public static string ToName(this KeyId value)
    {
        return ToChineseName(value);
    }

    private static string ToChineseName(KeyId value) 
    {
        return value switch
        {
            // Keystrokes that need to be translated separately
            KeyId.None => "<未指定>",
            KeyId.Unknown => "<未知>",
            KeyId.MouseLeftButton => "left mouse button",
            KeyId.MouseRightButton => "right mouse button",
            KeyId.MouseMiddleButton => "middle mouse button",
            KeyId.MouseSideButton1 => "Mouse side button 1",
            KeyId.MouseSideButton2 => "Mouse side button 2",
            KeyId.Apps => "Menu key",
            // Parts that do not need to be translated separately
            _ => EnglishKeyNameToChinese(value),
        };
    }

    private static string EnglishKeyNameToChinese(KeyId value)
    {
        var engName = ToEnglishName(value);
        if (engName.StartsWith("Left ") || engName.StartsWith("Right "))
        {
            return engName.Replace("Left ", "Left").Replace("Right ", "Right");
        }
        return engName;
    }

    private static string ToEnglishName(KeyId value)
    {
        return value switch
        {
            // The part that needs to be converted
            KeyId.None => "<None>",
            KeyId.Unknown => "<Unknown>",
            KeyId.MouseLeftButton => "Mouse LButton",
            KeyId.MouseRightButton => "Mouse RButton",
            KeyId.MouseMiddleButton => "Mouse MButton",
            KeyId.MouseSideButton1 => "Mouse XButton1",
            KeyId.MouseSideButton2 => "Mouse XButton2",
            KeyId.Escape => "Esc",
            KeyId.PageUp => "Page Up",
            KeyId.PageDown => "Page Down",
            KeyId.CapsLock => "Caps Lock",
            KeyId.ScrollLock => "Scroll Lock",
            KeyId.LeftShift => "Left Shift",
            KeyId.RightShift => "Right Shift",
            KeyId.LeftCtrl => "Left Ctrl",
            KeyId.RightCtrl => "Right Ctrl",
            KeyId.LeftAlt => "Left Alt",
            KeyId.RightAlt => "Right Alt",
            KeyId.LeftWin => "Left Win",
            KeyId.RightWin => "Right Win",
            KeyId.Apps => "Menu",
            KeyId.Left => "←",
            KeyId.Up => "↑",
            KeyId.Right => "→",
            KeyId.Down => "↓",
            KeyId.D0 => "0",
            KeyId.D1 => "1",
            KeyId.D2 => "2",
            KeyId.D3 => "3",
            KeyId.D4 => "4",
            KeyId.D5 => "5",
            KeyId.D6 => "6",
            KeyId.D7 => "7",
            KeyId.D8 => "8",
            KeyId.D9 => "9",
            KeyId.Apostrophe => "'",
            KeyId.Comma => ",",
            KeyId.Minus => "-",
            KeyId.Equal => "=",
            KeyId.Period => ".",
            KeyId.Slash => "/",
            KeyId.Backslash => @"\",
            KeyId.Semicolon => ";",
            KeyId.LeftSquareBracket => "[",
            KeyId.RightSquareBracket => "]",
            KeyId.Tilde => "`",
            KeyId.NumLock => "Num Lock",
            KeyId.NumPad0 => "Num 0",
            KeyId.NumPad1 => "Num 1",
            KeyId.NumPad2 => "Num 2",
            KeyId.NumPad3 => "Num 3",
            KeyId.NumPad4 => "Num 4",
            KeyId.NumPad5 => "Num 5",
            KeyId.NumPad6 => "Num 6",
            KeyId.NumPad7 => "Num 7",
            KeyId.NumPad8 => "Num 8",
            KeyId.NumPad9 => "Num 9",
            KeyId.Decimal => "Num .",
            KeyId.Divide => "Num /",
            KeyId.Multiply => "Num *",
            KeyId.Subtract => "Num -",
            KeyId.Add => "Num +",
            KeyId.NumEnter => "Num Enter",
            // Enum name is used by default
            _ => value.ToString(),
        };
    }

    /// <summary>
    /// Convert KeyId to VK
    /// </summary>
    /// <param name="value"></param>
    /// <returns></returns>
    public static VK ToVK(this KeyId value)
    {
        return value switch
        {
            // These two values ​​​​are not in VK, and an exception is thrown.
            KeyId.None => throw new ArgumentOutOfRangeException(nameof(value), "No key specified, cannot be converted to VK."),
            KeyId.Unknown => throw new ArgumentOutOfRangeException(nameof(value), "Unknown key, cannot be converted to VK."),
            // The remaining values ​​are the same and can be transferred directly to
            _ => (VK)value,
        };
    }

    /// <summary>
    /// Convert KeyId to System.Windows.Input.Key
    /// </summary>
    /// <param name="value"></param>
    /// <returns></returns>
    public static Key ToInputKey(this KeyId value)
    {
        // Some keys have the same name, use name conversion
        try
        {
            return Enum.Parse<Key>(value.ToString());
        }
        catch
        {
            // Other keys are converted using lookup table method
            return value switch
            {
                KeyId.LeftWin => Key.LWin,
                KeyId.RightWin => Key.RWin,
                KeyId.Apostrophe => Key.Oem7,
                KeyId.Comma => Key.OemComma,
                KeyId.Minus => Key.OemMinus,
                KeyId.Equal => Key.OemPlus,
                KeyId.Period => Key.OemPeriod,
                KeyId.Slash => Key.Oem2,
                KeyId.Semicolon => Key.Oem1,
                KeyId.LeftSquareBracket => Key.Oem4,
                KeyId.Backslash => Key.Oem5,
                KeyId.RightSquareBracket => Key.Oem6,
                KeyId.Tilde => Key.Oem3,
                KeyId.Enter => Key.Enter,
                KeyId.ScrollLock => Key.Scroll,
                KeyId.PageUp => Key.Prior,
                KeyId.PageDown => Key.Next,
                KeyId.Backspace => Key.Back,
                KeyId.CapsLock => Key.Capital,
                // None, Unknown and mouse button throw exceptions
                _ => throw new ArgumentOutOfRangeException(nameof(value)),
            };
        }
    }

    /// <summary>
    /// Convert KeyId to MouseButton
    /// </summary>
    /// <param name="value"></param>
    /// <returns></returns>
    /// <exception cref="ArgumentOutOfRangeException"></exception>
    public static MouseButton ToMouseButton(this KeyId value)
    {
        return value switch
        {
            KeyId.MouseLeftButton => MouseButton.Left,
            KeyId.MouseRightButton => MouseButton.Right,
            KeyId.MouseMiddleButton => MouseButton.Middle,
            KeyId.MouseSideButton1 => MouseButton.XButton1,
            KeyId.MouseSideButton2 => MouseButton.XButton2,
            _ => throw new ArgumentOutOfRangeException(nameof(value), "Please use the ToInputKey method for keyboard keys"),
        };
    }

    /// <summary>
    /// [Experiment] Convert KeyId to Keys in WinForm (for compatibility with key burst function)
    /// </summary>
    /// <param name="value"></param>
    /// <returns></returns>
    public static Keys ToWinFormKeys(this KeyId value)
    {
        try
        {
            return Enum.Parse<Keys>(value.ToInputKey().ToString());
        }
        catch
        {
            return default;
        }
    }

    /// <summary>
    /// Convert VK to KeyId
    /// </summary>
    /// <param name="value"></param>
    /// <returns></returns>
    public static KeyId FromVK(VK value)
    {
        // Try to get the enumeration name of KeyId through the value of VK. If successful, it means that the corresponding VK is within the range supported by KeyId and will be converted directly; otherwise, Unknown is returned.
        return string.IsNullOrEmpty(Enum.GetName(typeof(KeyId), value)) ? KeyId.Unknown : (KeyId)value;
    }

    /// <summary>
    /// Convert System.Windows.Input.Key to KeyId
    /// </summary>
    /// <param name="value"></param>
    /// <returns></returns>
    public static KeyId FromInputKey(Key value)
    {
        // Some keys have the same name, use name conversion
        try
        {
            return Enum.Parse<KeyId>(value.ToString());
        }
        catch
        {
            // Other keys are converted using lookup table method
            return value switch
            {
                Key.LWin => KeyId.LeftWin,
                Key.RWin => KeyId.RightWin,
                Key.Oem7 => KeyId.Apostrophe,
                Key.OemComma => KeyId.Comma,
                Key.OemMinus => KeyId.Minus,
                Key.OemPlus => KeyId.Equal,
                Key.OemPeriod => KeyId.Period,
                Key.Oem2 => KeyId.Slash,
                Key.Oem1 => KeyId.Semicolon,
                Key.Oem4 => KeyId.LeftSquareBracket,
                Key.Oem5 => KeyId.Backslash,
                Key.Oem6 => KeyId.RightSquareBracket,
                Key.Oem3 => KeyId.Tilde,
                Key.Enter => KeyId.Enter,
                Key.Scroll => KeyId.ScrollLock,
                Key.Prior => KeyId.PageUp,
                Key.Next => KeyId.PageDown,
                Key.Back => KeyId.Backspace,
                Key.Capital => KeyId.CapsLock,
                // Supports returning Unknown for values ​​outside the list
                _ => KeyId.Unknown,
            };
        }
    }

    /// <summary>
    /// Convert MouseButton to KeyId
    /// </summary>
    /// <param name="value"></param>
    /// <returns></returns>
    public static KeyId FromMouseButton(MouseButton value)
    {
        return value switch
        {
            MouseButton.Left => KeyId.MouseLeftButton,
            MouseButton.Right => KeyId.MouseRightButton,
            MouseButton.Middle => KeyId.MouseMiddleButton,
            MouseButton.XButton1 => KeyId.MouseSideButton1,
            MouseButton.XButton2 => KeyId.MouseSideButton2,
            _ => KeyId.Unknown,
        };
    }

}

/// <summary>
/// Used to decouple from VK/Windows.Input.Key. The value corresponds to VK, but only includes the keys in the US keyboard (104 keys, excluding media control, etc.) and the mouse.
/// </summary>
public enum KeyId
{
    /// <summary>None</summary>
    None = 0x00,

    /// <summary>Unknown key</summary>
    Unknown = 0xFF,

    #region 鼠标按键

    /// <summary>Left mouse button</summary>
    MouseLeftButton = 0x01,

    /// <summary>Right mouse button</summary>
    MouseRightButton = 0x02,

    /// <summary>Middle mouse button (scroll wheel) </summary>
    MouseMiddleButton = 0x04,

    /// <summary>Mouse side button 1 (back) </summary>
    MouseSideButton1 = 0x05,

    /// <summary>Mouse side button 2 (forward) </summary>
    MouseSideButton2 = 0x06,

    #endregion

    #region F键区

    /// <summary>F1</summary>
    F1 = 0x70,

    /// <summary>F2</summary>
    F2 = 0x71,

    /// <summary>F3</summary>
    F3 = 0x72,

    /// <summary>F4</summary>
    F4 = 0x73,

    /// <summary>F5</summary>
    F5 = 0x74,

    /// <summary>F6</summary>
    F6 = 0x75,

    /// <summary>F7</summary>
    F7 = 0x76,

    /// <summary>F8</summary>
    F8 = 0x77,

    /// <summary>F9</summary>
    F9 = 0x78,

    /// <summary>F10</summary>
    F10 = 0x79,

    /// <summary>F11</summary>
    F11 = 0x7A,

    /// <summary>F12</summary>
    F12 = 0x7B,

    #endregion

    #region 控制&功能键

    /// <summary>Esc</summary>
    Escape = 0x1B,

    /// <summary>PrintScreen</summary>
    PrintScreen = 0x2C,

    /// <summary>ScrollLock</summary>
    ScrollLock = 0x91,

    /// <summary>Pause</summary>
    Pause = 0x13,

    /// <summary>Insert</summary>
    Insert = 0x2D,

    /// <summary>Delete</summary>
    Delete = 0x2E,

    /// <summary>Home</summary>
    Home = 0x24,

    /// <summary>End</summary>
    End = 0x23,

    /// <summary>Page Up</summary>
    PageUp = 0x21,

    /// <summary>Page Down</summary>
    PageDown = 0x22,

    /// <summary>BackspaceBackspace</summary>
    Backspace = 0x08,

    /// <summary>Tab</summary>
    Tab = 0x09,

    /// <summary>Caps Lock</summary>
    CapsLock = 0x14,

    /// <summary>Enter</summary>
    Enter = 0x0D,

    ///// <summary>Shift</summary>
    //Shift = 0x10,

    /// <summary>LeftShift</summary>
    LeftShift = 0xA0,

    /// <summary>RightShift</summary>
    RightShift = 0xA1,

    ///// <summary>Ctrl</summary>
    //Ctrl = 0x11,

    /// <summary>Left Ctrl</summary>
    LeftCtrl = 0xA2,

    /// <summary>Right Ctrl</summary>
    RightCtrl = 0xA3,

    ///// <summary>Alt</summary>
    //Alt = 0x12,

    /// <summary>LeftAlt</summary>
    LeftAlt = 0xA4,

    /// <summary>RightAlt</summary>
    RightAlt = 0xA5,

    /// <summary>Left Win Key (Microsoft Natural Keyboard)</summary>
    LeftWin = 0x5B,

    /// <summary>Right Win Key (Microsoft Natural Keyboard)</summary>
    RightWin = 0x5C,

    /// <summary>Menu Key (Microsoft Natural Keyboard)</summary>
    Apps = 0x5D,

    /// <summary>Spacebar</summary>
    Space = 0x20,

    #endregion

    #region 方向键

    /// <summary>Directional keys ←</summary>
    Left = 0x25,

    /// <summary>Directional keys ↑</summary>
    Up = 0x26,

    /// <summary>Directional keys →</summary>
    Right = 0x27,

    /// <summary>Directional keys ↓</summary>
    Down = 0x28,

    #endregion

    #region 字母区 - 字母

    /// <summary>A</summary>
    A = 0x41,

    /// <summary>B</summary>
    B = 0x42,

    /// <summary>C</summary>
    C = 0x43,

    /// <summary>D</summary>
    D = 0x44,

    /// <summary>E</summary>
    E = 0x45,

    /// <summary>F</summary>
    F = 0x46,

    /// <summary>G</summary>
    G = 0x47,

    /// <summary>H</summary>
    H = 0x48,

    /// <summary>I</summary>
    I = 0x49,

    /// <summary>J</summary>
    J = 0x4A,

    /// <summary>K</summary>
    K = 0x4B,

    /// <summary>L</summary>
    L = 0x4C,

    /// <summary>M</summary>
    M = 0x4D,

    /// <summary>N</summary>
    N = 0x4E,

    /// <summary>O</summary>
    O = 0x4F,

    /// <summary>P</summary>
    P = 0x50,

    /// <summary>Q</summary>
    Q = 0x51,

    /// <summary>R</summary>
    R = 0x52,

    /// <summary>S</summary>
    S = 0x53,

    /// <summary>T</summary>
    T = 0x54,

    /// <summary>U</summary>
    U = 0x55,

    /// <summary>V</summary>
    V = 0x56,

    /// <summary>W</summary>
    W = 0x57,

    /// <summary>X</summary>
    X = 0x58,

    /// <summary>Y</summary>
    Y = 0x59,

    /// <summary>Z</summary>
    Z = 0x5A,

    #endregion

    #region 字母区 - 数字

    /// <summary>0</summary>
    D0 = 0x30,

    /// <summary>1</summary>
    D1 = 0x31,

    /// <summary>2</summary>
    D2 = 0x32,

    /// <summary>3</summary>
    D3 = 0x33,

    /// <summary>4</summary>
    D4 = 0x34,

    /// <summary>5</summary>
    D5 = 0x35,

    /// <summary>6</summary>
    D6 = 0x36,

    /// <summary>7</summary>
    D7 = 0x37,

    /// <summary>8</summary>
    D8 = 0x38,

    /// <summary>9</summary>
    D9 = 0x39,

    #endregion

    #region 字母区 - 符号

    /// <summary>Quotation marks '</summary>
    Apostrophe = 0xDE,

    /// <summary>Comma ,</summary>
    Comma = 0xBC,

    /// <summary>Connector -</summary>
    Minus = 0xBD,

    /// <summary>Equal sign =</summary>
    Equal = 0xBB,

    /// <summary>Period .</summary>
    Period = 0xBE,

    /// <summary>slash /</summary>
    Slash = 0xBF,

    /// <summary>Backslash \</summary>
    Backslash = 0xE2,

    /// <summary>Semicolon ;</summary>
    Semicolon = 0xBA,

    /// <summary>Left square bracket [</summary>
    LeftSquareBracket = 0xDB,

    /// <summary>right square bracket ]</summary>
    RightSquareBracket = 0xDD,

    /// <summary>Tilde `</summary>
    Tilde = 0xC0,

    #endregion

    #region 小键盘区

    /// <summary>Num Lock</summary>
    NumLock = 0x90,

    /// <summary>Num 0</summary>
    NumPad0 = 0x60,

    /// <summary>Num 1</summary>
    NumPad1 = 0x61,

    /// <summary>Num 2</summary>
    NumPad2 = 0x62,

    /// <summary>Num 3</summary>
    NumPad3 = 0x63,

    /// <summary>Num 4</summary>
    NumPad4 = 0x64,

    /// <summary>Num 5</summary>
    NumPad5 = 0x65,

    /// <summary>Num 6</summary>
    NumPad6 = 0x66,

    /// <summary>Num 7</summary>
    NumPad7 = 0x67,

    /// <summary>Num 8</summary>
    NumPad8 = 0x68,

    /// <summary>Num 9</summary>
    NumPad9 = 0x69,

    /// <summary>Num .</summary>
    Decimal = 0x6E,

    /// <summary>Num /</summary>
    Divide = 0x6F,

    /// <summary>Num *</summary>
    Multiply = 0x6A,

    /// <summary>Num -</summary>
    Subtract = 0x6D,

    /// <summary>Num +</summary>
    Add = 0x6B,

    /// <summary>Num Enter</summary>
    NumEnter = 0x0E,

    #endregion

}
