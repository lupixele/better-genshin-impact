using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace BetterGenshinImpact.GameTask;

/// <summary>
/// Public read and write of HKCU\Software\Microsoft\DirectX\UserGpuPreferences.
/// <para>
/// The single application settings in System Settings → Display → Graphics are stored under this key: the value name is the full path of the exe,
/// The value is a string concatenated with "Key=Value;", for example, "SwapEffectUpgradeEnable=257;AutoHDREnable=6193;GpuPreference=2;".
/// Fields not included in single-application settings follow the global default value of DirectXUserGlobalSettings under the same key.
/// </para>
/// <para>
/// Multiple functions such as automatic HDR and window optimization will change different fields in the same value, which must be in <see cref="SyncRoot"/>
/// Press "Read → Only change own fields → Write back" to avoid overwriting each other.
/// </para>
/// </summary>
internal static class UserGpuPreferencesRegistry
{
    public const string KeyPath = @"Software\Microsoft\DirectX\UserGpuPreferences";
    public const string GlobalSettingsValueName = "DirectXUserGlobalSettings";

    public const string AutoHdrSettingName = "AutoHDREnable";
    public const string SwapEffectUpgradeSettingName = "SwapEffectUpgradeEnable";

    public static readonly object SyncRoot = new();

    /// <summary>
    /// Parse the "Key=Value;" string in the original order to ensure that other fields remain unchanged when writing back
    /// </summary>
    public static List<KeyValuePair<string, string>> ParseSettings(string? value)
    {
        var result = new List<KeyValuePair<string, string>>();
        if (string.IsNullOrEmpty(value))
        {
            return result;
        }

        foreach (var item in value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var separator = item.IndexOf('=');
            result.Add(separator < 0
                ? new KeyValuePair<string, string>(item, string.Empty)
                : new KeyValuePair<string, string>(item[..separator], item[(separator + 1)..]));
        }

        return result;
    }

    public static string FormatSettings(IEnumerable<KeyValuePair<string, string>> settings) =>
        string.Concat(settings.Select(s => $"{s.Key}={s.Value};"));

    /// <summary>
    /// The value of the field, returns null if there is no such field
    /// </summary>
    public static string? GetSetting(List<KeyValuePair<string, string>> settings, string name) =>
        settings.FirstOrDefault(s => IsSetting(s.Key, name)).Value;

    /// <summary>
    /// Rewrite the value of the field and append it to the end if there is no such field.
    /// </summary>
    public static void SetSetting(List<KeyValuePair<string, string>> settings, string name, string value)
    {
        var index = settings.FindIndex(s => IsSetting(s.Key, name));
        if (index >= 0)
        {
            settings[index] = new KeyValuePair<string, string>(settings[index].Key, value);
        }
        else
        {
            settings.Add(new KeyValuePair<string, string>(name, value));
        }
    }

    public static void RemoveSetting(List<KeyValuePair<string, string>> settings, string name) =>
        settings.RemoveAll(s => IsSetting(s.Key, name));

    /// <summary>
    /// The lowest bit of this type of switch field is the switch, and the other bits are maintained by the system: the lowest bit is 1, which means on
    /// </summary>
    public static bool IsFlagOn(string? token) =>
        int.TryParse(token, out var flags) && (flags & 1) == 1;

    /// <summary>
    /// Standardize into the value name format written by the system: complete backslash path. Registry value names themselves are not case sensitive
    /// </summary>
    public static string? NormalizeExePath(string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath))
        {
            return null;
        }

        try
        {
            return Path.GetFullPath(exePath.Trim().Trim('"'));
        }
        catch
        {
            return null;
        }
    }

    private static bool IsSetting(string key, string name) =>
        string.Equals(key, name, StringComparison.OrdinalIgnoreCase);
}
