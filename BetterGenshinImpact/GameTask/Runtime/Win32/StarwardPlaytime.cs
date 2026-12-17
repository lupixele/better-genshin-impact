using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.Common;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Vanara.PInvoke;

namespace BetterGenshinImpact.GameTask.Runtime.Win32;

/// <summary>
/// Notify Starward to record game time (Home page "Use Starward to record game time").
/// <para>
/// What is recorded is the duration of the game process, regardless of the trigger: it is called after binding the game window, and the same game process is only notified once.
/// When calling with pid, Starward records directly by process and no longer polls by process name.
/// See https://github.com/Scighost/Starward/blob/main/docs/UrlProtocol.md for protocol description
/// </para>
/// </summary>
internal static partial class StarwardPlaytime
{
    /// <summary>
    /// The last notified game process ID. The notification will not be repeated when the task ends or the screenshot is restarted; if the process ID changes after the game is restarted, it will be notified again.
    /// </summary>
    private static int _notifiedProcessId;

    /// <summary>
    /// Called after Win32RuntimeProvider.AttachTo has assembled the running environment (UI thread). The operation of starting Starward is executed in the thread pool.
    /// </summary>
    public static void TryRecord(IGameWindow window, GenshinStartConfig config)
    {
        if (!config.RecordGameTimeEnabled || !IsProtocolRegistered())
        {
            return;
        }

        var pid = window.ProcessId;
        if (Interlocked.Exchange(ref _notifiedProcessId, pid) == pid)
        {
            return;
        }

        var installPath = config.InstallPath;
        _ = Task.Run(() => Record(pid, installPath));
    }

    private static void Record(int pid, string? installPath)
    {
        try
        {
            var exePath = SystemControl.GetProcessImagePath(pid);
            if (string.IsNullOrEmpty(exePath))
            {
                exePath = installPath;
            }

            var gameBiz = ResolveGameBiz(exePath);
            if (string.IsNullOrEmpty(gameBiz))
            {
                TaskControl.Logger.LogDebug("[Starward] 无法识别游戏区服，不记录游戏时长：{Path}", exePath);
                return;
            }

            Process.Start(new ProcessStartInfo($"starward://playtime/{gameBiz}?pid={pid}") { UseShellExecute = true });
            TaskControl.Logger.LogDebug("[Starward] 已通知记录游戏时长：{Biz}，进程 {Pid}", gameBiz, pid);
        }
        catch (Exception e)
        {
            TaskControl.Logger.LogDebug(e, "[Starward] 通知记录游戏时长失败");
        }
    }

    /// <summary>
    /// GenshinImpact.exe is the international server; YuanShen.exe reads the channel of config.ini in the same directory (1 official server, 14 B server),
    /// Still can't tell when reading the registry. Other exes (such as Yuanyuanshen) do not record
    /// </summary>
    private static string? ResolveGameBiz(string? exePath)
    {
        var fileName = Path.GetFileName(exePath);
        if (string.Equals(fileName, "GenshinImpact.exe", StringComparison.OrdinalIgnoreCase))
        {
            return "hk4e_global";
        }

        if (!string.Equals(fileName, "YuanShen.exe", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var channel = ReadChannel(Path.Combine(Path.GetDirectoryName(exePath)!, "config.ini"));
        return channel switch
        {
            "1" => "hk4e_cn",
            "14" => "hk4e_bilibili",
            // Genshin Impact installed with Starward does not write to the registry, so the priority of the registry is lower than config.ini
            _ => GetGameBizFromRegistry()
        };
    }

    private static string? ReadChannel(string iniPath)
    {
        try
        {
            if (!File.Exists(iniPath))
            {
                return null;
            }

            var match = ChannelRegex().Match(File.ReadAllText(iniPath));
            return match.Success ? match.Groups[1].Value : null;
        }
        catch (Exception e)
        {
            TaskControl.Logger.LogDebug(e, "[Starward] 读取 config.ini 失败");
            return null;
        }
    }

    /// <summary>
    /// channel=xx in [General] section
    /// </summary>
    [GeneratedRegex(@"^\s*\[General\]\s*$(?:(?!\[).|\r?\n)*^\s*channel=(\S+)", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex ChannelRegex();

    private static string? GetGameBizFromRegistry()
    {
        try
        {
            if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\miHoYo\HYP\1_1\hk4e_cn", "GameInstallPath", null) is string cn
                && !string.IsNullOrEmpty(cn))
            {
                return "hk4e_cn";
            }

            if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\miHoYo\HYP\standalone\14_0\hk4e_cn\umfgRO5gh5\hk4e_cn", "GameInstallPath", null) is string bilibili
                && !string.IsNullOrEmpty(bilibili))
            {
                return "hk4e_bilibili";
            }
        }
        catch (Exception e)
        {
            TaskControl.Logger.LogDebug(e, "[Starward] 从注册表读取游戏区服失败");
        }

        return null;
    }

    /// <summary>
    /// When HKEY_CLASSES_ROOT\starward exists and URL Protocol is an empty string (standard configuration), the protocol is considered registered
    /// </summary>
    private static bool IsProtocolRegistered()
    {
        try
        {
            using var key = Registry.ClassesRoot.OpenSubKey("starward");
            return key?.GetValue("URL Protocol") is string urlProtocol && urlProtocol.Length == 0;
        }
        catch (Exception e)
        {
            TaskControl.Logger.LogDebug(e, "[Starward] 检查协议注册失败");
            return false;
        }
    }
}
