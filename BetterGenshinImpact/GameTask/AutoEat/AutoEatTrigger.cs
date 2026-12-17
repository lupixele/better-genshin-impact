using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Service.Notification;
using BetterGenshinImpact.Service.Notification.Model.Enum;
using Microsoft.Extensions.Logging;
using System;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.AutoEat;

/// <summary>
/// automatic pill trigger
/// Recovery.png is automatically used when red blood status is detected. When Resurrection.png is detected, press the shortcut prop key to revive.
/// </summary>
public class AutoEatTrigger : ITaskTrigger
{
    private readonly ILogger<AutoEatTrigger> _logger = App.GetLogger<AutoEatTrigger>();

    public string Name => "Auto Consume";
    public bool IsEnabledByConfig => _config.Enabled;
    public int Priority => 25; // medium priority
    public bool IsExclusive => false;

    private readonly AutoEatConfig _config;
    private DateTime _lastRecoveryCheckTime = DateTime.MinValue;
    private DateTime _lastResurrectionTime = DateTime.MinValue;
    private DateTime _lastEatTime = DateTime.MinValue;
    private bool _recoveryDetected = false;
    
    private DateTime _prevExecute = DateTime.MinValue;

    /// <summary>
    /// Create automatic pill-taking triggers
    /// </summary>
    /// <param name="runtime">The running environment bound to this screenshot session. Unified signature with other triggers; automatic medication only reads screenshot frames and sends keystrokes via InputHub, and does not use it directly</param>
    /// <param name="config">Configure root </param>
    public AutoEatTrigger(GameRuntime runtime, AllConfig config)
    {
        _config = config.AutoEatConfig;
    }

    public void OnEnabled(object? options)
    {
        // Consistent with the initial state when "recreating the instance"
        _lastRecoveryCheckTime = DateTime.MinValue;
        _lastResurrectionTime = DateTime.MinValue;
        _lastEatTime = DateTime.MinValue;
        _recoveryDetected = false;
        _prevExecute = DateTime.MinValue;
    }

    public void OnCapture(CaptureContent content)
    {
        if ((DateTime.Now - _prevExecute).TotalMilliseconds <= _config.CheckInterval)
        {
            return;
        }
        _prevExecute = DateTime.Now;

        try
        {
            var ra = content.CaptureRectArea;
            var now = DateTime.Now;

            // Check whether the character has red blood
            if (Bv.CurrentAvatarIsLowHp(ra))
            {
                // Check if the Recovery cache has expired (30 seconds)
                if ((now - _lastRecoveryCheckTime).TotalSeconds >= 30)
                {
                    _recoveryDetected = false;
                    _lastRecoveryCheckTime = now;
                }

                // If the Recovery is still within the cache period, or the Recovery is re-detected
                if (_recoveryDetected || CheckRecovery(ra))
                {
                    if (!_recoveryDetected)
                    {
                        _recoveryDetected = true;
                        _lastRecoveryCheckTime = now;
                    }

                    // Check the intervals between taking medicines to prevent frequent taking of medicines
                    if ((now - _lastEatTime).TotalMilliseconds >= _config.EatInterval)
                    {
                        // Use portable nutrition bags
                        InputHub.Foreground.SimulateAction(GIActions.QuickUseGadget);
                        _lastEatTime = now;
                        
                        _logger.LogInformation("If red blood is detected and is not in CD, medicine will be taken automatically.");
                    }
                }
            }
            
            // Detect resurrection icon, add 2 seconds CD
            if (CheckResurrection(ra))
            {
                // Check resurrection CD (2 seconds)
                if ((now - _lastResurrectionTime).TotalSeconds >= 2)
                {
                    // Follow the action mapping of Genshin Impact and follow the key configuration of "quickly use props"
                    InputHub.Foreground.SimulateAction(GIActions.QuickUseGadget);
                    _lastResurrectionTime = now;
                    _logger.LogInformation("Resurrection icon detected, automatically resurrected");
                }
            }
        }
        catch (Exception e)
        {
            _logger.LogDebug(e, "An exception occurred during automatic medication detection");
        }
    }

    /// <summary>
    /// Detect Recovery.png icon
    /// </summary>
    private bool CheckRecovery(ImageRegion imageRegion)
    {
        try
        {
            var result = imageRegion.Find(RecognitionAssets.Get("AutoEat", "RecoveryIcon", imageRegion));
            return result.IsExist();
        }
        catch (Exception e)
        {
            _logger.LogDebug(e, "An exception occurred while detecting the Recovery icon");
            return false;
        }
    }

    /// <summary>
    /// Detect Resurrection.png icon
    /// </summary>
    private bool CheckResurrection(ImageRegion imageRegion)
    {
        try
        {
            var result = imageRegion.Find(RecognitionAssets.Get("AutoEat", "ResurrectionIcon", imageRegion));
            return result.IsExist();
        }
        catch (Exception e)
        {
            _logger.LogDebug(e, "Exception occurred while detecting Resurrection icon");
            return false;
        }
    }
}
