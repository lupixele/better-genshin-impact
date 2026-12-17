using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using BetterGenshinImpact.GameTask.Model.Area;
using Vanara.PInvoke;
using static BetterGenshinImpact.GameTask.Common.TaskControl;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Runtime;

namespace BetterGenshinImpact.GameTask.AutoWood.Utils;

internal sealed class Login3rdParty
{
    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Create third-party channel login assistance
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    public Login3rdParty(GameRuntime runtime)
    {
        _runtime = runtime;
    }

    public enum The3rdPartyType
    {
        None,
        Bilibili,
    }

    public bool IsAvailabled => Type != The3rdPartyType.None;
    public The3rdPartyType Type { get; private set; } = default;
    private (double x1080, double y1080)? lastAgreementClickPos = null;

    public void RefreshAvailabled()
    {
        Type = The3rdPartyType.None;

        try
        {
            if (Process.GetProcessesByName("YuanShen").FirstOrDefault() is Process p)
            {
                uint tid = User32.GetWindowThreadProcessId(p.MainWindowHandle, out uint pid);

                if (tid != 0)
                {
                    using Kernel32.SafeHPROCESS hProcess = Kernel32.OpenProcess(new ACCESS_MASK(Kernel32.ProcessAccess.PROCESS_QUERY_INFORMATION), false, pid);

                    if (!hProcess.IsInvalid)
                    {
                        StringBuilder devicePath = new(260);
                        uint size = (uint)devicePath.Capacity;

                        if (Kernel32.QueryFullProcessImageName(hProcess, 0, devicePath, ref size))
                        {
                            FileInfo fileInfo = new(devicePath.ToString());

                            if (fileInfo.Exists)
                            {
                                string? configIni = Path.Combine(fileInfo.DirectoryName!, "config.ini");
                                string[] lines = File.ReadAllLines(configIni);

                                foreach (string line in lines)
                                {
                                    string kv = line.Trim();
                                    if (kv.StartsWith("channel=") && kv.EndsWith("14"))
                                    {
                                        Type = The3rdPartyType.Bilibili;
                                        break;
                                    }
                                }
                            }
                        }
                        else
                        {
                            Debug.WriteLine($"Error getting process image file name. Error code: {Marshal.GetLastWin32Error()}");
                        }
                    }
                }
            }
        }
        catch
        {
            ///
        }
    }

    public void Login(CancellationToken ct)
    {
        int failCount = default;

        while (!LoginPrivate(ct))
        {
            // It is necessary to support exitable trying.
            // Can exit trying when over than 10s.
            if (++failCount > 20)
            {
                Debug.WriteLine("[AutoWood] Give up to check login button and don't try again.");
                break;
            }

            Debug.WriteLine($"[AutoWood] Fail to check login button {failCount} time(s).");
            _runtime.Sleep(500, ct);
        }

        Debug.WriteLine("[AutoWood] Exit while check login button.");
    }

    private bool LoginPrivate(CancellationToken ct)
    {
        if (Type == The3rdPartyType.Bilibili)
        {
            if (Process.GetProcessesByName("YuanShen").FirstOrDefault() is Process process)
            {
                // B server login
                var (loginWindow, windowType) = GetBiliLoginWindow(process);
                if (loginWindow != IntPtr.Zero)
                {
                    var dpiScale = _runtime.SystemInfo.DpiScale;
                    if (windowType.Contains("protocol"))
                    {
                        _runtime.GameRegion1080PPosClick(960 + 70 * dpiScale, 540 + 75 * dpiScale);

                        // Check if the window still exists
                        var (remainingWindow, remainingType) = GetBiliLoginWindow(process);
                        if (remainingWindow == IntPtr.Zero || !remainingType.Contains("protocol"))
                        {
                            // The protocol window has disappeared, continue to wait for the login window
                            return false;
                        }
                        // The protocol window still exists, keep trying
                        return false;
                    }
                    if (windowType.Contains("Log in"))
                    {
                        Thread.Sleep(2000);
                        _runtime.GameRegion1080PPosClick(960, 540 + 90 * dpiScale);
                        Thread.Sleep(2000);

                        // Check if the window still exists
                        var (remainingWindow, remainingType) = GetBiliLoginWindow(process);
                        if (remainingWindow == IntPtr.Zero)
                        {
                            Debug.WriteLine("[AutoWood] Bilibili login successful");
                            return true; // Login successful
                        }

                        return false; // The login window still exists, keep trying
                    }
                }

                return false; // Login window not found
            }

            return false;
        }
        else
        {
            // Ignore and exit with OK
            return true;
        }
    }

    static (IntPtr windowHandle, string windowType) GetBiliLoginWindow(Process process)
    {
        IntPtr bHWnd = IntPtr.Zero;
        string windowType = "";

        User32.EnumWindows((hWnd, lParam) =>
        {
            try
            {
                // Get window title
                int titleLength = User32.GetWindowTextLength(hWnd);
                if (titleLength > 0)
                {
                    StringBuilder title = new StringBuilder(titleLength + 1);
                    User32.GetWindowText(hWnd, title, title.Capacity);

                    string titleText = title.ToString();

                    // Check whether it is the login window of server B (matching by title)
                    if (titleText.Contains("bilibili", StringComparison.OrdinalIgnoreCase))
                    {
                        // Check if the window owner is the Genshin Impact process
                        var owner = User32.GetWindow(hWnd, User32.GetWindowCmd.GW_OWNER);
                        if (owner != IntPtr.Zero)
                        {
                            User32.GetWindowThreadProcessId(owner, out uint ownerPid);
                            if (ownerPid == process.Id)
                            {
                                // Check if window is visible and enabled
                                bool isVisible = User32.IsWindowVisible(hWnd);
                                bool isEnabled = User32.IsWindowEnabled(hWnd);

                                // Check protocol window
                                if (titleText.Contains("protocol", StringComparison.OrdinalIgnoreCase))
                                {
                                    if (isEnabled)
                                    {
                                        bHWnd = hWnd.DangerousGetHandle();
                                        windowType = "protocol";
                                        return false;
                                    }
                                }

                                // Check login window
                                if (titleText.Contains("Log in", StringComparison.OrdinalIgnoreCase))
                                {
                                    if (isEnabled)
                                    {
                                        bHWnd = hWnd.DangerousGetHandle();
                                        windowType = "Log in";
                                        return false;
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AutoWood] 枚举窗口时出错: {ex.Message}");
            }

            return true;
        }, IntPtr.Zero);

        return (bHWnd, windowType);
    }
}
