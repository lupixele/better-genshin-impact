using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Helpers;
using Fischless.GameCapture;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace BetterGenshinImpact.GameTask;

/// <summary>
/// "Windowed Game Optimization" for Windows 11 (System Settings → Display → Graphics). BitBlt screenshots are not available when enabled.
/// <para>
/// The setting is stored in the registry value specified by <see cref="UserGpuPreferencesRegistry"/>, with the field name SwapEffectUpgradeEnable:
/// The single application setting is 257/256, the global default value is 1/0, the lowest bit is a switch, the other bits are maintained by the system and are retained when modified.
/// </para>
/// <para>
/// Only the single application settings of Genshin Impact (national server YuanShen.exe, international server GenshinImpact.exe) are changed, and they are permanently closed and will not be restored;
/// The global default value will no longer be changed, and the value previously written into the global value will not be changed.
/// Single-application settings take precedence over global defaults, so changing only global settings when the exe already has 257 files is invalid.
/// </para>
/// <para>
/// The system only reads this setting when the game is started, and the modification will not take effect until the game is restarted.
/// In addition, when automatic HDR is turned on, the system may still enable windowing optimization for the game, and automatic HDR is not processed here.
/// </para>
/// </summary>
public static class WindowedOptimizationRegistryHelper
{
    private const string SettingName = UserGpuPreferencesRegistry.SwapEffectUpgradeSettingName;

    /// <summary>
    /// The value written by the system when single-application window optimization is "off"
    /// </summary>
    private const int DisabledValue = 256;

    private static readonly string[] GameExeNames = ["YuanShen.exe", "GenshinImpact.exe"];

    /// <summary>
    /// You need to turn off window optimization when the switch is on, Win11 and the screenshot method is BitBlt.
    /// </summary>
    public static bool IsEnabled(AllConfig config) =>
        OsVersionHelper.IsWindows11_OrGreater
        && config.AutoFixWin11BitBlt
        && config.CaptureMode == nameof(CaptureModes.BitBlt);

    /// <summary>
    /// When <see cref="IsEnabled"/> is met, the window optimization of Genshin Impact exe is turned off and the log is recorded. No exception will be thrown
    /// </summary>
    /// <param name="config">Configuration</param>
    /// <param name="logger">Log</param>
    /// <param name="exePaths">Extra exe paths to be processed (installation path, running game process path), those that are not Genshin Impact exe will be ignored.
    /// Genshin Impact exes that already have single-application settings in the registry will always be processed</param>
    /// <returns>The exe path actually modified this time</returns>
    public static IReadOnlyList<string> DisableIfEnabled(AllConfig config, ILogger logger, params string?[] exePaths)
    {
        if (!IsEnabled(config))
        {
            return [];
        }

        try
        {
            var changed = new List<string>();
            foreach (var result in Disable(exePaths))
            {
                if (result.AutoHdrEnabled)
                {
                    logger.LogDebug("Genshin Impact has turned on Windows Auto HDR, and the system may still enable windowing optimization, causing BitBlt screenshot exceptions: {Path}", result.ExePath);
                }

                if (result.OriginalToken != result.NewToken)
                {
                    logger.LogInformation("Genshin Impact's Windows windowing optimization has been turned off to support BitBlt ({Setting}: {Original} -> {New}): {Path}",
                        SettingName, result.OriginalToken ?? "Follow the big picture", result.NewToken, result.ExePath);
                    changed.Add(result.ExePath);
                }
            }

            return changed;
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "Turning off Windows windowing optimization failed");
            return [];
        }
    }

    private static List<ExeResult> Disable(IEnumerable<string?> exePaths)
    {
        lock (UserGpuPreferencesRegistry.SyncRoot)
        {
            using var key = Registry.CurrentUser.CreateSubKey(UserGpuPreferencesRegistry.KeyPath, writable: true);
            var globalSettings = UserGpuPreferencesRegistry.ParseSettings(
                key.GetValue(UserGpuPreferencesRegistry.GlobalSettingsValueName) as string);
            var globalSwapEffectToken = UserGpuPreferencesRegistry.GetSetting(globalSettings, SettingName);
            // When the global default value is not explicitly turned off (including the absence of this field, the newer Win11 may be turned on by default), it will be treated as turned on.
            var globalSwapEffectOn = !int.TryParse(globalSwapEffectToken, out var globalFlags) || (globalFlags & 1) == 1;
            var globalAutoHdrOn = UserGpuPreferencesRegistry.IsFlagOn(
                UserGpuPreferencesRegistry.GetSetting(globalSettings, UserGpuPreferencesRegistry.AutoHdrSettingName));

            // Put the existing value name in the registry first. If the same path has different case, the value name written by the system will be used.
            var valueNames = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in key.GetValueNames().Concat(exePaths.Select(UserGpuPreferencesRegistry.NormalizeExePath)))
            {
                if (name != null && IsGameExe(name) && seen.Add(name))
                {
                    valueNames.Add(name);
                }
            }

            var results = new List<ExeResult>();
            foreach (var valueName in valueNames)
            {
                var rawValue = key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                if (rawValue is not null and not string)
                {
                    continue;
                }

                var settings = UserGpuPreferencesRegistry.ParseSettings(rawValue as string);
                var originalToken = UserGpuPreferencesRegistry.GetSetting(settings, SettingName);
                var autoHdrToken = UserGpuPreferencesRegistry.GetSetting(settings, UserGpuPreferencesRegistry.AutoHdrSettingName);
                var autoHdrOn = autoHdrToken != null ? UserGpuPreferencesRegistry.IsFlagOn(autoHdrToken) : globalAutoHdrOn;

                string? newToken = null;
                if (originalToken != null)
                {
                    // There is this field in the single application settings: it will be cleared only when the lowest bit is 1; if it is not a number, it will not be recognized and will not be moved.
                    if (int.TryParse(originalToken, out var flags) && (flags & 1) == 1)
                    {
                        newToken = (flags & ~1).ToString();
                    }
                }
                else if (globalSwapEffectOn)
                {
                    // If there is no such field, the global default value will be followed. If the global is not explicitly closed, add a single-application "off"
                    newToken = DisabledValue.ToString();
                }

                if (newToken != null)
                {
                    UserGpuPreferencesRegistry.SetSetting(settings, SettingName, newToken);
                    var valueKind = rawValue is string ? key.GetValueKind(valueName) : RegistryValueKind.String;
                    key.SetValue(valueName, UserGpuPreferencesRegistry.FormatSettings(settings), valueKind);
                }

                results.Add(new ExeResult(valueName, originalToken, newToken ?? originalToken, autoHdrOn));
            }

            return results;
        }
    }

    private static bool IsGameExe(string path)
    {
        var fileName = Path.GetFileName(path);
        return GameExeNames.Any(n => string.Equals(fileName, n, StringComparison.OrdinalIgnoreCase));
    }

    private sealed record ExeResult(string ExePath, string? OriginalToken, string? NewToken, bool AutoHdrEnabled);
}
