using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.GameTask.AutoFight.Assets;
using BetterGenshinImpact.GameTask.AutoFight.Config;
using BetterGenshinImpact.GameTask.AutoFight.Model;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.Core.Mask;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Vanara.PInvoke;
using Rect = OpenCvSharp.Rect;

namespace BetterGenshinImpact.GameTask.SkillCd;

/// <summary>
/// Skill CD Prompt Trigger
/// </summary>
public class SkillCdTrigger : ITaskTrigger
{
    /// <summary>
    /// The group name of the skill CD mask text, shared when AutoCombo takes over the display
    /// </summary>
    public const string OverlayKey = "SkillCdText";

    public string Name => "SkillCd";
    public bool IsEnabledByConfig => _config.SkillCdConfig.Enabled;

    public int Priority => 10;
    public bool IsExclusive => false;

    private readonly double[] _cds = new double[4];

    /// <summary>
    /// Record the total cooling time of each slot in this round for use by the masking progress bar.
    /// </summary>
    private readonly SkillCdProgressTracker _progressTracker = new();
    private readonly bool[] _prevKeys = new bool[4];
    private bool _prevEKey = false;
    private DateTime _lastEKeyPress = DateTime.MinValue;
    private readonly DateTime[] _lastSetTime = new DateTime[4];
    private string[] _teamAvatarNames = new string[4];
    private Rect[] _teamIndexRects = new Rect[4];

    private DateTime _lastTickTime = DateTime.Now;
    private DateTime _contextEnterTime = DateTime.MinValue;
    /// <summary>
    /// Time to leave the scene, used for 0.8 seconds for anti-shake to avoid recognition errors causing UI flickering (only affects UI rendering, not CD timing)
    /// </summary>
    private DateTime _contextLeaveTime = DateTime.MinValue;
    private bool _wasInContext = false;
    
    /// <summary>
    /// The last activated character index (1-4), used to detect currently active character switching
    /// </summary>
    private int _lastActiveIndex = -1;
    /// <summary>
    /// Last team configuration
    /// </summary>
    private string[] _lastTeamAvatarNames = new string[4];

    private int _lastSwitchFromSlot = -1;
    private DateTime _lastSwitchTime = DateTime.MinValue;
    private DateTime _lastPressIndexTime = DateTime.MinValue; // Substitution button time


    private volatile bool _isSyncingTeam = false;

    /// <summary>
    /// External task suspend switch: suspend this trigger when taking over CD display during task running (no rendering, no timing, no recognition),
    /// Recover after the mission is completed. The caller ensures that Suspend/Resume is called in pairs (with try/finally)
    /// </summary>
    private static volatile bool _suspended = false;

    /// <summary>
    /// Suspend this trigger: called during an external task (such as AutoCombo) taking over the CD mask display.
    /// Clear your own mask text at the same time to avoid overlapping the two sets of displays.
    /// </summary>
    public static void Suspend(IMaskWindowDrawingBoard drawingBoard)
    {
        _suspended = true;
        drawingBoard.Clear(OverlayKey);
    }

    /// <summary>
    /// Restore this trigger: Called when the takeover task ends (must be in finally to prevent abnormal paths from missing)
    /// </summary>
    public static void Resume()
    {
        _suspended = false;
    }

    private DateTime _lastSyncTime = DateTime.MinValue;

    private ImageRegion? _lastImage = null; // Previous frame
    private ImageRegion? _penultimateImage = null; // Previous frame (second to last frame)
    private readonly object _stateLock = new();
    private readonly ILogger _logger = TaskControl.Logger;
    private readonly AvatarActiveCheckContext _activeCheckContext = new();

    /// <summary>
    /// The running environment to which this trigger belongs: used for taking screenshots when identifying a team; when deactivated, only the mask drawing entry it borrows will be cleared.
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Configuration root: Read cooling prompts, key bindings and other settings, and write back the shutdown switch when online is detected
    /// </summary>
    private readonly AllConfig _config;

    /// <summary>
    /// Create skill CD prompt trigger
    /// </summary>
    /// <param name="runtime">The running environment to which this trigger belongs</param>
    /// <param name="config">Configure root </param>
    public SkillCdTrigger(GameRuntime runtime, AllConfig config)
    {
        _runtime = runtime;
        _config = config;
    }

    /// <summary>
    /// Clears the framebuffer and all CD status when enabled, and starts timing from zero
    /// </summary>
    public void OnEnabled(object? options)
    {
        DisposeFrameCache();
        lock (_stateLock)
        {
            for (int i = 0; i < 4; i++)
            {
                _cds[i] = 0;
                _prevKeys[i] = false;
                _teamAvatarNames[i] = string.Empty;
                _teamIndexRects[i] = default;
                _lastSetTime[i] = DateTime.MinValue;
                _lastTeamAvatarNames[i] = string.Empty;
            }

            _progressTracker.Reset();
            _prevEKey = false;
            _lastEKeyPress = DateTime.MinValue;
            _wasInContext = false;
            _contextEnterTime = DateTime.MinValue;
            _contextLeaveTime = DateTime.MinValue;
            _lastTickTime = DateTime.Now;
            _lastActiveIndex = -1;
            _lastSwitchFromSlot = -1;
            _lastSwitchTime = DateTime.MinValue;
            _lastPressIndexTime = DateTime.MinValue;
            _lastSyncTime = DateTime.MinValue;
        }
    }

    /// <summary>
    /// Clears the CD text on the mask when deactivated, freeing up the framebuffer
    /// </summary>
    public void OnDisabled()
    {
        _runtime.MaskWindowDrawingBoard.Clear(OverlayKey);
        DisposeFrameCache();
    }

    private void DisposeFrameCache()
    {
        _lastImage?.Dispose();
        _lastImage = null;
        _penultimateImage?.Dispose();
        _penultimateImage = null;
    }

    /// <summary>
    /// Screenshot callback processing. Continuously checks for interfaces classified as Unknown, taking advantage of scheduling grace periods to clear masks when switching to other interfaces.
    /// </summary>
    public void OnCapture(CaptureContent content)
    {
        var drawingBoard = content.CaptureRectArea.DrawingBoard;
        // Suspended by external tasks: skipped overall (no rendering, no timing, no recognition), the data is maintained by the receiver
        if (_suspended)
        {
            return;
        }

        var now = DateTime.Now;

        var delta = (now - _lastTickTime).TotalSeconds;
        _lastTickTime = now;

        // CD timer keeps running
        if (delta >= 0 && delta < 5)
        {
            for (int i = 0; i < 4; i++)
            {
                if (_cds[i] > 0)
                {
                    _cds[i] -= delta;
                    if (_cds[i] < 0) _cds[i] = 0;
                }
            }
        }

        // Scene detection (with 0.5 seconds anti-shake, only affects UI rendering)
        bool rawInContext = Bv.IsInMainUi(content.CaptureRectArea) || Bv.IsInDomain(content.CaptureRectArea);
        bool isInContext;
        
        if (rawInContext)
        {
            var multiGameStatus = PartyAvatarSideIndexHelper.DetectedMultiGameStatus(content.CaptureRectArea);
            if (multiGameStatus.IsInMultiGame)
            {
                // Online status is detected, SkillCd is automatically closed: write back user configuration, disabled by scheduler in next frame and call OnDisabled
                _config.SkillCdConfig.Enabled = false;
                _logger.LogWarning("Detect online status and automatically turn off the cooling prompt");
                return;
            }
            _contextLeaveTime = DateTime.MinValue;
            isInContext = true;
        }
        else
        {
            if (_wasInContext && _contextLeaveTime == DateTime.MinValue)
            {
                _contextLeaveTime = now;
            }

            // It is still considered to be in the scene within 0.8 seconds after leaving to prevent recognition errors.
            isInContext = _contextLeaveTime != DateTime.MinValue &&
                          (now - _contextLeaveTime).TotalSeconds < 0.8;
        }

        // Hide the UI when leaving the scene, but retain character information and CD data
        if (!isInContext)
        {
            if (_wasInContext)
            {
                drawingBoard.Clear(OverlayKey);
                _wasInContext = false;
                _contextEnterTime = DateTime.MinValue;
                _lastActiveIndex = -1;
            }

            _lastImage?.Dispose();
            _lastImage = null;
            _penultimateImage?.Dispose();
            _penultimateImage = null;
            return;
        }

        if (!_wasInContext)
        {
            // Synchronize team information and detect team changes when entering the scene
            _contextEnterTime = now;
            _lastSyncTime = DateTime.MinValue;
            _wasInContext = true;
            _isSyncingTeam = true;
            
            Task.Run(async () =>
            {
                // Ensure that the screen loading is complete and improve the recognition success rate
                await Task.Delay(500);
                var delaySinceLastPressIndex = (DateTime.Now - _lastPressIndexTime).TotalSeconds;
                if (delaySinceLastPressIndex < 1.1)
                {
                    // Just after pressing the substitution button, the character avatar is still counting down the seconds. At this time, yolo recognition may fail.
                    await Task.Delay(TimeSpan.FromSeconds(1.1 - delaySinceLastPressIndex));
                }
                    
                CombatScenes? scenes = null;
                try 
                {
                    scenes = RunnerContext.Instance.TrySyncCombatScenesSilent(_runtime, _config);
                    if (scenes != null && scenes.CheckTeamInitialized())
                    {
                        var avatars = scenes.GetAvatars();
                        
                        if (avatars.Count >= 1)
                        {
                            var newTeamNames = avatars.Select(a => a.Name).ToArray();
                            
                            // Detect whether the team configuration has changed
                            bool teamChanged = false;
                            for (int i = 0; i < 4; i++)
                            {
                                string newName = i < newTeamNames.Length ? newTeamNames[i] : string.Empty;
                                if (_lastTeamAvatarNames[i] != newName)
                                {
                                    teamChanged = true;
                                    break;
                                }
                            }
                            
                            lock (_stateLock)
                            {
                                if (teamChanged)
                                {
                                    bool wasFullTeam = _lastTeamAvatarNames.All(n => !string.IsNullOrEmpty(n));
                                    bool isNowFullTeam = newTeamNames.Length == 4;
                                    bool isFullTeam = wasFullTeam && isNowFullTeam;
                                    if (isFullTeam)
                                    {
                                        _logger.LogInformation("[SkillCD] 队伍配置变化: {OldTeam} -> {NewTeam}",
                                            string.Join(",", _lastTeamAvatarNames),
                                            string.Join(",", newTeamNames));
                                    }
                                    
                                    for (int i = 0; i < 4; i++)
                                    {
                                        _cds[i] = 0;
                                        _lastSetTime[i] = DateTime.MinValue;
                                    }
                                    _lastActiveIndex = -1;
                                }
                                
                                SyncAvatarInfo(avatars.ToList());
                                
                                for (int i = 0; i < 4; i++)
                                {
                                    _lastTeamAvatarNames[i] = i < newTeamNames.Length ? newTeamNames[i] : string.Empty;
                                }
                            }
                        }
                        else
                        {
                            lock (_stateLock)
                            {
                                // Synchronization fails/clears UI when no one is around, but retains data
                                for (int i = 0; i < 4; i++)
                                {
                                    _teamAvatarNames[i] = string.Empty;
                                    _teamIndexRects[i] = default;
                                }
                            }
                        }
                    }
                    else
                    {
                        lock (_stateLock)
                        {
                            for (int i = 0; i < 4; i++)
                            {
                                _teamAvatarNames[i] = string.Empty;
                                _teamIndexRects[i] = default;
                            }
                        }
                    }
                }
                finally
                {
                    scenes?.Dispose();
                    lock (_stateLock)
                    {
                        _isSyncingTeam = false; // Regardless of success or failure, synchronization ends and rendering is allowed.
                    }
                }
            });
        }

        // The scene enters the buffering period and waits for the UI to stabilize.
        if ((now - _contextEnterTime).TotalSeconds < 0.5)
        {
            return;
        }

        // Monitor elemental combat skill (E) key physical input
        var elementalSkillKey = (int)_config
            .KeyBindingsConfig.ElementalSkill.ToVK();

        short eKeyState = User32.GetAsyncKeyState(elementalSkillKey);
        bool isEDown = (eKeyState & 0x8000) != 0;
        if (isEDown && !_prevEKey) _lastEKeyPress = now;
        _prevEKey = isEDown;

        // Monitor substitution operations (numeric keys 1-4)
        int pressedIndex = -1;
        for (int i = 0; i < 4; i++)
        {
            short keyState = User32.GetAsyncKeyState((int)(User32.VK.VK_1 + (byte)i));
            bool isDown = (keyState & 0x8000) != 0;
            if (isDown && !_prevKeys[i]) pressedIndex = i;
            _prevKeys[i] = isDown;
            _lastPressIndexTime = DateTime.Now;
        }

        if (_lastImage != null)
        {
            if (pressedIndex != -1)
            {
                ImageRegion frameToUse = _penultimateImage ?? _lastImage;
                if (frameToUse != null)
                {
                    HandleActionTrigger(frameToUse, pressedIndex);
                }
            }

            if (_prevEKey && _config.SkillCdConfig.TriggerOnSkillUse)
            {
                ImageRegion frameToUse = _penultimateImage ?? _lastImage;
                if (frameToUse != null)
                {
                    HandleActionTrigger(frameToUse, pressedIndex);
                }
            }
        }

        // Update framebuffer queue
        _penultimateImage?.Dispose();
        _penultimateImage = _lastImage; // Move the previous frame to the penultimate frame
        
        // Record the current frame as the previous frame (deep copy to avoid being disposed when current is used up)
        _lastImage = new ImageRegion(
            content.CaptureRectArea.SrcMat.Clone(),
            content.CaptureRectArea.X,
            content.CaptureRectArea.Y
        );

        UpdateOverlay(drawingBoard);
    }

    /// <summary>
    /// Synchronize character basic data
    /// </summary>
    private void SyncAvatarInfo(List<Avatar> avatars)
    {
        for (int i = 0; i < 4; i++)
        {
            if (i < avatars.Count)
            {
                _teamAvatarNames[i] = avatars[i].Name;
                _teamIndexRects[i] = avatars[i].IndexRect;
            }
            else
            {
                _teamAvatarNames[i] = string.Empty;
                _teamIndexRects[i] = default;
            }
        }
    }

    /// <summary>
    /// Handle CD recording when switching characters by pressing a key
    /// </summary>
    private void HandleActionTrigger(ImageRegion frame, int pressedTarget)
    {
        int activeIdx = IdentifyActiveIndex(frame, new AvatarActiveCheckContext());
        if (activeIdx <= 0) return;

        int slot = activeIdx - 1;
        
        // CD recording the characters who were cut away
        if (slot != pressedTarget)
        {
            double ocrVal = RecognizeSkillCd(frame);
            if (ocrVal > 0)
            {
                _cds[slot] = ocrVal;
                _lastSetTime[slot] = DateTime.Now;
                
                // Record protection
                _lastSwitchFromSlot = slot;
                _lastSwitchTime = DateTime.Now;
            }
            else
            {
                // OCR recognition failed, trying to find out
                bool justUsedE = (DateTime.Now - _lastEKeyPress).TotalSeconds < 1.1;
                bool isVisualReady = Bv.IsSkillReady(frame, activeIdx, false);

                if (isVisualReady)
                {
                    if (justUsedE)
                    {
                        ApplyFallbackCd(slot);
                    }
                    else if (_cds[slot] > 0)
                    {
                         // Keep original CD
                    }
                    else
                    {
                        _cds[slot] = 0;
                    }
                }
                else
                {
                    if (justUsedE)
                    {
                        ApplyFallbackCd(slot);
                    }
                }
            }
        }
        
        // Update the currently active character index (do not clear the CD, let the timer continue to run)
        _lastActiveIndex = pressedTarget + 1;
    }

    /// <summary>
    /// Detect currently active characters and synchronize skill status
    /// </summary>
    private void CheckAndSyncActiveStatus(ImageRegion frame)
    {
        int activeIdx = IdentifyActiveIndex(frame, _activeCheckContext);
        if (activeIdx > 0)
        {
            // int slot = activeIdx - 1;
            //
            // // Update the currently active character index (switching characters does not clear the CD)
            // if (_lastActiveIndex != activeIdx)
            // {
            //     _lastActiveIndex = activeIdx;
            // }
            //
            // // Check whether the skill is ready, and return it to zero if it is ready.
            // //Additional protection: no detection during the cooldown period
            // bool isInSwitchProtect = (slot == _lastSwitchFromSlot) && (DateTime.Now - _lastSwitchTime).TotalSeconds < 1.0;
            //
            // if (activeIdx == slot + 1 && !isInSwitchProtect)
            // {
            //     bool isReady = Bv.IsSkillReady(frame, activeIdx, false);
            //     if (isReady)
            //     {
            //         //Default logic: When the skill is recognized as ready, the current timer will not be cleared
            //         // Prevent the counter from being misjudged as Ready due to full-screen occlusion when using the ultimate move, thereby erroneously clearing the counter.
            //         // Let the countdown run out naturally
            //     }
            // }
            _lastActiveIndex = activeIdx;
        }
    }

    /// <summary>
    /// Get the CD value in custom rules
    /// Return value:
    /// - double value: hit rule, should be forced to set to this value
    /// - null: The rule is not hit, and the default logic is used
    /// </summary>
    private double? GetCustomCdRule(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;

        var config = ParseCustomCdConfig();
        if (config.TryGetValue(name, out var val))
        {
            // If the user only writes the name but not the value, try to read the default configuration.
            if (!val.HasValue)
            {
                if (DefaultAutoFightConfig.CombatAvatarMap.TryGetValue(name, out var info))
                {
                    return info.SkillCd;
                }
                return 0; // Name matching but no default configuration is treated as 0
            }
            return val.Value;
        }
        return null;
    }

    /// <summary>
    /// Apply role cooldown
    /// </summary>
    private void ApplyFallbackCd(int slot)
    {
        var name = _teamAvatarNames[slot];
        
        // 1. Prioritize custom rules
        double? customRule = GetCustomCdRule(name);
        if (customRule.HasValue)
        {
            _cds[slot] = customRule.Value;
            _lastSetTime[slot] = DateTime.Now;
            return;
        }

        // 2. Keep everything under wraps by default
        if (!string.IsNullOrEmpty(name) && DefaultAutoFightConfig.CombatAvatarMap.TryGetValue(name, out var info))
        {
            _cds[slot] = info.SkillCd;
            _lastSetTime[slot] = DateTime.Now;
        }
        else
        {
            _cds[slot] = 0;
        }
    }

    private Dictionary<string, double?> ParseCustomCdConfig()
    {
        var result = new Dictionary<string, double?>();
        var list = _config.SkillCdConfig.CustomCdList;
        
        if (list == null) return result;

        foreach (var item in list)
        {
            if (!string.IsNullOrWhiteSpace(item.RoleName))
            {
                if (!result.ContainsKey(item.RoleName))
                {
                    result[item.RoleName] = item.CdValue;
                }
            }
        }
        return result;
    }
    private int IdentifyActiveIndex(ImageRegion region, AvatarActiveCheckContext context)
    {
        var validRects = _teamIndexRects.Any(r => r != default)
            ? _teamIndexRects.Where(r => r != default).ToArray()
            : AutoFightAssets.Get(region).AvatarIndexRectList.ToArray();

        return PartyAvatarSideIndexHelper.GetAvatarIndexIsActiveWithContext(region, validRects, context);
    }

    private double RecognizeSkillCd(ImageRegion image)
    {
        try
        {
            var eCdRect = AutoFightAssets.Get(image).ECooldownRect;
            using var crop = image.DeriveCrop(eCdRect);
            var roi = crop.SrcMat;
            using var whiteMask = new Mat();
            Cv2.InRange(roi, new Scalar(230, 230, 230), new Scalar(255, 255, 255), whiteMask);
            var text = OcrFactory.Paddle.OcrWithoutDetector(whiteMask);
            if (string.IsNullOrWhiteSpace(text)) return 0;
            var match = Regex.Match(text, @"\d+(\.\d+)?");
            if (match.Success && double.TryParse(match.Value, out var val))
            {
                // Subtract two frames of time as compensation
                int intervalMs = _config.TriggerInterval;
                double compensation = (intervalMs * 2) / 1000.0;
                val -= compensation;

                return (val > 0 && val < 60) ? val : 0;
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "[SkillCD] OCR识别CD失败");
        }
        return 0;
    }

    /// <summary>
    /// Update UI layer rendering
    /// </summary>
    private void UpdateOverlay(IMaskWindowDrawingBoard drawingBoard)
    {
        if (_isSyncingTeam)
        {
            drawingBoard.Clear(OverlayKey);
            return;
        }

        // Check if there is enough character information (must be exactly 4 people)
        int validAvatarCount = _teamAvatarNames.Count(n => !string.IsNullOrEmpty(n));
        // _logger.LogDebug("[SkillCD] UpdateOverlay: Number of valid roles={Count}, Names={Names}", validAvatarCount, string.Join(",", _teamAvatarNames));

        if (validAvatarCount != 4)
        {
            // Not 4 people, make sure to clear (Clear will not trigger redraw when the group does not exist)
            drawingBoard.Clear(OverlayKey);
            return;
        }

        var slotCds = new double?[4];
        for (int i = 0; i < 4; i++)
        {
            if (!string.IsNullOrEmpty(_teamAvatarNames[i]))
            {
                slotCds[i] = _cds[i];
            }
        }

        var slots = _progressTracker.Track(slotCds, GetKnownSkillCd);
        SkillCdOverlayRenderer.Update(_runtime, drawingBoard, OverlayKey, slots);
    }

    /// <summary>
    /// The known combat skill cooldown time of the slot character: custom rules first, followed by default configuration, used as the total time of the progress bar
    /// </summary>
    private double? GetKnownSkillCd(int slot)
    {
        var name = _teamAvatarNames[slot];
        var customRule = GetCustomCdRule(name);
        if (customRule is > 0)
        {
            return customRule;
        }

        return !string.IsNullOrEmpty(name) && DefaultAutoFightConfig.CombatAvatarMap.TryGetValue(name, out var info)
            ? info.SkillCd
            : null;
    }
}
