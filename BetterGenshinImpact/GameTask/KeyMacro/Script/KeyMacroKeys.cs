using System;
using System.Collections.Generic;
using System.Linq;
using Vanara.PInvoke;

namespace BetterGenshinImpact.GameTask.KeyMacro.Script;

/// <summary>
/// The key names of key macros, comparison of mouse key names and virtual keys, and human-readable names displayed on the interface.
/// Names are not case-sensitive; use <see cref="GetName"/> to return the canonical name when writing back to the script
/// </summary>
public static class KeyMacroKeys
{
    /// <summary>
    /// Key name → virtual key (case insensitive). The first name of the same virtual key is the canonical name
    /// </summary>
    private static readonly Dictionary<string, User32.VK> KeyAliases = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// virtualkey → canonical name
    /// </summary>
    private static readonly Dictionary<User32.VK, string> CanonicalNames = [];

    /// <summary>
    /// virtual key → human-readable name
    /// </summary>
    private static readonly Dictionary<User32.VK, string> DisplayNames = [];

    /// <summary>
    /// The virtual key name of the mouse button. When it appears in the keyboard command, it prompts to use the mouse command instead.
    /// </summary>
    private static readonly HashSet<string> MouseKeyNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "lbutton", "rbutton", "mbutton", "xbutton1", "xbutton2",
        "vk_lbutton", "vk_rbutton", "vk_mbutton", "vk_xbutton1", "vk_xbutton2"
    };

    /// <summary>
    /// Mouse button name → mouse button (case insensitive)
    /// </summary>
    private static readonly Dictionary<string, KeyMacroMouseButton> ButtonAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["left"] = KeyMacroMouseButton.Left,
        ["right"] = KeyMacroMouseButton.Right,
        ["middle"] = KeyMacroMouseButton.Middle,
        ["x1"] = KeyMacroMouseButton.X1,
        ["xbutton1"] = KeyMacroMouseButton.X1,
        ["x2"] = KeyMacroMouseButton.X2,
        ["xbutton2"] = KeyMacroMouseButton.X2
    };

    /// <summary>
    /// Key names (canonical names) used for completion and quick search, arranged in order of common use
    /// </summary>
    public static IReadOnlyList<string> CompletionKeyNames { get; }

    /// <summary>
    /// Mouse key names used for completion and quick search
    /// </summary>
    public static IReadOnlyList<string> CompletionButtonNames { get; } = ["left", "right", "middle", "x1", "x2"];

    static KeyMacroKeys()
    {
        // Letters, numbers, function keys, and keypad are arranged continuously according to the virtual key number.
        for (var i = 0; i < 26; i++)
        {
            var name = ((char)('a' + i)).ToString();
            Register((User32.VK)(0x41 + i), name.ToUpperInvariant(), name);
        }

        for (var i = 0; i < 10; i++)
        {
            Register((User32.VK)(0x30 + i), i.ToString(), i.ToString());
        }

        for (var i = 0; i < 24; i++)
        {
            Register((User32.VK)(0x70 + i), $"F{i + 1}", $"f{i + 1}");
        }

        for (var i = 0; i < 10; i++)
        {
            Register((User32.VK)(0x60 + i), $"Numpad {i}", $"numpad{i}");
        }

        // Commonly used function keys: the first name is the standard name, followed by the compatible writing method
        Register(User32.VK.VK_SPACE, "Space", "space");
        Register(User32.VK.VK_RETURN, "Enter", "enter", "return");
        Register(User32.VK.VK_TAB, "Tab", "tab");
        Register(User32.VK.VK_ESCAPE, "Esc", "esc", "escape");
        Register(User32.VK.VK_BACK, "Backspace", "backspace", "back");
        Register(User32.VK.VK_DELETE, "Delete", "delete", "del");
        Register(User32.VK.VK_INSERT, "Insert", "insert", "ins");
        Register(User32.VK.VK_HOME, "Home", "home");
        Register(User32.VK.VK_END, "End", "end");
        Register(User32.VK.VK_PRIOR, "PageUp", "pageup", "pgup", "prior");
        Register(User32.VK.VK_NEXT, "PageDown", "pagedown", "pgdn", "next");
        Register(User32.VK.VK_UP, "↑", "up");
        Register(User32.VK.VK_DOWN, "↓", "down");
        Register(User32.VK.VK_LEFT, "←", "left");
        Register(User32.VK.VK_RIGHT, "→", "right");
        Register(User32.VK.VK_SHIFT, "Shift", "shift");
        Register(User32.VK.VK_LSHIFT, "Left Shift", "lshift");
        Register(User32.VK.VK_RSHIFT, "Right Shift", "rshift");
        Register(User32.VK.VK_CONTROL, "Ctrl", "ctrl", "control");
        Register(User32.VK.VK_LCONTROL, "Left Ctrl", "lctrl", "lcontrol");
        Register(User32.VK.VK_RCONTROL, "Right Ctrl", "rctrl", "rcontrol");
        Register(User32.VK.VK_MENU, "Alt", "alt", "menu");
        Register(User32.VK.VK_LMENU, "Left Alt", "lalt", "lmenu");
        Register(User32.VK.VK_RMENU, "Right Alt", "ralt", "rmenu");
        Register(User32.VK.VK_CAPITAL, "CapsLock", "capslock", "capital");
        Register(User32.VK.VK_LWIN, "Left Win", "lwin");
        Register(User32.VK.VK_RWIN, "Right Win", "rwin");
        Register(User32.VK.VK_APPS, "Menu key", "apps");
        Register(User32.VK.VK_PAUSE, "Pause", "pause");
        Register(User32.VK.VK_SNAPSHOT, "PrintScreen", "printscreen", "snapshot");
        Register(User32.VK.VK_NUMLOCK, "NumLock", "numlock");
        Register(User32.VK.VK_SCROLL, "ScrollLock", "scrolllock");
        Register(User32.VK.VK_MULTIPLY, "小键盘 *", "multiply");
        Register(User32.VK.VK_ADD, "小键盘 +", "add");
        Register(User32.VK.VK_SUBTRACT, "Keyboard -", "subtract");
        Register(User32.VK.VK_DECIMAL, "Keyboard .", "decimal");
        Register(User32.VK.VK_DIVIDE, "小键盘 /", "divide");

        // Symbol keys only register human-readable names, and oem_* virtual key names are used in the script (parsed through TryParseKey's virtual key names)
        DisplayNames[User32.VK.VK_OEM_1] = ";";
        DisplayNames[User32.VK.VK_OEM_PLUS] = "=";
        DisplayNames[User32.VK.VK_OEM_COMMA] = ",";
        DisplayNames[User32.VK.VK_OEM_MINUS] = "-";
        DisplayNames[User32.VK.VK_OEM_PERIOD] = ".";
        DisplayNames[User32.VK.VK_OEM_2] = "/";
        DisplayNames[User32.VK.VK_OEM_3] = "`";
        DisplayNames[User32.VK.VK_OEM_4] = "[";
        DisplayNames[User32.VK.VK_OEM_5] = "\\";
        DisplayNames[User32.VK.VK_OEM_6] = "]";
        DisplayNames[User32.VK.VK_OEM_7] = "'";

        // Completion list: Frequently used function keys first, followed by letters, numbers, and function keys
        string[] common =
        [
            "space", "lshift", "lctrl", "lalt", "tab", "esc", "enter", "backspace",
            "up", "down", "left", "right", "shift", "ctrl", "alt", "capslock"
        ];
        CompletionKeyNames = common
            .Concat(Enumerable.Range(0, 26).Select(i => ((char)('a' + i)).ToString()))
            .Concat(Enumerable.Range(0, 10).Select(i => i.ToString()))
            .Concat(Enumerable.Range(1, 12).Select(i => $"f{i}"))
            .Concat(["delete", "insert", "home", "end", "pageup", "pagedown"])
            .Concat(Enumerable.Range(0, 10).Select(i => $"numpad{i}"))
            .ToList();
    }

    /// <summary>
    /// Register a button: human-readable name and name list, the first name is the canonical name
    /// </summary>
    private static void Register(User32.VK vk, string displayName, params string[] names)
    {
        DisplayNames[vk] = displayName;
        CanonicalNames.TryAdd(vk, names[0]);
        foreach (var name in names)
        {
            KeyAliases.TryAdd(name, vk);
        }
    }

    /// <summary>
    /// Whether it is the virtual key name of the mouse button (lbutton, xbutton1, etc.)
    /// </summary>
    public static bool IsMouseKeyName(string name) => MouseKeyNames.Contains(name.Trim());

    /// <summary>
    /// Parse keyboard key names. Check common names first, and then parse according to Windows virtual key names (with or without vk_ prefix); mouse keys are not counted as keyboard keys
    /// </summary>
    /// <param name="name">Button name</param>
    /// <param name="vk">Parsed virtual key </param>
    /// <returns> Whether the parsing is successful </returns>
    public static bool TryParseKey(string name, out User32.VK vk)
    {
        vk = default;
        name = name.Trim();
        if (name.Length == 0 || IsMouseKeyName(name))
        {
            return false;
        }

        if (KeyAliases.TryGetValue(name, out vk))
        {
            return true;
        }

        // Virtual key names: only accept names starting with letters and consisting of alphanumeric underscores to prevent Enum.TryParse from treating numeric strings as enumeration values
        if (!char.IsAsciiLetter(name[0]) || !name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
        {
            return false;
        }

        var enumName = name.StartsWith("vk_", StringComparison.OrdinalIgnoreCase) ? name : "VK_" + name;
        return Enum.TryParse(enumName, true, out vk) && Enum.IsDefined(vk);
    }

    /// <summary>
    /// The canonical name of the virtual key, used when writing back scripts
    /// </summary>
    public static string GetName(User32.VK vk)
    {
        if (CanonicalNames.TryGetValue(vk, out var name))
        {
            return name;
        }

        var enumName = vk.ToString();
        return (enumName.StartsWith("VK_", StringComparison.Ordinal) ? enumName[3..] : enumName).ToLowerInvariant();
    }

    /// <summary>
    /// The human-readable name of the virtual key, as displayed on the interface
    /// </summary>
    public static string GetDisplayName(User32.VK vk)
    {
        return DisplayNames.TryGetValue(vk, out var name) ? name : GetName(vk).ToUpperInvariant();
    }

    /// <summary>
    /// Parse mouse button names
    /// </summary>
    /// <param name="name">Mouse button name</param>
    /// <param name="button">Parsed mouse button </param>
    /// <returns> Whether the parsing is successful </returns>
    public static bool TryParseButton(string name, out KeyMacroMouseButton button)
    {
        return ButtonAliases.TryGetValue(name.Trim(), out button);
    }

    /// <summary>
    /// The canonical name of the mouse button, used when writing back to the script
    /// </summary>
    public static string GetButtonName(KeyMacroMouseButton button) => button switch
    {
        KeyMacroMouseButton.Right => "right",
        KeyMacroMouseButton.Middle => "middle",
        KeyMacroMouseButton.X1 => "x1",
        KeyMacroMouseButton.X2 => "x2",
        _ => "left"
    };

    /// <summary>
    /// The human-readable name of the mouse button, as displayed on the interface
    /// </summary>
    public static string GetButtonDisplayName(KeyMacroMouseButton button) => button switch
    {
        KeyMacroMouseButton.Right => "Right click",
        KeyMacroMouseButton.Middle => "middle button",
        KeyMacroMouseButton.X1 => "Side button 1",
        KeyMacroMouseButton.X2 => "Side button 2",
        _ => "left click"
    };
}
