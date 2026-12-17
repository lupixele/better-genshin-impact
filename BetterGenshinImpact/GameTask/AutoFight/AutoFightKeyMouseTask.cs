using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Recorder;
using BetterGenshinImpact.Core.Recorder.Model;
using BetterGenshinImpact.GameTask.AutoFight.Assets;
using BetterGenshinImpact.GameTask.AutoFight.Model;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;

namespace BetterGenshinImpact.GameTask.AutoFight;

/// <summary>Loop the keyboard and mouse macros to detect death and the end of the battle after each round. </summary>
public sealed class AutoFightKeyMouseTask
    : ISoloTask<AutoFightParam, NoData>
{
    /// <summary>The operating environment of this battle. </summary>
    private readonly GameRuntime _runtime;
    /// <summary>Configure root. </summary>
    private readonly AllConfig _config;

    /// <summary>Create a keyboard and mouse recording combat mission. </summary>
    public AutoFightKeyMouseTask(GameRuntime runtime, AllConfig config)
    {
        _runtime = runtime;
        _config = config;
    }

    /// <summary>Run the keyboard and mouse battle; external cancellation and retry exceptions are passed upward, and the internal timeout ends normally. </summary>
    public async Task<SoloTaskResult<NoData>> RunAsync(AutoFightParam param, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        // Coordinates are only adapted once; each round of playback uses the same set of events that have not been overwritten by the playback device.
        KeyMouseScript script;
        await using (var stream = File.OpenRead(param.CombatStrategyPath))
        {
            script = await JsonSerializer.DeserializeAsync<KeyMouseScript>(stream, KeyMouseRecorder.JsonOptions, ct)
                     ?? throw new InvalidDataException("The content of the keyboard and mouse recording file is empty");
        }
        if (script.MacroEvents is not { Count: > 0 })
            return SoloTaskResult.Skipped("empty_macro", "There are no events in keyboard and mouse recording");
        script.Adapt(_runtime.SystemInfo.CaptureAreaRect, _runtime.SystemInfo.DpiScale);

        using var fightCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        fightCts.CancelAfter(TimeSpan.FromSeconds(Math.Max(0, param.Timeout)));
        // Rotational homing and concurrent homing would change the recording perspective or contend for input, and this implementation does not enable these capabilities.
        var finishConfig = new AutoFightTask.TaskFightFinishDetectConfig(param)
        {
            RotateFindEnemyEnabled = false,
        };
        ExperienceDetector? experienceDetector = null;
        var timedOut = false;
        try
        {
            AutoFightTask.FightStartTime = DateTime.Now;
            AutoFightTask.ResetSkipCheckCounter();
            AvatarRecognition.ClearLegendaryBarTracker();
            AvatarRecognition.SetCurrentAutoFightParam(param);
            AutoFightTask.FightStatusFlag = true;
            if (param.KazuhaPickupEnabled && param.ExpBasedPickupEnabled)
            {
                using var capture = _runtime.CaptureToRectArea();
                experienceDetector = new ExperienceDetector(_runtime,
                    AutoFightAssets.Get(capture).ExperienceRecognitionObjects, ct);
                experienceDetector.Start();
            }

            try
            {
                while (true)
                {
                    await KeyMouseMacroPlayer.PlayMacro(_runtime, script.MacroEvents, fightCts.Token);
                    InputHub.ReleaseAll();
                    ct.ThrowIfCancellationRequested();
                    fightCts.Token.ThrowIfCancellationRequested();

                    // After entering release, wait for the game and screenshots to update, and then identify the status of death, swimming, etc. that need to be retried.
                    await _runtime.Delay(100, fightCts.Token);
                    using (var capture = _runtime.CaptureToRectArea())
                        Avatar.ThrowWhenDefeated(_runtime, _config, capture, fightCts.Token);
                    if (param.FightFinishDetectEnabled && await AutoFightTask.CheckFightFinish(
                            _runtime, finishConfig, fightCts.Token, finishConfig.DelayTime, finishConfig.DetectDelayTime))
                        break;
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested && fightCts.IsCancellationRequested)
            {
                timedOut = true;
            }
            finally
            {
                fightCts.Cancel();
                InputHub.ReleaseAll();
                AutoFightTask.FightStatusFlag = false;
                AvatarRecognition.ClearCurrentAutoFightParam();
            }

            ct.ThrowIfCancellationRequested();
            // Consistent with the text strategy, scan pickup is still performed when experience points are not passed.
            var useAvatarPickup = param.KazuhaPickupEnabled;
            if (experienceDetector != null)
            {
                for (var waitMs = 0; !experienceDetector.HasDetectedExperience && waitMs < 1100; waitMs += 100)
                    await _runtime.Delay(100, ct);
                await experienceDetector.StopAsync();
                useAvatarPickup &= experienceDetector.HasDetectedExperience;
            }
            if (useAvatarPickup)
            {
                // The macro does not need to identify the party; the scene is only created and released when the party is required for post-battle character pickup.
                using var scenes = CombatScenes.GetCombatScenesWithRetry(_runtime, _config);
                scenes.BeforeTask(ct);
                await new FightPickupHelper(_runtime, _config, param).RunAsync(scenes, timedOut, "", ct);
            }
            else if (param.PickDropsAfterFightEnabled)
            {
                await new ScanPickTask(_runtime, _config).Start(ct, param.PickDropsAfterFightSeconds);
            }
            ct.ThrowIfCancellationRequested();
            return SoloTaskResult.Unverified("The battle is over");
        }
        finally
        {
            // Any exceptions during initialization, playback, and pickup cannot leave keystrokes or shared combat status.
            fightCts.Cancel();
            InputHub.ReleaseAll();
            AutoFightTask.FightStatusFlag = false;
            AvatarRecognition.ClearCurrentAutoFightParam();
            if (experienceDetector != null)
            {
                await experienceDetector.StopAsync();
                experienceDetector.Dispose();
            }
        }
    }
}
