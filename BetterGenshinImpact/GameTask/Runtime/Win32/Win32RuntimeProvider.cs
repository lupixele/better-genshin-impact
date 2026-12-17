using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Input.Backends.Win32;
using BetterGenshinImpact.Core.Mask;
using BetterGenshinImpact.GameTask.Model;
using BetterGenshinImpact.Service.Interface;
using BetterGenshinImpact.View.Windows;
using Fischless.GameCapture;
using Microsoft.Extensions.Logging;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BetterGenshinImpact.GameTask.Runtime.Win32;

/// <summary>
/// Running environment of native Win32 game window: local Genshin Impact, Windows Cloud Genshin Impact
/// </summary>
public sealed class Win32RuntimeProvider(
    IConfigService configService,
    IMaskWindowDrawingBoard maskWindowDrawingBoard,
    IMaskWindowMapState maskWindowMapState,
    ILogger<Win32RuntimeProvider> logger)
    : IGameRuntimeProvider
{
    public GameRuntimeKind Kind => GameRuntimeKind.Win32Window;

    /// <summary>
    /// If the game window is found, it will be attached; if it cannot be found, if the associated startup is enabled, the game will be started and then attached, otherwise it will prompt and return null.
    /// </summary>
    public async Task<GameRuntime?> AcquireAsync(CancellationToken ct)
    {
        var config = configService.Get();
        DisableGenshinHdrIfNeeded(config);

        var hWnd = SystemControl.FindGenshinImpactHandle();
        if (hWnd == IntPtr.Zero)
        {
            var startConfig = config.GenshinStartConfig;
            if (startConfig.LinkedStartEnabled)
            {
                if (string.IsNullOrEmpty(startConfig.InstallPath))
                {
                    await ThemedMessageBox.ErrorAsync("The installation path of Genshin Impact was not found.");
                    return null;
                }

                // Both settings are only read when the game starts and must be changed before starting.
                WindowedOptimizationRegistryHelper.DisableIfEnabled(config, logger, startConfig.InstallPath);
                var autoHdrDisabled = DisableWindowsAutoHdrIfNeeded(config);
                // When the startup parameter specifies the resolution, the game will rewrite its own registry, back it up before startup, and write it back after the window appears.
                var displayRegistryGuard = startConfig.RestoreDisplaySettingsAfterLaunch
                    ? GenshinDisplayRegistryGuard.TryBackup(startConfig.InstallPath, SystemControl.GetGenshinStartArguments(), logger)
                    : null;
                hWnd = await SystemControl.StartFromLocalAsync(startConfig.InstallPath);
                if (autoHdrDisabled)
                {
                    RestoreWindowsAutoHdrAfterGameExit(hWnd);
                }

                displayRegistryGuard?.RestoreAfterLaunch(hWnd);

                if (hWnd == IntPtr.Zero)
                {
                    // The startup failure prompt has been given by StartFromLocalAsync
                    return null;
                }
            }

            if (hWnd == IntPtr.Zero)
            {
                await ThemedMessageBox.ErrorAsync("Genshin Impact window not found, please start Genshin Impact first!");
                return null;
            }
        }

        ct.ThrowIfCancellationRequested();
        return AttachTo(hWnd);
    }

    /// <summary>
    /// Attached to the specified game window, manual window selection also goes here. Called on the UI thread
    /// </summary>
    public GameRuntime AttachTo(nint hWnd)
    {
        // Activate the window to ensure that window information can be obtained normally later
        SystemControl.ActivateWindow(hWnd);

        var window = new Win32GameWindow(hWnd);
        IGameCapture? capture = null;
        try
        {
            if (window.IsMinimized)
            {
                throw new ArgumentException("Game window cannot be minimized");
            }

            // Build SystemInfo by screen area first: Fails before starting screenshotter when resolution is not compliant
            var systemInfo = new SystemInfo(window.Viewport, maskWindowDrawingBoard);

            var config = configService.Get();
            DisableWindowedOptimizationForRunningGame(config, hWnd);
            capture = GameCaptureFactory.Create(GetCaptureMode(config));
            capture.Start(hWnd, GameCaptureSettings.From(config));
            var runtime = new GameRuntime(Kind, window, capture, new Win32InputBackend(hWnd), systemInfo,
                maskWindowDrawingBoard, maskWindowMapState);

            // Automatic search, associated startup, and manual window selection all pass here; the same game process is only notified once
            StarwardPlaytime.TryRecord(window, config.GenshinStartConfig);
            return runtime;
        }
        catch
        {
            capture?.Dispose();
            window.Dispose();
            throw;
        }
    }

    /// <summary>
    /// End the game process: When it is bound, only the process name to which the bound window belongs will be ended.
    /// </summary>
    public void CloseGame(GameRuntime? current) => SystemControl.CloseGameProcesses(current?.Window);

    private static CaptureModes GetCaptureMode(AllConfig config)
    {
        try
        {
            return config.CaptureMode.ToCaptureMode();
        }
        catch (Exception)
        {
            config.CaptureMode = CaptureModes.BitBlt.ToString();
            return CaptureModes.BitBlt;
        }
    }

    /// <summary>
    /// The game has been modified to window optimization while running, which will only take effect on the next startup; this time, if the change is made to the running exe, a restart will be prompted.
    /// </summary>
    private void DisableWindowedOptimizationForRunningGame(AllConfig config, nint hWnd)
    {
        if (!WindowedOptimizationRegistryHelper.IsEnabled(config))
        {
            return;
        }

        var runningExePath = SystemControl.GetProcessImagePath(hWnd);
        var changed = WindowedOptimizationRegistryHelper.DisableIfEnabled(config, logger, runningExePath, config.GenshinStartConfig.InstallPath);
        if (runningExePath != null && changed.Contains(runningExePath, StringComparer.OrdinalIgnoreCase))
        {
            logger.LogWarning("The Windows windowing optimization of Genshin Impact has been turned off. The current BitBlt screenshot may be abnormal. Please restart the game to take effect.");
        }
    }

    private void DisableGenshinHdrIfNeeded(AllConfig config)
    {
        if (!config.GenshinStartConfig.AutoDisableGenshinHdrEnabled)
        {
            return;
        }

        if (!GenshinHdrRegistryHelper.TryDisableHdr(out _))
        {
            return;
        }

        // This line of log may not be visible
        logger.LogWarning("It was detected that Genshin Impact HDR was on and turned off automatically. If the game is already running, please restart the game to take effect.");
    }

    /// <summary>
    /// Temporarily turn off Windows' "Auto HDR" for game exes before launching the game by BetterGI.
    /// When in-game HDR is turned off, the system's automatic HDR will still convert the picture to HDR, resulting in screenshots being color cast and recognition failure.
    /// </summary>
    private bool DisableWindowsAutoHdrIfNeeded(AllConfig config)
    {
        if (!config.GenshinStartConfig.AutoDisableGenshinHdrEnabled)
        {
            return false;
        }

        try
        {
            if (!WindowsAutoHdrRegistryHelper.TryDisableForLaunch(config.GenshinStartConfig.InstallPath, out var message))
            {
                return false;
            }

            logger.LogInformation("Temporarily turn off Windows automatic HDR ({Message}) before starting the game, and restore it after the game exits", message);
            return true;
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "Turning off Windows Auto HDR fails");
            return false;
        }
    }

    /// <summary>
    /// The system only reads the automatic HDR settings when the game starts, and writes them back to the original values ​​after the game process exits.
    /// It is written back directly when the game window is not found; BetterGI is written back by App.OnExit before the game exits.
    /// </summary>
    private void RestoreWindowsAutoHdrAfterGameExit(nint hWnd)
    {
        var process = hWnd == IntPtr.Zero ? null : SystemControl.GetProcessByHandle(hWnd);
        if (process == null)
        {
            WindowsAutoHdrRegistryHelper.Restore();
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                using (process)
                {
                    await process.WaitForExitAsync();
                }
            }
            catch (Exception e)
            {
                logger.LogDebug(e, "Waiting for the game process to exit failed");
            }

            if (WindowsAutoHdrRegistryHelper.Restore())
            {
                logger.LogInformation("Game exited, Windows automatic HDR settings restored");
            }
        });
    }
}
