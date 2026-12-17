using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Recognition.ONNX;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.AutoFight.Model;
using BetterGenshinImpact.GameTask.AutoFight.Script;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static BetterGenshinImpact.GameTask.Common.TaskControl;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Common.Job;
using OpenCvSharp;
using BetterGenshinImpact.Helpers;
using Vanara;
using Microsoft.Extensions.DependencyInjection;
using BetterGenshinImpact.GameTask.AutoPathing.Model;
using BetterGenshinImpact.GameTask.AutoPathing.Handler;
using BetterGenshinImpact.GameTask.AutoPick.Assets;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.AutoFight.Assets;
using BetterGenshinImpact.GameTask.SoloTask;

namespace BetterGenshinImpact.GameTask.AutoFight;

/// <summary>Text, JSON and post-battle character pickup and drop scanning shared with keyboard and mouse combat. </summary>
public sealed class FightPickupHelper
{
    /// <summary>The running environment used for this pickup. </summary>
    private readonly GameRuntime _runtime;
    /// <summary>Configure root. </summary>
    private readonly AllConfig _config;
    /// <summary>The pickup settings for this battle. </summary>
    private readonly AutoFightParam _taskParam;
    /// <summary>The material scaling ratio. </summary>
    private readonly double _assetScale;
    /// <summary>The task of returning to the main interface before changing teams. </summary>
    private readonly ReturnMainUiTask _returnMainUiTask;
    /// <summary>Qin picks up the mutex identified. </summary>
    private static readonly object _pickLock = new();

    /// <summary>Create a post-war pickup helper that reuses the caller’s running environment and parameters. </summary>
    public FightPickupHelper(GameRuntime runtime, AllConfig config, AutoFightParam param)
    {
        _runtime = runtime;
        _config = config;
        _taskParam = param;
        _assetScale = runtime.SystemInfo.AssetScale;
        _returnMainUiTask = new ReturnMainUiTask(runtime);
    }

    /// <summary>Perform Manyo/Qin pickup and scan; JSON policy retains the original behavior of skipping subsequent pickups when reading the team fails. </summary>
    public async Task RunAsync(CombatScenes combatScenes, bool timeOutFlag, string lastFightName,
        CancellationToken ct, bool stopOnPartyReadFailure = false)
    {
        if (_taskParam.KazuhaPickupEnabled)
        {
            // Use Long E once when there is Manyo in the team
            var picker = combatScenes.SelectAvatar("Maplehara Manyo") ?? combatScenes.SelectAvatar("piano");

            string? oldPartyName = null;
            if (RunnerContext.Instance.PartyName is not null)
            {
                oldPartyName = RunnerContext.Instance.PartyName;
            }
            else if(picker is null && !string.IsNullOrEmpty(_taskParam.KazuhaPartyName))
            {
                Logger.LogWarning("Changing teams to pick up: The current team name is empty, try to read it!");
                await _runtime.Delay(1000, ct);
                await _returnMainUiTask.Start(ct);

                for (int attempt = 0; attempt < 6; attempt++)
                {
                    InputHub.Foreground.SimulateAction(GIActions.OpenPartySetupScreen);
                    var enterGameAppear = await NewRetry.WaitForElementAppear(
                        _runtime,
                        ElementRecognition.Get("PartyBtnChooseView", _runtime.SystemInfo),
                        () => { },
                        ct,
                        15,
                        500
                    );
                    if(attempt == 5 && !enterGameAppear)
                    {
                        Logger.LogWarning("Picking up when changing teams: Failed to read the team name, skipping the step of picking up when changing teams");
                        if (stopOnPartyReadFailure) return;
                    }
                }
            }

            if (!string.IsNullOrEmpty(_taskParam.KazuhaPartyName)){
                await _runtime.Delay(1000, ct);

                //Wait for 2 seconds for the Find Team button to appear
                var timeWaitStart = 0;
                while(timeWaitStart < 6000)
                {
                    using var ra = _runtime.CaptureToRectArea();
                    var partyViewBtn = ra.Find(ElementRecognition.Get("PartyBtnChooseView", ra));
                    if (partyViewBtn.IsExist())
                    {
                        // OCR current team name (single characters are not allowed, spaces are not allowed in the middle)
                    // Read OCR raw recognition text
                    var rawPartyName = ra.Find(new RecognitionObject
                    {
                        RecognitionType = RecognitionTypes.Ocr,
                        RegionOfInterest = new Rect(partyViewBtn.Right, partyViewBtn.Top, (int)(350 * _assetScale),
                            partyViewBtn.Height)
                    }).Text;

                    // Core processing logic: 1. Cover all empty values ​​​​2. Remove leading and trailing blanks 3. Remove the word "口" at the end (only the last one is deleted if it is 口)
                    if (string.IsNullOrWhiteSpace(rawPartyName))
                    {
                        oldPartyName = string.Empty;
                    }
                    else
                    {
                        //There is a probability that the edit icon is recognized as a character and contains a space or newline character, which needs to be filtered
                        var tempName = rawPartyName
                            .Replace("\"", "")        // Remove all double quotes (new in the core to solve the "" problem in the log)
                            .Replace("\r\n", "")      // Clean Windows line breaks
                            .Replace("\r", "");   // First clear all double quotes to avoid quotes interfering with subsequent processing.

                            // Core logic: Find the position of the first newline character (\n), truncate and delete all characters after the newline +
                            int firstNewLineIndex = tempName.IndexOf('\n');
                            if (firstNewLineIndex != -1) // If there is a newline character, intercept it before the newline character.
                            {
                                tempName = tempName.Substring(0, firstNewLineIndex);
                            }

                            // Finally, remove all leading and trailing blanks (spaces, tabs, carriage returns\r, etc.) to get a pure team name
                            oldPartyName = tempName.Trim();
                    }

                    // The original logic remains unchanged in the future
                    Logger.LogInformation("Pick up when changing teams: The current team name reads: {oldPartyName}", oldPartyName);
                    // Added after rawPartyName assignment, print the "original form" of the original text (escape characters will be displayed)
                    Logger.LogDebug("OCR original recognized text (including escaping): {rawPartyName}", rawPartyName);
                    RunnerContext.Instance.PartyName = oldPartyName;
                        // await _returnMainUiTask.Start(ct);
                        break;
                    }
                    await _runtime.Delay(200, ct);
                    timeWaitStart += 200;
                }
            }

            var switchPartyFlag = false;
            if (picker == null && !timeOutFlag &&!string.IsNullOrEmpty(_taskParam.KazuhaPartyName) && oldPartyName != _taskParam.KazuhaPartyName)
            {
                try
                {
                    Logger.LogInformation($"Switch to pickup team: {_taskParam.KazuhaPartyName}");
                    var success = await new SwitchPartyTask(_runtime).Start(_taskParam.KazuhaPartyName, ct);
                    if (success)
                    {
                        Logger.LogInformation($"Successfully switched teams to {_taskParam.KazuhaPartyName}");
                        switchPartyFlag = true;
                        RunnerContext.Instance.PartyName = _taskParam.KazuhaPartyName;
                        RunnerContext.Instance.ClearCombatScenes();
                        var cs = await RunnerContext.Instance.GetCombatScenes(_runtime, _config, ct);
                        picker = cs.SelectAvatar("Maplehara Manyo") ?? cs.SelectAvatar("piano");
                    }
                }
                catch (Exception e)
                {
                    Logger.LogInformation("Switching teams is abnormal, skip this step!");
                }

            }

            if (picker != null)
            {
                InputHub.ReleaseAll();

                if (picker.Name == "Maplehara Manyo")
                {
                    var time = TimeSpan.FromSeconds(picker.GetSkillCdSeconds());

                    // If secondary pickup is configured, or the skip condition is not met (last time it was Wanyo and the cooling time was >3 seconds), the pickup will be executed.
                    bool shouldSkip = lastFightName == picker.Name && time.TotalSeconds > 3;
                    bool forcePickup = _taskParam.QinDoublePickUp;

                    if (forcePickup || !shouldSkip)
                    {
                        Logger.LogInformation("Use Maplehara Manyo-Long E to pick up the dropped items");
                        if (picker.TrySwitch(10))
                        {
                            await _runtime.Delay(100, ct);
                            // Waiting for the Elemental Combat Technique CD to be ready
                            await picker.WaitSkillCd(ct);

                            // Call the unified auxiliary method to simulate the input sequence of Manye long pressing E:
                            // Including releasing the left mouse button and shaking the anti-jamming key -> E key KeyDown -> delay 800ms -> E key KeyUp -> delay 50ms
                            await _runtime.SimulateHoldElementalSkillAsync(800, ct);

                            // Call the unified auxiliary method to simulate 6 consecutive clicks of the left mouse button:
                            // Perform a falling attack in conjunction with the airborne characteristic of Manyo Cho E. It contains try/finally to ensure the safe release of the left button when canceling the task.
                            await _runtime.SimulateMouseLeftClickLoopAsync(6, ct);

                            // Wait for the falling attack and gathering monster pickup actions to complete.
                            await _runtime.Delay(1500, ct);
                            // Take screenshots and update the latest cooldown time of skills
                            picker.AfterUseSkill();
                        }
                    }
                    else
                    {
                        Logger.LogInformation("The time since the last Man'ye move was too short, so skip this pick-up of Man'ye!");
                    }
                }
                else if (picker.Name == "piano")
                {
                    Logger.LogInformation("Use Qin-ChangE to pick up dropped items");

                    var actionsToUse = PickUpCollectHandler.PickUpActions
                        .Where(action => action.StartsWith("Qin-long E" + " ", StringComparison.OrdinalIgnoreCase))
                        .Select(action => action.Replace("Qin-long E","piano", StringComparison.OrdinalIgnoreCase))
                        .ToArray();

                    var find = _taskParam.QinDoublePickUp;
                    if (picker.TrySwitch(10))
                    {
                        await _runtime.Delay(100, ct);
                        foreach (var miningActionStr in actionsToUse)
                        {
                            var pickUpAction = CombatScriptParser.ParseContext(miningActionStr);

                            for (int i = 0; i < 2; i++)
                            {
                                await picker.WaitSkillCd(ct);
                                foreach (var command in pickUpAction.CombatCommands)
                                {
                                    command.Execute(combatScenes);
                                    //Asynchronous execution to prevent lags
                                    Task.Run(() =>
                                    {
                                        if (Monitor.TryEnter(_pickLock))
                                        {
                                            try
                                            {
                                                if (find)
                                                {
                                                    using (var imagePick = _runtime.CaptureToRectArea())
                                                    {
                                                        if (imagePick.Find(AutoPickAssets.Get(imagePick, _config.AutoPickConfig.PickKey).PickRo).IsExist())
                                                        {
                                                            find = false;
                                                        }
                                                    }
                                                }
                                            }
                                            finally
                                            {
                                                Monitor.Exit(_pickLock);
                                            }
                                        }
                                        // There is no code behind, no need to write return?
                                    });
                                }

                                if (!find)
                                {
                                    break;
                                }

                                if (i == 0)
                                {
                                    Logger.LogInformation("Automatic pickup; try to execute Qin-ChangE pickup again");
                                    // picker.LastSkillTime = DateTime.Now; incorrect
                                    picker.AfterUseSkill();
                                }
                                else
                                {
                                    break;
                                }
                            }

                            InputHub.ReleaseAll();
                        }
                    }
                }
            }
            //If you have switched teams, you need to switch back again.
            if (switchPartyFlag && !string.IsNullOrEmpty(oldPartyName))
            {
                try
                {
                    Logger.LogInformation($"Switch to original team: {oldPartyName}");
                    var success = await new SwitchPartyTask(_runtime).Start(oldPartyName, ct);
                    if (success)
                    {
                        Logger.LogInformation($"Switch to original team{oldPartyName}");
                        switchPartyFlag = true;
                        RunnerContext.Instance.PartyName = oldPartyName;
                        RunnerContext.Instance.ClearCombatScenes();
                        await RunnerContext.Instance.GetCombatScenes(_runtime, _config, ct);

                    }
                }
                catch (Exception e)
                {
                    Logger.LogInformation("Failed to restore the original team, skip this step!");
                }

            }
        }

        if (_taskParam is { PickDropsAfterFightEnabled: true } )
        {
            // Execute the function of scanning the light beam of falling objects and approaching it
            await new ScanPickTask(_runtime, _config).Start(ct, _taskParam.PickDropsAfterFightSeconds);
        }

    }
}
