using BetterGenshinImpact.View.Windows;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.Runtime.Win32;
using BetterGenshinImpact.GameTask.Runtime.WebPage;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Service.Instance;
using BetterGenshinImpact.Service.Interface;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Vanara.PInvoke;

namespace BetterGenshinImpact.GameTask;

public class SystemControl
{
    private const string ChildSessionGenshinStartArgs =
        "-popupwindow -screen-width 1920 -screen-height 1080";

    private static readonly Regex ChildSessionOverriddenArgumentRegex = new(
        @"(?<!\S)(?:-popupwindow|-screen-(?:width|height)(?:\s*=\s*(?:""[^""]*""|\S+)|\s+(?:""[^""]*""|(?!-)\S+))?)(?=\s|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>
    /// Configure root. SystemControl is a static collection of Win32 functions. No creator can pass parameters, and the static entry is temporarily read (see section 5 of task-context-removal.md)
    /// </summary>
    private static AllConfig Config => ConfigService.Config!;

    /// <summary>
    /// Game process name list: When a bound Win32 game window is passed in, only the process name of the window is returned, otherwise the candidate process name (including the custom exe name in the installation path) is returned.
    /// </summary>
    /// <param name="boundWindow">The bound game window; when there is no running environment (such as window search), null</param> is passed
    public static List<string> GetGenshinGameProcessNameList(IGameWindow? boundWindow)
    {
        if (boundWindow is Win32GameWindow window && boundWindow is not WebPageGameWindow)
        {
            return [window.ProcessName];
        }

        List<string> list = ["YuanShen", "GenshinImpact", "Genshin Impact Cloud Game", "Genshin Impact Cloud"];
        try
        {
            var installPath = Config.GenshinStartConfig.InstallPath;
            if (!string.IsNullOrEmpty(installPath))
            {
                var customName = Path.GetFileNameWithoutExtension(installPath);
                if (!string.IsNullOrEmpty(customName) && !list.Contains(customName))
                {
                    list.Add(customName);
                }
            }
        }
        catch
        {
            /* ignore */
        }

        return list;
    }

    public static nint FindGenshinImpactHandle()
    {
        // There is no running environment when searching for the window. Search by candidate process name.
        var processNames = GetGenshinGameProcessNameList(null);
        return FindHandleByProcessName(processNames.ToArray());
    }

    public static async Task<nint> StartFromLocalAsync(string path)
    {
        if (!File.Exists(path))
        {
            await ThemedMessageBox.ErrorAsync($"The Genshin Impact startup path {path} does not exist, please go to Start - Start Genshin Impact at the same time - Genshin Impact installation path to reconfigure!");
            return IntPtr.Zero;
        }

        var cfg = Config.GenshinStartConfig;
        var workdir = Path.GetDirectoryName(path) ?? "";
        var arg = GetGenshinStartArguments();

        if (cfg.StartGameWithCmd)
        {
            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c start \"\" /d \"{workdir}\" \"{path}\" {arg}",
                UseShellExecute = false,
                CreateNoWindow = true
            };
            Process.Start(psi);
        }
        else
        {
            Process.Start(new ProcessStartInfo(path)
            {
                UseShellExecute = true,
                Arguments = arg,
                WorkingDirectory = workdir
            });
        }

        for (var i = 0; i < 5; i++)
        {
            var handle = FindGenshinImpactHandle();
            if (handle != 0)
            {
                await Task.Delay(2333);
                handle = FindGenshinImpactHandle();
                await Task.Delay(2577);
                return handle;
            }

            await Task.Delay(5577);
        }

        return FindGenshinImpactHandle();
    }

    /// <summary>
    /// The startup parameters actually used to start the game this time (sub-session will force override resolution-related parameters)
    /// </summary>
    public static string GetGenshinStartArguments()
    {
        return BuildGenshinStartArguments(
            Config.GenshinStartConfig.GenshinStartArgs,
            InstanceBootstrap.Current.Context.InstanceType == BetterGiInstanceType.ChildSession);
    }

    internal static string BuildGenshinStartArguments(string? configuredArguments, bool isChildSession)
    {
        var arguments = configuredArguments?.Trim() ?? string.Empty;
        if (!isChildSession)
        {
            return arguments;
        }

        arguments = ChildSessionOverriddenArgumentRegex.Replace(arguments, string.Empty).Trim();
        return string.IsNullOrEmpty(arguments)
            ? ChildSessionGenshinStartArgs
            : $"{arguments} {ChildSessionGenshinStartArgs}";
    }

    
    public static string GetActiveByProcess()
    {
        return GetActiveProcessName() ?? "Unknown";
    }

    /// <summary>
    /// Whether the game is in the foreground, used for gating the keyboard and mouse hook hotkeys.
    /// When there is a running environment, look at its window; when there is no running environment, judge by the process name of the foreground window.
    /// </summary>
    /// <param name="window">The game window of the current running environment, null when the screenshot maker is not started</param>
    public static bool IsGameForeground(IGameWindow? window)
    {
        if (window is not null)
        {
            return window.IsForeground;
        }

        var name = GetActiveProcessName();
        return !string.IsNullOrEmpty(name)
               && GetGenshinGameProcessNameList(null).Any(p => string.Equals(p, name, StringComparison.OrdinalIgnoreCase));
    }

    public static nint GetForegroundWindowHandle()
    {
        return (nint)User32.GetForegroundWindow();
    }

    public static nint FindHandleByProcessName(params string[] names)
    {
        var currentSessionId = Process.GetCurrentProcess().SessionId;
        foreach (var name in names)
        {
            foreach (var p in Process.GetProcessesByName(name))
            {
                try
                {
                    if (p.SessionId == currentSessionId)
                        return p.MainWindowHandle;
                }
                catch (InvalidOperationException)
                {
                    // Process has exited, skipped
                }
                finally
                {
                    p.Dispose();
                }
            }
        }

        return 0;
    }

    public static nint FindHandleByWindowName()
    {
        var handle = (nint)User32.FindWindow("UnityWndClass", "原神");
        if (handle != 0)
        {
            return handle;
        }

        handle = (nint)User32.FindWindow("UnityWndClass", "Genshin Impact");
        if (handle != 0)
        {
            return handle;
        }

        handle = (nint)User32.FindWindow("Qt5152QWindowIcon", "Yun·Yuan Shen");
        if (handle != 0)
        {
            return handle;
        }

        return 0;
    }

    public static string? GetActiveProcessName()
    {
        try
        {
            var hWnd = User32.GetForegroundWindow();
            _ = User32.GetWindowThreadProcessId(hWnd, out var pid);
            var p = Process.GetProcessById((int)pid);
            return p.ProcessName;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Use PROCESS_QUERY_LIMITED_INFORMATION to read the exe full path of the process, and return null if it fails.
    /// </summary>
    public static string? GetProcessImagePath(int pid)
    {
        try
        {
            using var hProcess = Kernel32.OpenProcess(new ACCESS_MASK(Kernel32.ProcessAccess.PROCESS_QUERY_LIMITED_INFORMATION), false, (uint)pid);
            if (hProcess.IsInvalid)
            {
                return null;
            }

            var path = new StringBuilder(1024);
            var size = (uint)path.Capacity;
            return Kernel32.QueryFullProcessImageName(hProcess, 0, path, ref size) ? path.ToString() : null;
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            return null;
        }
    }

    /// <summary>
    /// The full path of the exe of the process to which the window belongs. Returns null on failure.
    /// </summary>
    public static string? GetProcessImagePath(nint hWnd)
    {
        if (hWnd == IntPtr.Zero)
        {
            return null;
        }

        _ = User32.GetWindowThreadProcessId(hWnd, out var pid);
        return pid == 0 ? null : GetProcessImagePath((int)pid);
    }

    public static Process? GetProcessByHandle(nint hWnd)
    {
        try
        {
            _ = User32.GetWindowThreadProcessId(hWnd, out var pid);
            var p = Process.GetProcessById((int)pid);
            return p;
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            return null;
        }
    }

    /// <summary>
    /// Get window position
    /// </summary>
    /// <param name="hWnd"></param>
    /// <returns></returns>
    public static RECT GetWindowRect(nint hWnd)
    {
        // User32.GetWindowRect(hWnd, out var windowRect);
        DwmApi.DwmGetWindowAttribute<RECT>(hWnd, DwmApi.DWMWINDOWATTRIBUTE.DWMWA_EXTENDED_FRAME_BOUNDS, out var windowRect);
        return windowRect;
    }

    /// <summary>
    /// Game resolution acquisition
    /// </summary>
    /// <param name="hWnd"></param>
    /// <returns></returns>
    public static RECT GetGameScreenRect(nint hWnd)
    {
        User32.GetClientRect(hWnd, out var clientRect);
        return clientRect;
    }

    /// <summary>
    /// GetWindowRect or GetGameScreenRect
    /// </summary>
    /// <param name="hWnd"></param>
    /// <returns></returns>
    public static RECT GetCaptureRect(nint hWnd)
    {
        var windowRect = GetWindowRect(hWnd);
        var gameScreenRect = GetGameScreenRect(hWnd);
        var left = windowRect.Left;
        var top = windowRect.Top + windowRect.Height - gameScreenRect.Height;
        var right = left + gameScreenRect.Width;
        var bottom = top + gameScreenRect.Height;
        return new RECT(left, top, right, bottom);
    }

    public static void ActivateWindow(nint hWnd)
    {
        User32.ShowWindow(hWnd, ShowWindowCommand.SW_RESTORE);
        User32.SetForegroundWindow(hWnd);
    }

    public static void RestartApplication(string[] newArgs, bool graceful = false)
    {
        // Get the current program path
        using var currentProcess = Process.GetCurrentProcess();
        string exePath = currentProcess.MainModule!.FileName;

        // Build parameter string
        var restartArgs = new List<string>(newArgs);
        var instanceType = InstanceBootstrap.Current.Context.InstanceType;
        if (instanceType == BetterGiInstanceType.ChildSession)
        {
            restartArgs.Add(CommandLineOptions.InstanceArgument);
            restartArgs.Add("childSession");
        }
        else if (instanceType == BetterGiInstanceType.WebView)
        {
            restartArgs.Add(CommandLineOptions.InstanceArgument);
            restartArgs.Add("webview");
            restartArgs.Add(CommandLineOptions.InstanceNameArgument);
            restartArgs.Add(InstanceBootstrap.Current.Context.InstanceName ?? string.Empty);
        }
        restartArgs.Add(CommandLineOptions.RestartFromProcessIdArgument);
        restartArgs.Add(Environment.ProcessId.ToString());

        // The new process will immediately read config.json and first write the configuration changes that have not yet been placed in the anti-shake window.
        App.GetService<IConfigService>()?.Flush();

        // Start new process
        var startInfo = new ProcessStartInfo
        {
            FileName = exePath,
            WorkingDirectory = AppContext.BaseDirectory,
            UseShellExecute = false
        };
        foreach (var argument in restartArgs)
        {
            startInfo.ArgumentList.Add(argument);
        }
        using var restartedProcess = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Unable to start the program after restarting.");

        // Close current program
        if (graceful)
            System.Windows.Application.Current.Dispatcher.BeginInvoke(new Action(() => System.Windows.Application.Current.Shutdown()));
        else
            Environment.Exit(0);
    }
    public static void FocusWindow(nint hWnd)
    {
        if (User32.IsWindow(hWnd))
        {
            _ = User32.SendMessage(hWnd, User32.WindowMessage.WM_SYSCOMMAND, User32.SysCommand.SC_RESTORE, 0);
            _ = User32.SetForegroundWindow(hWnd);

            while (User32.IsIconic(hWnd))
            {
                continue;
            }

            _ = User32.BringWindowToTop(hWnd);
            _ = User32.SetActiveWindow(hWnd);
        }
    }
    public static void MinimizeAndActivateWindow(nint hWnd)
    {
        HWND hShell = User32.FindWindow("Shell_TrayWnd", null);
        User32.SendMessage(hShell, 0x0111, (IntPtr)419, IntPtr.Zero);
        Thread.Sleep(500);
        FocusWindow(hWnd);
    }
    public static void RestoreWindow(nint hWnd)
    {
        if (User32.IsWindow(hWnd))
        {
            _ = User32.SendMessage(hWnd, User32.WindowMessage.WM_SYSCOMMAND, User32.SysCommand.SC_RESTORE, 0);
            _ = User32.SetForegroundWindow(hWnd);

            if (User32.IsIconic(hWnd))
            {
                _ = User32.ShowWindow(hWnd, ShowWindowCommand.SW_RESTORE);
            }

            _ = User32.BringWindowToTop(hWnd);
            _ = User32.SetActiveWindow(hWnd);
        }
    }

    public static bool IsFullScreenMode(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero)
        {
            return false;
        }

        var exStyle = User32.GetWindowLong(hWnd, User32.WindowLongFlags.GWL_EXSTYLE);

        return (exStyle & (int)User32.WindowStylesEx.WS_EX_TOPMOST) != 0;
    }

    // private static void StartFromLauncher(string path)
    // {
    //     // Start via launcher
    //     var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    //     Thread.Sleep(1000);
    //     // Get launcher window handle
    //     var hWnd = FindHandleByProcessName("launcher");
    //     var rect = GetWindowRect(hWnd);
    //     var dpiScale = Helpers.DpiHelper.ScaleY;
    //     // For launcher, the position of the launch button is fixed, in the lower right corner of the launcher window
    //     Thread.Sleep(1000);
    //     Simulation.MouseEvent.Click((int)((float)rect.right * dpiScale) - (rect.Width / 5), (int)((float)rect.bottom * dpiScale) - (rect.Height / 8));
    // }
    //
    // private static void StartCloudYaunShen(string path)
    // {
    //     // Start via launcher
    //     var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    //     Thread.Sleep(10000);
    //     // Get launcher window handle
    //     var hWnd = FindHandleByProcessName("Genshin Impact Cloud Game");
    //     var rect = GetWindowRect(hWnd);
    //     var dpiScale = Helpers.DpiHelper.ScaleY;
    //     // For launcher, the position of the launch button is fixed, in the lower right corner of the launcher window
    //     Simulation.MouseEvent.Click(rect.right - (rect.Width / 6), rect.bottom - (rect.Height / 13 * 3));
    //     // TODO: There is a 15s countdown after clicking. It seems that there is no problem if you don’t process it. Just sleep for 20s.
    //     Thread.Sleep(20000);
    // }
    /// <summary>
    /// Close the game in the current running environment. Retained as a static entry: OneDragonFlowViewModel will also be directly new and cannot be constructed and injected.
    /// </summary>
    public static void CloseGame()
    {
        var service = App.GetService<GameRuntimeService>();
        if (service != null)
        {
            service.CloseGame();
        }
        else
        {
            CloseGameProcesses(null);
        }
    }

    /// <summary>
    /// End the Genshin Impact process in the same Windows Session, called by Win32RuntimeProvider
    /// </summary>
    /// <param name="boundWindow">Currently bound game window: If there is a value, only the process name of the window will be terminated, otherwise the candidate process name </param>
    public static void CloseGameProcesses(IGameWindow? boundWindow)
    {
        try
        {
            var currentSessionId = Process.GetCurrentProcess().SessionId;
            var processNames = GetGenshinGameProcessNameList(boundWindow);
            var processes = new List<Process>();
            foreach (var name in processNames)
            {
                foreach (var p in Process.GetProcessesByName(name))
                {
                    try
                    {
                        if (p.SessionId == currentSessionId)
                            processes.Add(p);
                        else
                            p.Dispose();
                    }
                    catch (InvalidOperationException)
                    {
                        p.Dispose();
                    }
                }
            }
            var targets = processes.GroupBy(p => p.Id).Select(g => g.First()).ToArray();

            if (targets.Length > 0)
            {
                foreach (var process in targets)
                {
                    try
                    {
                        // Try to shut down the process gracefully
                        process.CloseMainWindow();
                        
                        // Give the process some time to respond to the shutdown request
                        if (!process.WaitForExit(5000))
                        {
                            // If the process does not close within 5 seconds, force terminate it
                            process.Kill();
                        }
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"Error closing game process: {ex.Message}");
                    }
                    finally
                    {
                        process.Dispose();
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"CloseGame method execution error: {ex.Message}");
        }
    }

    public static void Shutdown()
    {
        try
        {
            // Safely shut down the system using Windows API
            // The standard Windows shutdown command is used here and requires appropriate permissions
            Process.Start("shutdown", "/s /t 60 /c \"系统将在60秒后关闭，请保存您的工作。\"");
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Shutdown method execution error: {ex.Message}");
        }
    }
}
