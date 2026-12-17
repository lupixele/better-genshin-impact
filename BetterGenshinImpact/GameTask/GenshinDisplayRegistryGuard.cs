using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace BetterGenshinImpact.GameTask;

/// <summary>
/// After specifying the resolution, full-screen mode, and monitor with startup parameters, the game will write these values ​​into its own registry, and they will be used next time it is launched without parameters.
/// <para>
/// Here, the display settings of the game to be launched are backed up before startup, and then written back after the game window appears, without changing the user's own settings in the game.
/// The registry locations of the national server and the international server are different. Both may be installed on the computer, so the registry location is determined by the exe, and is confirmed again with the exe of the game process after startup.
/// </para>
/// </summary>
public sealed class GenshinDisplayRegistryGuard
{
    /// <summary>
    /// Unity's display setting value name prefix (followed by a hash suffix), for example Screenmanager Resolution Width_h182942802
    /// </summary>
    private static readonly string[] TrackedValuePrefixes = ["Screenmanager", "UnitySelectMonitor"];

    /// <summary>
    /// Interval to check registry after window appears
    /// </summary>
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Maximum number of checks after the window appears (once every 3 seconds, about 1 minute)
    /// </summary>
    private const int MaxCheckCount = 20;

    /// <summary>
    /// After writing back, if the game has not changed it after checking it several times in a row, the restoration is considered complete.
    /// </summary>
    private const int StableCheckCount = 3;

    private readonly string _exePath;
    private readonly string _registryKeyPath;
    private readonly Dictionary<string, RegistryEntry> _backup;
    private readonly ILogger _logger;

    private GenshinDisplayRegistryGuard(string exePath, string registryKeyPath, Dictionary<string, RegistryEntry> backup, ILogger logger)
    {
        _exePath = exePath;
        _registryKeyPath = registryKeyPath;
        _backup = backup;
        _logger = logger;
    }

    /// <summary>
    /// Called before starting the game: When the startup parameters will overwrite the display settings, back up the registry display settings corresponding to the exe
    /// </summary>
    /// <returns>Return null</returns> when restoration is not required
    public static GenshinDisplayRegistryGuard? TryBackup(string exePath, string arguments, ILogger logger)
    {
        if (!GenshinStartArguments.ContainsDisplayArguments(arguments))
        {
            return null;
        }

        var keyPath = ResolveRegistryKeyPath(exePath);
        if (keyPath == null)
        {
            logger.LogWarning("The game registry location corresponding to {Path} cannot be determined, and the resolution setting will not be restored after startup.", exePath);
            return null;
        }

        try
        {
            var backup = ReadTrackedValues(keyPath);
            if (backup.Count == 0)
            {
                // The game has not saved the display settings and there is no original value that can be restored.
                logger.LogDebug("There is no display setting in HKCU\\{Key} and it will not be restored after startup.", keyPath);
                return null;
            }

            logger.LogDebug("{Count} display settings in HKCU\\{Key} have been backed up", keyPath, backup.Count);
            return new GenshinDisplayRegistryGuard(exePath, keyPath, backup, logger);
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "Failed to back up game resolution registry settings");
            return null;
        }
    }

    /// <summary>
    /// Called after the game window appears: confirm that the process to which the window belongs is the backed up game, and then write the display settings back in the background
    /// </summary>
    public void RestoreAfterLaunch(nint hWnd)
    {
        var process = hWnd == IntPtr.Zero ? null : SystemControl.GetProcessByHandle(hWnd);
        if (process == null)
        {
            _logger.LogWarning("The game process after startup is not found and the resolution settings are not restored.");
            return;
        }

        var processExePath = SystemControl.GetProcessImagePath(process.Id);
        var processKeyPath = processExePath == null ? null : ResolveRegistryKeyPath(processExePath);
        if (!string.Equals(processKeyPath, _registryKeyPath, StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogWarning("The game process {ProcessPath} does not correspond to the started {ExePath}, and the resolution setting is not restored.",
                processExePath ?? process.ProcessName, _exePath);
            process.Dispose();
            return;
        }

        _ = Task.Run(async () =>
        {
            using (process)
            {
                try
                {
                    await RestoreLoopAsync(process);
                }
                catch (Exception e)
                {
                    _logger.LogWarning(e, "Failed to restore game resolution registry settings");
                }
            }
        });
    }

    private async Task RestoreLoopAsync(Process process)
    {
        // The value written by the game (that is, the value after the startup parameters take effect) is used to determine when the game exits.
        Dictionary<string, RegistryEntry>? launchValues = null;
        var restored = false;
        var stable = 0;

        for (var i = 0; i < MaxCheckCount && !(restored && stable >= StableCheckCount); i++)
        {
            await Task.Delay(CheckInterval);
            if (process.HasExited)
            {
                break;
            }

            var current = ReadTrackedValues(_registryKeyPath);
            if (SameValues(current, _backup))
            {
                stable++;
                continue;
            }

            // The registry is still the value of the startup parameter (the game has just written it, or it has been changed back by the game after writing it back). After writing it back to the original value, check it later.
            stable = 0;
            launchValues = current;
            WriteBackup();
            if (!restored)
            {
                _logger.LogDebug("The game has modified the resolution settings according to the startup parameters and has been restored to the original game settings.");
            }

            restored = true;
        }

        if (launchValues == null)
        {
            return;
        }

        // When the game exits, the value of the startup parameter may be written again; if the user changed it in the game, the user's change will be retained.
        await process.WaitForExitAsync();
        var final = ReadTrackedValues(_registryKeyPath);
        if (SameValues(final, launchValues))
        {
            WriteBackup();
            _logger.LogDebug("After exiting the game, the original resolution settings were restored again.");
        }
    }

    private void WriteBackup()
    {
        using var key = Registry.CurrentUser.OpenSubKey(_registryKeyPath, writable: true);
        if (key == null)
        {
            return;
        }

        foreach (var name in key.GetValueNames().Where(IsTrackedValueName))
        {
            if (!_backup.ContainsKey(name))
            {
                // Values ​​that do not exist before startup are caused by startup parameters. After deleting them, the game will return to its original default behavior.
                key.DeleteValue(name, throwOnMissingValue: false);
            }
        }

        foreach (var (name, entry) in _backup)
        {
            key.SetValue(name, entry.Value, entry.Kind);
        }
    }

    /// <summary>
    /// The registry location of the Unity game is HKCU\Software\{公司名}\{产品名}, both of which are written in the first two lines of {exe 名}_Data\app.info.
    /// If it cannot be read, infer the national server/international server by exe name
    /// </summary>
    internal static string? ResolveRegistryKeyPath(string exePath)
    {
        try
        {
            var exeName = Path.GetFileNameWithoutExtension(exePath);
            var appInfoPath = Path.Combine(Path.GetDirectoryName(exePath) ?? string.Empty, $"{exeName}_Data", "app.info");
            if (File.Exists(appInfoPath))
            {
                var lines = File.ReadAllLines(appInfoPath, Encoding.UTF8);
                if (lines.Length >= 2 && !string.IsNullOrWhiteSpace(lines[0]) && !string.IsNullOrWhiteSpace(lines[1]))
                {
                    return $@"Software\{lines[0].Trim()}\{lines[1].Trim()}";
                }
            }

            if (exeName.Equals("YuanShen", StringComparison.OrdinalIgnoreCase))
            {
                return GenshinHdrRegistryHelper.CnHdrRegistryParentKeyPath;
            }

            if (exeName.Equals("GenshinImpact", StringComparison.OrdinalIgnoreCase))
            {
                return GenshinHdrRegistryHelper.GlobalHdrRegistryParentKeyPath;
            }
        }
        catch (Exception e)
        {
            Debug.WriteLine(e);
        }

        return null;
    }

    private static bool IsTrackedValueName(string name)
    {
        return TrackedValuePrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase));
    }

    private static Dictionary<string, RegistryEntry> ReadTrackedValues(string keyPath)
    {
        var result = new Dictionary<string, RegistryEntry>(StringComparer.OrdinalIgnoreCase);
        using var key = Registry.CurrentUser.OpenSubKey(keyPath);
        if (key == null)
        {
            return result;
        }

        foreach (var name in key.GetValueNames().Where(IsTrackedValueName))
        {
            var value = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (value != null)
            {
                result[name] = new RegistryEntry(value, key.GetValueKind(name));
            }
        }

        return result;
    }

    private static bool SameValues(Dictionary<string, RegistryEntry> a, Dictionary<string, RegistryEntry> b)
    {
        return a.Count == b.Count && a.All(pair => b.TryGetValue(pair.Key, out var other) && pair.Value.Equals(other));
    }

    private sealed record RegistryEntry(object Value, RegistryValueKind Kind)
    {
        public bool Equals(RegistryEntry? other)
        {
            if (other is null || Kind != other.Kind)
            {
                return false;
            }

            return (Value, other.Value) switch
            {
                (byte[] x, byte[] y) => x.AsSpan().SequenceEqual(y),
                (string[] x, string[] y) => x.SequenceEqual(y),
                _ => object.Equals(Value, other.Value)
            };
        }

        public override int GetHashCode() => Kind.GetHashCode();
    }
}
