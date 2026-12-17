using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.AutoPathing;
using BetterGenshinImpact.GameTask.AutoPathing.Model;
using BetterGenshinImpact.GameTask.AutoSkip;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using Microsoft.Extensions.Logging;
using System;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception;
using BetterGenshinImpact.GameTask.AutoPick.Assets;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;
using Vanara.PInvoke;
using static BetterGenshinImpact.GameTask.Common.TaskControl;
using BetterGenshinImpact.GameTask.I18n;
using BetterGenshinImpact.Helpers;
using System.Globalization;

namespace BetterGenshinImpact.GameTask.Common.Job;

public class GoToAdventurersGuildTask
{
    public string Name => "Go to the Adventurers Association to receive rewards";

    private readonly int _retryTimes = 1;

    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Configure root
    /// </summary>
    private readonly AllConfig _config;

    /// <summary>
    /// Continue the conversation and select the option subtask
    /// </summary>
    private readonly ChooseTalkOptionTask _chooseTalkOptionTask;

    private readonly string dailyLocalizedString;
    private readonly string catherineLocalizedString;
    private readonly string expeditionLocalizedString;

    /// <summary>
    /// Create a mission to collect rewards from the Adventurers Association
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    /// <param name="config">Configure root </param>
    public GoToAdventurersGuildTask(GameRuntime runtime, AllConfig config)
    {
        _runtime = runtime;
        _config = config;
        _chooseTalkOptionTask = new ChooseTalkOptionTask(runtime);
        var gameLanguage = config.OtherConfig.GameCultureInfoName;
        this.dailyLocalizedString = GameTextService.Instance.Get(GameTextKeys.Guild.Daily, gameLanguage);
        this.catherineLocalizedString = GameTextService.Instance.Get(GameTextKeys.Guild.Katheryne, gameLanguage);
        this.expeditionLocalizedString = GameTextService.Instance.Get(GameTextKeys.Guild.Expedition, gameLanguage);
    }

    public async Task Start(string country, CancellationToken ct, string? dailyRewardPartyName = null ,bool onlyDoOnce = false)
    {
        Logger.LogInformation("→ {Name} Start", Name);
        for (int i = 0; i < _retryTimes; i++)
        {
            try
            {
                // If there is a favored team name, switch to the favored team first
                if (!string.IsNullOrEmpty(dailyRewardPartyName))
                {
                    await new SwitchPartyTask(_runtime).Start(dailyRewardPartyName, ct);
                }

                if (!onlyDoOnce)
                {
                    // F1 receiving rewards: Consistent with the original behavior, failure or exception in receiving experience points will not affect the subsequent Adventurer Association process; cancellation and running environment stop will still be thrown out
                    try
                    {
                        await new ClaimEncounterPointsRewardsTask(_runtime, _config).RunAsync(NoParam.Instance, ct);
                    }
                    catch (Exception e) when (e is not NormalEndException and not OperationCanceledException)
                    {
                        Logger.LogDebug(e, "Abnormality in receiving long-term experience point rewards");
                        Logger.LogError("Abnormality in receiving long-term experience point rewards: {Msg}", e.Message);
                    }
                }

                await DoOnce(country, ct);
                break;
            }
            catch (Exception e)
            {
                Logger.LogError("Execution exception when going to the Adventurers Association to receive rewards:" + e.Message);
                if (i == _retryTimes - 1)
                {
                    // Notification failed
                    throw;
                }
                else
                {
                    await _runtime.Delay(1000, ct);
                    Logger.LogInformation("Try again and go to the Adventurer's Association to claim the reward.");
                }
            }
        }

        Logger.LogInformation("→ {Name} End", Name);
    }

    public async Task DoOnce(string country, CancellationToken ct)
    {
        // 1. Go to the Adventurers Guild and talk
        await GoToAdventurersGuild(country, ct);

        // daily
        var res = await _chooseTalkOptionTask.SingleSelectText(this.dailyLocalizedString, ct, 10, true);
        if (res == TalkOptionRes.FoundAndClick)
        {
            Logger.LogInformation("▶ {Text}", "Receive 'Daily Commission' rewards!");
            await _runtime.Delay(800, ct);
            
            // 6.2 Daily prompt for confirmation
            using var ra1 = _runtime.CaptureToRectArea();
            if (Bv.ClickBlackConfirmButton(ra1))
            {
                Logger.LogInformation("Prompt exists and confirm");
            }
            
            await _chooseTalkOptionTask.SelectLastOptionUntilEnd(ct, null, 3); // Click a few times
            await Bv.WaitUntilFound(_runtime, ElementRecognition.Get("PaimonMenu", _runtime.SystemInfo), ct);
            await _runtime.Delay(500, ct);
            InputHub.Background.Keyboard.KeyPress(User32.VK.VK_ESCAPE);
            await new ReturnMainUiTask(_runtime).Start(ct);

            // Reopen after finishing
            await _runtime.Delay(1200, ct);
            using var ra = _runtime.CaptureToRectArea();
            if (!Bv.FindFAndPress(ra, text: this.catherineLocalizedString))
            {
                throw new Exception("No interaction button found for talking to Catherine");
            }
        }
        else if (res == TalkOptionRes.FoundButNotOrange)
        {
            Logger.LogInformation("▶ {Text} Not completed or already received", "Receive 'Daily Commission' rewards");
        }
        else
        {
            Logger.LogWarning("▶ {Text} option not found", "Receive 'Daily Commission' rewards");
        }

        // explore
        res = await _chooseTalkOptionTask.SingleSelectText(this.expeditionLocalizedString, ct, 10, true);
        if (res == TalkOptionRes.FoundAndClick)
        {
            await _runtime.Delay(500, ct);
            new OneKeyExpeditionTask(_runtime).Run();
        }
        else if (res == TalkOptionRes.FoundButNotOrange)
        {
            Logger.LogInformation("▶ {Text} The exploration has not been completed or collected.", "Explore Dispatch");
        }
        else
        {
            Logger.LogWarning("▶ {Text} option not found", "Explore Dispatch");
        }

        // If you are still in the conversation interface at the end, select the last option to exit.
        using var talkUiCapture = _runtime.CaptureToRectArea();
        if (Bv.IsInTalkUi(talkUiCapture))
        {
            await _chooseTalkOptionTask.SelectLastOptionUntilEnd(ct);
            Logger.LogInformation("Exit current conversation");
        }
    }

    /// <summary>
    /// Go to Adventurers Guild
    /// </summary>
    /// <param name="country"></param>
    /// <param name="ct"></param>
    /// <returns></returns>
    public async Task GoToAdventurersGuild(string country, CancellationToken ct)
    {
        var task = PathingTask.BuildFromFilePath(Global.Absolute(@$"GameTask\Common\Element\Assets\Json\冒险家协会_{country}.json"));
        if (task == null)
        {
            throw new Exception("Map tracking file failed to load");
        }
        var pathingTask = new PathExecutor(_runtime, _config, ct)
        {
            PartyConfig = new PathingPartyConfig
            {
                Enabled = true,
                AutoSkipEnabled = true
            },
            EndAction = region => Bv.FindFAndPress(region, text: this.catherineLocalizedString)
        };
        // Allow EndAction to end the route early when Katherine is found, but still check the dialogue interface afterwards.
        _ = await pathingTask.Pathing(task);

        await _runtime.Delay(600, ct);

        const int retryTalkTimes = 3;
        for (int i = 0; i < retryTalkTimes; i++)
        {
            using var ra = _runtime.CaptureToRectArea();
            if (!Bv.IsInTalkUi(ra))
            {
                InputHub.Foreground.Keyboard.KeyPress(AutoPickAssets.Get(ra, _config.AutoPickConfig.PickKey).PickVk);
                await _runtime.Delay(500, ct);

                if (i == retryTalkTimes - 1)
                {
                    throw new Exception("Failed to talk to Catherine");
                }
            }
        }
    }
}
