using Microsoft.Win32;
using System;
using System.Diagnostics;
using System.IO;

namespace BetterGenshinImpact.Genshin.Settings;

internal class GenshinRegistry
{
    private const string ChineseRegistryPath = @"SOFTWARE\miHoYo\原神";
    private const string GlobalRegistryPath = @"SOFTWARE\miHoYo\Genshin Impact";

    /// <summary>
    /// The automatic mode first determines the regional server based on the running game process, secondly uses the configured game path, and finally determines whether it exists in the registry.
    /// </summary>
    /// <param name="type"></param>
    /// <param name="gameExecutablePath">Configured Genshin Impact executable file path, used to automatically determine the region and server </param>
    /// <returns></returns>
    public static RegistryKey? GetRegistryKey(GenshinRegistryType type = GenshinRegistryType.Auto, string? gameExecutablePath = null)
    {
        try
        {
            if (type == GenshinRegistryType.Auto)
            {
                type = ResolveRegistryType(gameExecutablePath);
            }

            if (type == GenshinRegistryType.Chinese)
            {
                return Registry.CurrentUser.OpenSubKey(ChineseRegistryPath, false);
            }

            if (type == GenshinRegistryType.Global)
            {
                return Registry.CurrentUser.OpenSubKey(GlobalRegistryPath, false);
            }

            if (type == GenshinRegistryType.Cloud)
            {
                throw new NotImplementedException();
            }
        }
        catch (Exception e)
        {
            Debug.WriteLine(e.ToString());
        }
        return null;
    }

    private static GenshinRegistryType ResolveRegistryType(string? gameExecutablePath)
    {
        bool isChineseRunning = IsProcessRunning("YuanShen");
        bool isGlobalRunning = IsProcessRunning("GenshinImpact");

        if (isChineseRunning != isGlobalRunning)
        {
            return isChineseRunning ? GenshinRegistryType.Chinese : GenshinRegistryType.Global;
        }

        string? executableName = Path.GetFileName(gameExecutablePath);
        if (string.Equals(executableName, "YuanShen.exe", StringComparison.OrdinalIgnoreCase))
        {
            return GenshinRegistryType.Chinese;
        }

        if (string.Equals(executableName, "GenshinImpact.exe", StringComparison.OrdinalIgnoreCase))
        {
            return GenshinRegistryType.Global;
        }

        using RegistryKey? chineseKey = Registry.CurrentUser.OpenSubKey(ChineseRegistryPath, false);
        using RegistryKey? globalKey = Registry.CurrentUser.OpenSubKey(GlobalRegistryPath, false);
        if (chineseKey is null && globalKey is not null)
        {
            return GenshinRegistryType.Global;
        }

        // When both registries exist at the same time or neither exists, the original national server priority fallback behavior will be retained. Users can still specify manually on the key mapping page.
        return GenshinRegistryType.Chinese;
    }

    private static bool IsProcessRunning(string processName)
    {
        Process[] processes = Process.GetProcessesByName(processName);
        try
        {
            return processes.Length > 0;
        }
        finally
        {
            foreach (Process process in processes)
            {
                process.Dispose();
            }
        }
    }
}

public enum GenshinRegistryType
{
    Auto,
    Chinese,
    Global,
    Cloud,
}
