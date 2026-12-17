using BetterGenshinImpact.Core.Config;
using Microsoft.Win32;
using Newtonsoft.Json;
using System;
using System.Diagnostics;
using System.IO;

namespace BetterGenshinImpact.GameTask;

/// <summary>
/// "Auto HDR" for Windows (System Settings → Display → Graphics → Auto HDR for apps).
/// <para>
/// The setting is stored in the registry value specified by <see cref="UserGpuPreferencesRegistry"/>, with the field name AutoHDREnable,
/// The lowest bit is the switch (2097/2096, 6193/6192, 4147/4146...), the other bits are maintained by the system and are retained when modified.
/// </para>
/// <para>
/// The system only reads this setting when the game starts, so it is only temporarily closed before BetterGI starts the game, and then written back to the original value after the game exits.
/// In order to be able to write back even after BetterGI exits abnormally, the original value will be saved and restored before starting the game next time.
/// </para>
/// </summary>
public static class WindowsAutoHdrRegistryHelper
{
    private const string AutoHdrSettingName = UserGpuPreferencesRegistry.AutoHdrSettingName;

    /// <summary>
    /// Value written by the system when Single App Auto HDR is Off
    /// </summary>
    private const int DisabledAutoHdrValue = 2096;

    private static readonly string BackupFilePath = Global.Absolute(@"User\windows_auto_hdr_backup.json");

    private static AutoHdrBackup? _pendingBackup;

    /// <summary>
    /// Called before starting the game: If Windows will apply automatic HDR to the exe, temporarily close it and record the original value
    /// </summary>
    /// <param name="exePath">Game exe path</param>
    /// <param name="message">Instructions when actually modified, null when not modified</param>
    /// <returns>Have the registry been modified</returns>
    public static bool TryDisableForLaunch(string exePath, out string? message)
    {
        message = null;
        lock (UserGpuPreferencesRegistry.SyncRoot)
        {
            // Coming here means that the game is not running and the last backup can be written back.
            RestoreCore();

            var valueName = UserGpuPreferencesRegistry.NormalizeExePath(exePath);
            if (valueName == null)
            {
                return false;
            }

            using var key = Registry.CurrentUser.CreateSubKey(UserGpuPreferencesRegistry.KeyPath, writable: true);
            var originalValue = key.GetValue(valueName) as string;
            var settings = UserGpuPreferencesRegistry.ParseSettings(originalValue);
            var originalToken = UserGpuPreferencesRegistry.GetSetting(settings, AutoHdrSettingName);

            if (originalToken != null)
            {
                // There is automatic HDR in single application settings: the lowest bit is 0, which is off.
                if (!int.TryParse(originalToken, out var flags) || (flags & 1) == 0)
                {
                    return false;
                }

                UserGpuPreferencesRegistry.SetSetting(settings, AutoHdrSettingName, (flags & ~1).ToString());
            }
            else
            {
                // Follow global defaults when there are no per-app settings
                if (!IsGlobalAutoHdrEnabled(key))
                {
                    return false;
                }

                UserGpuPreferencesRegistry.SetSetting(settings, AutoHdrSettingName, DisabledAutoHdrValue.ToString());
            }

            var backup = new AutoHdrBackup
            {
                ValueName = valueName,
                OriginalValue = originalValue,
                OriginalAutoHdrToken = originalToken,
            };
            // Download the disk first and then write the registry to avoid crashing after writing the registry and causing the original value to be lost.
            SaveBackupFile(backup);
            key.SetValue(valueName, UserGpuPreferencesRegistry.FormatSettings(settings), RegistryValueKind.String);
            _pendingBackup = backup;

            message = $"{AutoHdrSettingName}: {originalToken ?? "Follow the big picture"} -> {UserGpuPreferencesRegistry.GetSetting(settings, AutoHdrSettingName)}";
            return true;
        }
    }

    /// <summary>
    /// Writes back the automatic HDR settings recorded before startup; does nothing if there are no records to restore
    /// </summary>
    public static bool Restore()
    {
        lock (UserGpuPreferencesRegistry.SyncRoot)
        {
            return RestoreCore();
        }
    }

    private static bool RestoreCore()
    {
        var backup = _pendingBackup ?? LoadBackupFile();
        if (backup == null || string.IsNullOrEmpty(backup.ValueName))
        {
            DeleteBackupFile();
            return false;
        }

        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(UserGpuPreferencesRegistry.KeyPath, writable: true);
            // During the running of the game, the system or windowing optimization may have rewritten other fields with the same value. Only restore AutoHDREnable.
            var settings = UserGpuPreferencesRegistry.ParseSettings(key.GetValue(backup.ValueName) as string);
            if (backup.OriginalAutoHdrToken != null)
            {
                UserGpuPreferencesRegistry.SetSetting(settings, AutoHdrSettingName, backup.OriginalAutoHdrToken);
            }
            else
            {
                UserGpuPreferencesRegistry.RemoveSetting(settings, AutoHdrSettingName);
            }

            if (backup.OriginalValue == null && settings.Count == 0)
            {
                key.DeleteValue(backup.ValueName, throwOnMissingValue: false);
            }
            else
            {
                key.SetValue(backup.ValueName, UserGpuPreferencesRegistry.FormatSettings(settings), RegistryValueKind.String);
            }

            return true;
        }
        catch (Exception e)
        {
            Debug.WriteLine(e);
            return false;
        }
        finally
        {
            _pendingBackup = null;
            DeleteBackupFile();
        }
    }

    private static bool IsGlobalAutoHdrEnabled(RegistryKey key) =>
        UserGpuPreferencesRegistry.IsFlagOn(UserGpuPreferencesRegistry.GetSetting(
            UserGpuPreferencesRegistry.ParseSettings(key.GetValue(UserGpuPreferencesRegistry.GlobalSettingsValueName) as string),
            AutoHdrSettingName));

    private static AutoHdrBackup? LoadBackupFile()
    {
        try
        {
            return File.Exists(BackupFilePath)
                ? JsonConvert.DeserializeObject<AutoHdrBackup>(File.ReadAllText(BackupFilePath))
                : null;
        }
        catch (Exception e)
        {
            Debug.WriteLine(e);
            return null;
        }
    }

    private static void SaveBackupFile(AutoHdrBackup backup)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(BackupFilePath)!);
        File.WriteAllText(BackupFilePath, JsonConvert.SerializeObject(backup, Formatting.Indented));
    }

    private static void DeleteBackupFile()
    {
        try
        {
            File.Delete(BackupFilePath);
        }
        catch (Exception e)
        {
            Debug.WriteLine(e);
        }
    }

    private sealed class AutoHdrBackup
    {
        /// <summary>
        /// The value name under UserGpuPreferences, that is, the full path of the game exe
        /// </summary>
        public string ValueName { get; set; } = string.Empty;

        /// <summary>
        /// The entire value before modification, null means there was no such value originally
        /// </summary>
        public string? OriginalValue { get; set; }

        /// <summary>
        /// AutoHDREnable before modification, null means that this field did not originally exist (follow the global)
        /// </summary>
        public string? OriginalAutoHdrToken { get; set; }
    }
}
