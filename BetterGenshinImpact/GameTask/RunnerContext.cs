using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Script.Group;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.AutoFight.Model;
using BetterGenshinImpact.GameTask.AutoPathing.Suspend;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.Model;
using Microsoft.Extensions.Logging;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask;

/// <summary>
/// Context when running tasks using TaskRunner
/// </summary>
public class RunnerContext : Singleton<RunnerContext>
{
    /// <summary>
    /// The script project currently being executed is used for JS HTTP, notification and other permission verification.
    /// Written by ScriptService.ExecuteProject; Clear / Reset will not reset it, consistent with the behavior before moving out of the TaskContext
    /// </summary>
    public ScriptGroupProject? CurrentScriptProject { get; set; }

    /// <summary>
    /// Is it a scenario where configuration groups are executed continuously?
    /// </summary>
    public bool IsContinuousRunGroup { get; set; }
    
    /// <summary>
    /// pause logic
    /// </summary>
    public bool IsSuspend { get; set; }

    /// <summary>
    /// pause implementation
    /// </summary>
    public Dictionary<string, ISuspendable> SuspendableDictionary = new();
    
    /// <summary>
    /// Whether you are automatically receiving dispatch tasks
    /// </summary>
    public bool isAutoFetchDispatch { get; set; }

    /// <summary>
    /// Current team name
    /// Team name defined in the game
    /// </summary>
    public string? PartyName { get; set; }


    /// <summary>
    /// Real-time trigger pause count (follows the name of "Pause Automatic Picking"). When it is greater than 0, all real-time triggers are paused. When it is equal to 0, there is no limit.
    /// Checked by TaskTriggerDispatcher at the beginning of each frame, no trigger's OnCapture is called during the pause, screenshots, mask following, etc. are carried out as usual.
    /// </summary>
    public int AutoPickTriggerStopCount { get; private set; } = 0;



    /// <summary>
    /// Current team role information
    /// </summary>
    private CombatScenes? _combatScenes;

    /// <summary>
    /// The operating environment used when identifying <see cref="_combatScenes"/>. The cache is invalidated when the operating environment is changed.
    /// </summary>
    private GameRuntime? _combatScenesRuntime;

    /// <summary>
    /// Get the current team character information and return to the main interface to identify it if there is no cache.
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    /// <param name="config">Configure root </param>
    /// <param name="ct">Cancel token</param>
    public async Task<CombatScenes?> GetCombatScenes(GameRuntime runtime, AllConfig config, CancellationToken ct)
    {
        if (!ReferenceEquals(_combatScenesRuntime, runtime))
        {
            _combatScenes = null;
        }

        if (_combatScenes == null)
        {
            // Return to the main interface and then identify
            var returnMainUiTask = new ReturnMainUiTask(runtime);
            await returnMainUiTask.Start(ct);

            await runtime.Delay(200, ct);

            _combatScenes = new CombatScenes(runtime, config).InitializeTeam(runtime.CaptureToRectArea());
            _combatScenesRuntime = runtime;
            if (!_combatScenes.CheckTeamInitialized())
            {
                Logger.LogError("Team role recognition failed");
                _combatScenes = null;
            }
        }

        return _combatScenes;
    }

    /// <summary>
    /// Try to silently identify the current team information (no side effects, no errors)
    /// </summary>
    /// <param name="runtime">The running environment used in the screenshot</param>
    /// <param name="config">Configure root </param>
    public CombatScenes? TrySyncCombatScenesSilent(GameRuntime runtime, AllConfig config)
    {
        try
        {
            using var region = runtime.CaptureToRectArea();
            var scenes = new CombatScenes(runtime, config, logger: Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance).InitializeTeamSilent(region);
            if (scenes.CheckTeamInitialized())
            {
                return scenes;
            }
            scenes.Dispose();
        }
        catch
        {
            // Silent mode ignores all exceptions
        }
        return null;
    }

    public void ClearCombatScenes()
    {
        _combatScenes = null;
        _combatScenesRuntime = null;
    }

    /// <summary>
    /// Cleaning up after a mission
    /// </summary>
    public void Clear()
    {
        // When the configuration group is executed continuously, the current team will not be cleared.
        if (!IsContinuousRunGroup)
        {
            PartyName = null;
        }

        _combatScenes = null;
        IsSuspend = false;
        isAutoFetchDispatch = false;
        SuspendableDictionary.Clear();
    }

    /// <summary>
    /// Completely restore to original state
    /// </summary>
    public void Reset()
    {
        IsContinuousRunGroup = false;
        PartyName = null;
        _combatScenes = null;
        IsSuspend = false;
        isAutoFetchDispatch = false;
        SuspendableDictionary.Clear();
        AutoPickTriggerStopCount = 0;
    }

    /// <summary>
    /// Pause automatic picking. If the incoming time is greater than 0 (unit second), the pause will be automatically canceled after that time (pause automatic picking counter - 1), otherwise the picking will be suspended (pause automatic picking counter + 1). At this time, if you need to resume, you need to manually call ResumeAutoPick.
    /// </summary>
    public void StopAutoPick(int time = -1)
    {
        AutoPickTriggerStopCount++;
        Logger.LogInformation("Pause automatic pickup:"+AutoPickTriggerStopCount);
        ResumeAutoPick(time);
    }
    /// <summary>
    /// Resume auto-picking (pause auto-picking counter - 1). The parameters passed in determine how many seconds it will take to resume.
    /// </summary>
    public void ResumeAutoPick(int time=0)
    {
        if (time == -1)
        {
            return;
        }

        if (time>0)
        {
            Logger.LogInformation(time+"Resume automatic pickup after seconds:"+AutoPickTriggerStopCount);
        }
       
        if (time <= 0)
        {
            if (AutoPickTriggerStopCount>0)
            {
                AutoPickTriggerStopCount--;
                Logger.LogInformation("To restore automatic pickup:"+AutoPickTriggerStopCount);
            }
        }
        else
        {
            new Thread(() =>
            {
                while (time>0)
                {
                    if (AutoPickTriggerStopCount == 0)
                    {
                        return;
                    }
                    Thread.Sleep(1000);
                    time--;
                }

                ResumeAutoPick();

            }).Start();
        }

    }
    /// <summary>
    /// Execute tasks when picking is paused
    /// </summary>
    public async Task StopAutoPickRunTask(Func<Task> taskFactory,int time=0)
    {
        try
        {
            AutoPickTriggerStopCount++;
            await taskFactory();
        }
        finally
        {
            ResumeAutoPick(time);
        }

    }
    public void stop()
    {
        _combatScenes = null;
    }
}
