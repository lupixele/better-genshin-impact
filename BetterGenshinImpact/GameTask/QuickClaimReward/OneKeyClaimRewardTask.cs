using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Model;
using BetterGenshinImpact.Service;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Vanara.PInvoke;

namespace BetterGenshinImpact.GameTask.QuickClaimReward;

public class OneKeyClaimRewardTask : Singleton<OneKeyClaimRewardTask>
{
    public const string ClickOnceMode = "Click once";
    public const string HoldMode = "Press and hold";

    private const int MaxClickCountPerRun = 30;
    private const int ScrollChunkSize = 10;
    private const int MaxBlankContinueChecks = 3;
    private const int ScrollRenderDelayMilliseconds = 120;
    private static readonly ILogger<OneKeyClaimRewardTask> Logger = App.GetLogger<OneKeyClaimRewardTask>();

    /// <summary>
    /// Configure root. Singletons without a creator can pass parameters and temporarily read the configuration root (see section 5 of task-context-removal.md)
    /// </summary>
    private static AllConfig Config => ConfigService.Config!;

    private readonly object _taskLock = new();
    private CancellationTokenSource? _cts;
    private Task? _claimTask;
    private volatile bool _isKeyDown;
    private DateTime _lastNoRewardLogTime = DateTime.MinValue;

    /// <summary>
    /// Hotkey pressed: start receiving according to the configured mode. Whether the running environment exists is determined by the hotkey caller
    /// </summary>
    /// <param name="runtime">The running environment when the hot key is triggered. The screenshots collected this time only use it. When the running environment stops, the collection ends</param>
    public void KeyDown(GameRuntime runtime)
    {
        if (_isKeyDown)
        {
            return;
        }

        _isKeyDown = true;
        if (!CanRun(runtime))
        {
            return;
        }

        if (IsHoldMode())
        {
            StartHoldTask(runtime);
        }
        else
        {
            StartClickOnceTask(runtime);
        }
    }

    public void KeyUp()
    {
        _isKeyDown = false;
        if (IsHoldMode())
        {
            _cts?.Cancel();
        }
    }

    /// <summary>
    /// Whether the game is operational
    /// </summary>
    /// <param name="runtime">Running environment when hot key is triggered</param>
    private static bool CanRun(GameRuntime runtime)
    {
        return runtime.IsOperable();
    }

    /// <summary>
    /// Click mode: get the current page. Cancel the linkage between the token and the stop signal of the running environment
    /// </summary>
    /// <param name="runtime">The operating environment used for this collection</param>
    private void StartClickOnceTask(GameRuntime runtime)
    {
        lock (_taskLock)
        {
            if (_claimTask is { IsCompleted: false })
            {
                return;
            }

            _cts?.Dispose();
            _cts = CancellationTokenSource.CreateLinkedTokenSource(runtime.Stopping);
            var ct = _cts.Token;
            _claimTask = Task.Run(() => ClaimCurrentPageAsync(runtime, ct));
        }
    }

    /// <summary>
    /// Hold mode: Continue collecting until the hotkey is released. Cancel the linkage between the token and the stop signal of the running environment
    /// </summary>
    /// <param name="runtime">The operating environment used for this collection</param>
    private void StartHoldTask(GameRuntime runtime)
    {
        lock (_taskLock)
        {
            if (_claimTask is { IsCompleted: false })
            {
                return;
            }

            _cts?.Dispose();
            _cts = CancellationTokenSource.CreateLinkedTokenSource(runtime.Stopping);
            var ct = _cts.Token;
            _claimTask = Task.Run(() => ClaimWhileHoldingAsync(runtime, ct));
        }
    }

    private async Task ClaimCurrentPageAsync(GameRuntime runtime, CancellationToken ct)
    {
        try
        {
            var clickCount = 0;
            while (!ct.IsCancellationRequested && clickCount < MaxClickCountPerRun)
            {
                if (!await TryClaimOneRewardAsync(runtime, ct))
                {
                    break;
                }

                clickCount++;
                await Delay(180, ct);
            }

            if (clickCount == 0)
            {
                Logger.LogInformation("Receive rewards with one click: No claim icon found");
            }
            else
            {
                Logger.LogInformation("Receive rewards with one click: {Count} claim icons have been clicked this time", clickCount);
            }

            if (clickCount >= MaxClickCountPerRun)
            {
                Logger.LogWarning("Receive rewards with one click: The single click limit of {Count} has been reached. Please check whether there is still an icon available for claiming on the current interface.", MaxClickCountPerRun);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            Logger.LogWarning(e, "One-click reward execution exception: {Message}", e.Message);
        }
    }

    private async Task ClaimWhileHoldingAsync(GameRuntime runtime, CancellationToken ct)
    {
        Logger.LogInformation("Receive rewards with one click: Start receiving continuously");
        try
        {
            while (!ct.IsCancellationRequested)
            {
                if (await TryClaimOneRewardAsync(runtime, ct))
                {
                    await Delay(180, ct);
                    continue;
                }

                if (CanScrollDown())
                {
                    LogNoReward("Receive rewards with one click: No claim icon found, scroll down");
                    ScrollDown(ct);
                    await Delay(ScrollRenderDelayMilliseconds, ct);
                }
                else
                {
                    LogNoReward("Receive rewards with one click: No claim icon found");
                    await Delay(260, ct);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            Logger.LogWarning(e, "Continuous execution exception for one-click reward collection: {Message}", e.Message);
        }
        finally
        {
            Logger.LogInformation("Receive rewards with one click: Continuous collection has been stopped");
        }
    }

    private async Task<bool> TryClaimOneRewardAsync(GameRuntime runtime, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        using var capture = runtime.CaptureToRectArea();
        var candidate = FindRewardCandidates(capture).FirstOrDefault();
        if (candidate == null)
        {
            return false;
        }

        candidate.Region.Click();
        Logger.LogInformation("Receive rewards with one click: Click the {IconName} icon", candidate.Name);
        await PressEscIfBlankContinueShownAsync(runtime, ct);
        return true;
    }

    private static List<RewardCandidate> FindRewardCandidates(ImageRegion capture)
    {
        var candidates = new List<RewardCandidate>();

        candidates.AddRange(capture.FindMulti(RecognitionAssets.Get("QuickClaimReward", "ClaimText", capture))
            .Select(region => new RewardCandidate(region, "receive")));
        candidates.AddRange(capture.FindMulti(RecognitionAssets.Get("QuickClaimReward", "ClaimGift", capture))
            .Select(region => new RewardCandidate(region, "Gift collection")));

        return [.. candidates.OrderBy(candidate => candidate.Region.Top).ThenBy(candidate => candidate.Region.Left)];
    }

    private static async Task PressEscIfBlankContinueShownAsync(GameRuntime runtime, CancellationToken ct)
    {
        for (var i = 0; i < MaxBlankContinueChecks; i++)
        {
            await Delay(160, ct);

            using var capture = runtime.CaptureToRectArea();
            using var continueTip = capture.Find(RecognitionAssets.Get("QuickClaimReward", "ClickBlankContinue", capture));
            if (continueTip.IsEmpty())
            {
                continue;
            }

            InputHub.Foreground.Keyboard.KeyPress(User32.VK.VK_ESCAPE);
            Logger.LogInformation("Receive rewards with one click: 'Click on the blank area to continue' is detected and ESC has been pressed");
            await Delay(220, ct);
            return;
        }
    }

    private void LogNoReward(string message)
    {
        if ((DateTime.Now - _lastNoRewardLogTime).TotalSeconds < 2)
        {
            return;
        }

        _lastNoRewardLogTime = DateTime.Now;
        Logger.LogInformation(message);
    }

    private static bool IsHoldMode()
    {
        return Config.MacroConfig.OneKeyClaimRewardHotkeyMode == HoldMode;
    }

    private static bool CanScrollDown()
    {
        var config = Config.MacroConfig;
        return config.OneKeyClaimRewardHotkeyMode == HoldMode && config.OneKeyClaimRewardScrollDownEnabled;
    }

    private static void ScrollDown(CancellationToken ct)
    {
        var amount = Math.Max(1, Math.Abs(Config.MacroConfig.OneKeyClaimRewardScrollDownAmount));
        while (amount > 0)
        {
            ct.ThrowIfCancellationRequested();
            var scrollAmount = Math.Min(amount, ScrollChunkSize);
            InputHub.Foreground.Mouse.VerticalScroll(-scrollAmount);
            amount -= scrollAmount;
        }
    }

    private static async Task Delay(int millisecondsDelay, CancellationToken ct)
    {
        if (millisecondsDelay <= 0)
        {
            return;
        }

        await Task.Delay(millisecondsDelay, ct);
    }

    private sealed record RewardCandidate(Region Region, string Name);
}
