using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using Microsoft.Extensions.Logging;
using System.IO;
using System.Linq;
using System.Threading;
using System.Text;
using Vanara.PInvoke;

namespace BetterGenshinImpact.GameTask.GameLoading;

public class GameLoadingTrigger : ITaskTrigger
{
    public string Name => "Automatically open the door";

    /// <summary>
    /// Auto-entering the game is turned on, and the screenshot session has not been completed yet (it enters the main interface or stops after more than 5 minutes)
    /// </summary>
    public bool IsEnabledByConfig => _config.AutoEnterGameEnabled && !_finished;

    public int Priority => 999;

    public bool IsExclusive => false;

    public bool IsBiliJudged = false;
    public bool IsBili = false;

    public bool IsBackgroundRunning => true;

    /// <summary>
    /// The running environment bound to this screenshot session, click and DPI only use it
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Startup configuration, taken from the configuration root passed in by the creator
    /// </summary>
    private readonly GenshinStartConfig _config;
    private static ILogger<GameLoadingTrigger> _logger = App.GetLogger<GameLoadingTrigger>();


    // private int _enterGameClickCount = 0;
    // private int _welkinMoonClickCount = 0;
    // private int _noneClickCount, _wmNoneClickCount;

    private DateTime _prevExecuteTime = DateTime.MinValue;

    /// <summary>
    /// The instance is created when the screenshotter is launched, and the 5-minute timer starts here
    /// </summary>
    private readonly DateTime _triggerStartTime = DateTime.Now;

    /// <summary>
    /// The game has been entered or timed out. This screenshot session will no longer run.
    /// </summary>
    private volatile bool _finished;

    private bool biliLoginClicked = false;
    private (double x1080, double y1080)? lastAgreementClickPos = null;
    private DateTime _prevAgePromptOcrTime = DateTime.MinValue;
    private bool _agePromptTextMatched = false;
    private List<Region> _latestLoadingOcrRegions = [];

    /// <summary>
    /// Create an automatic door opening trigger
    /// </summary>
    /// <param name="runtime">The running environment bound to this screenshot session</param>
    /// <param name="config">Configure root </param>
    public GameLoadingTrigger(GameRuntime runtime, AllConfig config)
    {
        _runtime = runtime;
        _config = config.GenshinStartConfig;
    }

    public void OnCapture(CaptureContent content)
    {
        // 2s once
        if ((DateTime.Now - _prevExecuteTime).TotalMilliseconds <= 2000)
        {
            return;
        }

        _prevExecuteTime = DateTime.Now;
        // Automatically stops after 5 minutes
        if ((DateTime.Now - _triggerStartTime).TotalMinutes >= 5)
        {
            _finished = true;
            return;
        }
        
        // Successfully entered the game judgment    
        if (Bv.IsInGameReadyUi(content.CaptureRectArea))
        {
            // _logger.LogInformation("Currently in the main game interface");
            _finished = true;
            return;
        }

        if ((DateTime.Now - _prevAgePromptOcrTime).TotalMilliseconds >= 1000)
        {
            _prevAgePromptOcrTime = DateTime.Now;
            _latestLoadingOcrRegions = content.CaptureRectArea.FindMulti(RecognitionObject.OcrThis);
            if (_latestLoadingOcrRegions.Any(region =>
                    region.Text.Contains("Appropriate age") || region.Text.Contains("guardianship")))
            {
                // Age-appropriate reminder window automatically closes
                var agePopup = content.CaptureRectArea.Find(ElementRecognition.Get("BtnWhiteConfirm", content.CaptureRectArea));
                if (!agePopup.IsEmpty())
                {
                    agePopup.Click();
                    _logger.LogInformation("Age-appropriate prompt is detected and automatically clicks to confirm");
                }
            }
        }
        


        // B server judgment
        if (!IsBiliJudged)
        {
            try
            {
                var exePath = _config.InstallPath;
                if (!string.IsNullOrEmpty(exePath))
                {
                    var configIni = Path.Combine(Path.GetDirectoryName(exePath)!, "config.ini");
                    if (File.Exists(configIni))
                    {
                        var lines = File.ReadAllLines(configIni);
                        foreach (var line in lines)
                        {
                            var kv = line.Trim();
                            if (kv.StartsWith("channel=") && kv.EndsWith("14"))
                            {
                                IsBili = true;
                                break;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                TaskControl.Logger.LogWarning("Server B determines abnormality:" + ex.Message);
            }
            IsBiliJudged = true;
        }

        // Official server process: First identify and click the last "Enter Game" pop-up button of the top number or changed number.
        if (!IsBili)
        {
            var extraEnterGameBtn = content.CaptureRectArea.Find(RecognitionAssets.Get("GameLoading", "ChooseEnterGame", content.CaptureRectArea));
            if (!extraEnterGameBtn.IsEmpty())
            {
                extraEnterGameBtn.Click();
                return;
            }
        }

        // Click the enter game button
        var ra = content.CaptureRectArea.Find(RecognitionAssets.Get("GameLoading", "EnterGame", content.CaptureRectArea));

        if (!ra.IsEmpty())
        {
            InputHub.Background.Mouse.LeftButtonClick();
            biliLoginClicked = true;
            return;
        }

        // Only when the "Enter Game" button does not appear, the server B login process will be performed.
        if (IsBili && !biliLoginClicked)
        {
            // Server B process: Processing the login window
            var process = Process.GetProcessesByName("YuanShen").FirstOrDefault();
            var (loginWindow, windowType) = GetBiliLoginWindow(process);

            if (process != null && loginWindow != IntPtr.Zero)
            {
                var dpiScale = _runtime.SystemInfo.DpiScale;
                if (windowType.Contains("protocol"))
                {
                    _runtime.GameRegion1080PPosClick(960 + 70 * dpiScale, 540 + 75 * dpiScale);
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
                        _logger.LogInformation("Server B login completed, ready to enter the game");
                        // Add a delay to ensure the window disappears completely
                        Thread.Sleep(2000);
                        // Tap the screen to try to regain focus
                        InputHub.Background.Mouse.LeftButtonClick();
                        biliLoginClicked = true;
                    }
                }
            }
        }

        if (Bv.IsInBlessingOfTheWelkinMoon(content.CaptureRectArea))
        {
            _runtime.GameRegion1080PPosMove(100, 100);
            InputHub.Background.Mouse.LeftButtonClick();
            Debug.WriteLine("[GameLoading] Click blessing of the welkin moon");
            // TaskControl.Logger.LogInformation("Automatically click on the monthly card");
            return;
        }

        // rough stone
        var ysRa = content.CaptureRectArea.Find(ElementRecognition.Get("Primogem", content.CaptureRectArea));
        if (!ysRa.IsEmpty())
        {
            _runtime.GameRegion1080PPosMove(100, 100);
            InputHub.Background.Mouse.LeftButtonClick();
            Debug.WriteLine("[GameLoading] 跳过原石");
            return;
        }
    }

    // Server B login window detection
    private static (IntPtr windowHandle, string windowType) GetBiliLoginWindow(Process process)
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
                _logger.LogDebug($"Error enumerating windows: {ex.Message}");
            }

            return true;
        }, IntPtr.Zero);

        return (bHWnd, windowType);
    }
};
