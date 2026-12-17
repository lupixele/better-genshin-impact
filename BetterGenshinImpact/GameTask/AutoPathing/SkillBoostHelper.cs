using BetterGenshinImpact.Core.Input;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.Core.Recognition.OpenCv;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.AutoFight;
using BetterGenshinImpact.GameTask.AutoFight.Assets;
using BetterGenshinImpact.GameTask.AutoFight.Model;
using BetterGenshinImpact.GameTask.AutoFight.Script;
using BetterGenshinImpact.GameTask.AutoPathing.Model;
using BetterGenshinImpact.GameTask.AutoPathing.Model.Enum;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Model;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Service;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.AutoPathing;

/// <summary>
/// Character skills speed up the rush logic (Mavica, Varesa, Xinonen, Xianyun, Sandone, Chaska/Ifa, Wanderer, Falga, Yelan)
/// </summary>
public partial class PathExecutor
{
    private class HurryOnState
    {
        public bool SprintMouseLogo = true;
        public bool PendingApproach = true;
        public bool? RunToDash = false;
        public int MavikaSlopeCount;
        public int ClimbLogo;
        public int RotationStableCount;
        public bool FlyingState;
        public int WandererFlightCheckCount;
        /// <summary>
        /// The remaining distance from the last time Varesa's E was cast. NaN = E has not been placed in this paragraph.
        /// </summary>
        public double VaresaLastSkillDistance = double.NaN;
        /// <summary>
        /// Whether the pink night soul bar has been observed after this E. See → sprinting; then the bar disappears → a run is completed.
        /// It is used to distinguish between "the night soul is exhausted" and "the E has just been released and the UI has not yet drawn the bar", so as to avoid putting down a section immediately after casting.
        /// </summary>
        public bool VaresaNightsoulSeen;
        /// <summary>
        /// Has the current dash been prompted with "Both stages of charging are cooling down" to avoid flushing the same log every frame when there is no charging.
        /// </summary>
        public bool VaresaNoChargeLogged;
        /// <summary>
        /// The number of attempts to switch positions during this approach segment. The switch will be given up after continuous failures reach the upper limit to avoid getting stuck on the route.
        /// </summary>
        public int VaresaWalkSwitchAttempts;
    }
    // Switch the character blacklist on the go to prevent the night soul transfer from being triggered after killing someone.
    private static readonly HashSet<string> HurryOnBlacklist = ["Mavica", "Xinonen", "Varesa", "Sitrali", "ifa", "Chaska", "Marani", "Kinic"];

    /// <summary>
    /// The minimum activation distance for Varesa's skill Rush (in-game distance unit). If the remaining distance of the road section is lower than this value, Night Soul Dash will not be entered.
    /// Return the general logic and use normal speed to approach and brake - Night Soul Dash has a long inertia sliding distance, and you will overshoot if you use skills on short sections.
    /// </summary>
    private const double HurryOnMinEntryDistance = 50;

    /// <summary>
    /// Frame interval of rush heartbeat log. It turns out that one message is generated every 5 frames. When the Varesa frame length is about 400ms, one message is generated every 2 seconds. The log noise is too large;
    /// Slow it down to 25 frames (about 10 seconds), retaining only the minimum information of "still on the way and how much is left".
    /// </summary>
    private const int HurryOnLogFrameInterval = 25;

    /// <summary>
    /// The minimum interval (ms) between Varesa E's casts, only for anti-shake protection.
    /// The actual rhythm of the two sections of E is determined by the night soul bar (whether there is pink filling): the bar is on = the dash has not ended, the bar disappears = the bar is down before returning to normal running.
    /// </summary>
    private const int VaresaSkillIntervalMs = 500;

    /// <summary>
    /// The turning angle threshold (degrees) of each character in the continuous rush mode.
    /// When the path steering angle ≥ the threshold of the character, it is regarded as a sharp turn. Get off the vehicle in advance and approach on foot to prevent overshooting.
    /// Characters not explicitly listed use the default value of 120° (almost only turning around before getting off).
    /// </summary>
    private static readonly Dictionary<string, double> TurnAngleThresholds = new()
    {
        { "sandonie", 45 },
        { "Chaska", 45 },
        { "ifa", 45 },
        { "wanderer", 45 },
        { "Mavica", 60 },
        { "Xianyun", 120 },
        { "Xinonen", 120 },
        { "Falga", 120 },
        { "night orchid", 120 },
    };

    private string _hurryOnAvatar = "";
    private DateTime _lastJumpFlyTime = DateTime.MinValue;
    private bool _jumpFlySafetyPending;
    private DateTime _lastMavikaBoardTime = DateTime.MinValue;
    /// <summary>
    /// The number of sprint jumps (Mavica) that has been performed after getting on the car this time, reset when getting on the car
    /// </summary>
    private int _mavikaSprintJumpCount;
    private DateTime _lastSkillCheckTime = DateTime.MinValue;
    private DateTime _lastVaresaSkillTime = DateTime.MinValue;
    private DateTime _lastLandingTime = DateTime.MinValue;

    /// <summary>
    /// The lower pixel limit that Night Soul Bar does appear to be. Taking a low value is only used to confirm that "the rushing bar in this section has been drawn."
    /// This avoids misjudgment of the empty bar as "the segment has been run" when the first segment E is just cast and the UI has not been refreshed and the second segment is immediately double-clicked.
    /// </summary>
    private const int VaresaNightsoulSeenPixels = 100;

    /// <summary>
    /// When the bar fill drops below this number of pixels, a section of E can be placed. It is full of about 1400~1800 pixels, and 800 is about half consumed.
    /// At this time, joining the second section can connect the two dashes together without wasting the second section as soon as it is cast.
    /// </summary>
    private const int VaresaNextSkillPixels = 800;

    /// <summary>
    /// The physical strength value recognized in the previous frame is used for cross-frame fallback. Initial value is 240.
    /// </summary>
    private int _lastStamina = 240;
    private int _lastWaypointIndex = -1;
    private readonly List<int> _staminaHistory = new(50);
    private DateTime _lastSandroneSkillTime = DateTime.MinValue;
    /// <summary>
    /// The start time of this flight (exclusively for Yelan) is used to judge the flight timeout and exit.
    /// </summary>
    private DateTime _lastFlyStartTime = DateTime.MinValue;
    /// <summary>
    /// The distance of the previous frame in flight (exclusively for Yelan), used to detect flight lag (the distance change in 2 consecutive frames does not exceed 8)
    /// </summary>
    private double _lastFlyDistance;
    /// <summary>
    /// The number of consecutive frames with no obvious change in distance during flight (exclusively for Yelan)
    /// </summary>
    private int _flyStillFrames;
    /// <summary>
    /// The next time Falga can cast E (null means it can be cast), is set to 2 seconds after casting E
    /// </summary>
    private DateTime? _falgaNextCheckTime;

    /// <summary>
    /// Get the walking target serial number: the priority walking position (MainAvatarIndex), otherwise exclude the character himself + blacklist, and take the valid character with the highest serial number.
    /// If there is no legal role after exclusion, ignore the blacklist and try again.
    /// Returns "1"/"2"/"3"/"4" and will not return null.
    /// </summary>
    private string GetSwitchToWalkIndex()
    {
        // The first step: priority walking position (MainAvatarIndex), still need to exclude the character himself and the blacklist
        // mainIdx needs to be within the range of the actual number of people in the team (AvatarCount) to prevent out-of-bounds SelectAvatar from throwing an exception
        if (!string.IsNullOrEmpty(PartyConfig.MainAvatarIndex)
            && int.TryParse(PartyConfig.MainAvatarIndex, out var mainIdx)
            && mainIdx >= 1
            && _combatScenes != null
            && mainIdx <= _combatScenes.AvatarCount)
        {
            var mainAvatar = _combatScenes?.SelectAvatar(mainIdx);
            if (mainAvatar != null
                && mainAvatar.Name != _hurryOnAvatar
                && !HurryOnBlacklist.Contains(mainAvatar.Name))
            {
                return mainIdx.ToString();
            }
        }

        // Both rounds of traversal use the actual number of people in the team as the upper limit to prevent SelectAvatar(int) from throwing an exception when i > AvatarCount
        var avatarCount = _combatScenes?.AvatarCount ?? 0;
        for (var i = 1; i <= avatarCount; i++)
        {
            var avatar = _combatScenes?.SelectAvatar(i);
            if (avatar == null) continue;
            if (avatar.Name == _hurryOnAvatar) continue;
            if (HurryOnBlacklist.Contains(avatar.Name)) continue;
            return i.ToString();
        }

        for (var i = 1; i <= avatarCount; i++)
        {
            var avatar = _combatScenes?.SelectAvatar(i);
            if (avatar == null) continue;
            if (avatar.Name == _hurryOnAvatar) continue;
            return i.ToString();
        }

        var currentIdx = _combatScenes?.SelectAvatar(_hurryOnAvatar)?.Index ?? 1;
        return ((currentIdx % 4) + 1).ToString();
    }

    private async Task SwitchToHurryAvatarAsync(ImageRegion screen2, Avatar avatar, double distance, int num, CancellationToken ct)
    {
        if (Bv.GetMotionStatus(screen2) != MotionStatus.Fly)
        {
            await SwitchAvatar(avatar.Index.ToString());
        }

        if (num % HurryOnLogFrameInterval == 0)
        {
            Logger.LogInformation("Automatically rush:{t} Rush...{t2}", avatar.Name, Math.Round(distance));
        }
    }

    /// <summary>
    /// Rushing logic: handles role-specific rushing, approaching node detection, accidental flight prevention, etc.
    /// Called before the main loop's general movement logic.
    /// </summary>
    /// <returns>true = skip this general movement logic (continue); false = continue to execute the general movement logic </returns>
    private async Task<bool> ExecuteHurryOnAsync(
        WaypointForTrack waypoint,
        WaypointForTrack? nextWaypoint,
        double distance,
        double? nextDistance,
        bool isPoint,
        Avatar? avatar,
        ImageRegion screen2,
        int num,
        HurryOnState state,
        List<string>? disabledAvatars)
    {
        if (avatar == null) return false;

        if (disabledAvatars is { Count: > 0 } && disabledAvatars.Contains(avatar.Name))
            return false;

        if (SwimmingConfirm(screen2))
        {
            return false;
        }

        // The rush logic is only triggered on the Run/Dash section and is not processed on the Fly section.
        // The end point (nextWaypoint == null) is not subject to this restriction and needs to enter the character branch to execute the approach to get off.
        if (nextWaypoint != null
            && waypoint?.MoveMode != MoveModeEnum.Run.Code
            && waypoint?.MoveMode != MoveModeEnum.Dash.Code)
            return false;

        // Logger.LogInformation("[Debug on the go] ExecuteHurryOnAsync: avatar={a}, dist={d}, nextDist={nd}, moveMode={m}, type={t}, num={n}, pending={pa}",
        //     avatar.Name, Math.Round(distance, 1), nextDistance, waypoint?.MoveMode, waypoint?.Type, num, state.PendingApproach);

        double interval = PartyConfig.MwkJumpFlyIntervalSeconds > 0 ? PartyConfig.MwkJumpFlyIntervalSeconds : 1;

        switch (avatar.Name)
        {
            case "Mavica":
                if (CurWaypoint.Item1 != _lastWaypointIndex)
                {
                    _jumpFlySafetyPending = false;
                    _lastWaypointIndex = CurWaypoint.Item1;
                }

                //When conditions are met, try to get on the bus
                if (distance > PartyConfig.Distance)
                {
                    await SwitchToHurryAvatarAsync(screen2, avatar, distance, num, ct);

                    var boardIconState = GetMavikaESkillIconState(screen2);
                    // Built-in cooling: Mavica cannot get on/off again for about 1 second after getting on/off the vehicle, which has nothing to do with the E skill cooling (relaxed to 2 seconds of anti-shake)
                    if ((DateTime.UtcNow - _lastMavikaBoardTime).TotalSeconds >= 2 && boardIconState is 1 or 2)
                    {
                        _lastMavikaBoardTime = DateTime.UtcNow;
                        InputHub.Foreground.SimulateAction(GIActions.ElementalSkill);
                        await _runtime.Delay(200, ct);
                        InputHub.Foreground.SimulateAction(GIActions.ElementalSkill);
                        await _runtime.Delay(300, ct);
                        InputHub.Foreground.SimulateAction(GIActions.ElementalSkill);
                        await _runtime.Delay(300, ct);

                        // E skill CD tracking: only skill renewal (state 1) triggers update, getting in the car (state 2) does not trigger
                        // The sprint and jump count is also reset only when the skill is renewed (state 1), but not reset when getting into the car (state 2).
                        if (boardIconState == 1)
                        {
                            await ReadEskillCdAsync("Mavica");
                            _mavikaSprintJumpCount = 0;
                        }

                        // After getting on the bus, the current frame will not jump out and the jump judgment will continue.
                    }
                }

                // Icon detection is skipped within 2 seconds after getting on the car (the icon is unstable during the getting on/off the car action), and is shared by jumping/riding/disabling sprinting.
                var justBoarded = (DateTime.UtcNow - _lastMavikaBoardTime).TotalSeconds < 2;
                // Lazy acquisition of the icon status of this frame: only calculated once when used for the first time (screen2 is not updated, the result is the same after repeated calls), shared by jumping/riding/disabled sprinting
                int? iconState = null;
                int GetMavikaIconState() => iconState ??= GetMavikaESkillIconState(screen2);

                //When conditions are met, try to jump
                if (PartyConfig.MwkJumpFlyEnabled
                    && distance > PartyConfig.MwkJumpFlyDistance
                    && state.RotationStableCount >= 1)
                {
                    // During the non-exemption period, only the icon of getting off the vehicle (3) can jump; state 4 (E available) is covered by the exemption of just getting on the vehicle, and no additional OCR judgment is required.
                    if (!justBoarded && GetMavikaIconState() != 3)
                    {
                        return false;
                    }

                    if ((DateTime.UtcNow - _lastJumpFlyTime).TotalSeconds < interval)
                    {
                        return true;
                    }

                    Logger.LogInformation("Automatically rush: Mavica jumps and rushes. The distance to the next node is {d}", Math.Round(distance));
                    // Sprint and jump: after getting on the car, jump several times before (the count is less than the configured value) and the distance is far enough, click sprint to accelerate before jumping.
                    if (_mavikaSprintJumpCount < PartyConfig.MwkJumpFlySprintCount
                        && distance > PartyConfig.MwkJumpFlyDistance * 1.3)
                    {
                        InputHub.Foreground.SimulateAction(GIActions.SprintMouse);
                        await _runtime.Delay(100, ct);
                        _mavikaSprintJumpCount++;
                    }
                    InputHub.Foreground.SimulateAction(GIActions.Jump);
                    await _runtime.Delay(150, ct);
                    InputHub.Foreground.SimulateAction(GIActions.Jump);
                    await _runtime.Delay(100, ct);
                    InputHub.Foreground.SimulateAction(GIActions.Jump);
                    await _runtime.Delay(10, ct);
                    InputHub.Foreground.SimulateAction(GIActions.Jump);
                    await _runtime.Delay(150, ct);
                    _lastJumpFlyTime = DateTime.UtcNow;
                    _jumpFlySafetyPending = true;

                    using var jumpCheckRegion = _runtime.CaptureToRectArea();
                    if (Bv.GetMotionStatus(jumpCheckRegion) == MotionStatus.Fly)
                    {
                        InputHub.Foreground.SimulateAction(GIActions.NormalAttack);
                        await _runtime.Delay(300, ct);
                        for (int i = 0; i < 5; i++)
                        {
                            using var retryRegion = _runtime.CaptureToRectArea();
                            if (Bv.GetMotionStatus(retryRegion) == MotionStatus.Fly)
                            {
                                InputHub.Foreground.SimulateAction(GIActions.NormalAttack);
                                await _runtime.Delay(300, ct);
                            }
                            else break;
                        }
                        return false;
                    }

                    if (SpaceAtSecondPlaceExist(state))
                    {
                        InputHub.Foreground.SimulateAction(GIActions.Jump);
                    }

                    return true;
                }

                // Try to get off when you should get off. After successfully getting off (PendingApproach=false), there will be no repeated detection in this waypoint.
                var mwkShouldApproach = ShouldApproach(distance, nextDistance, waypoint, nextWaypoint, avatar.Name);

                // Safe landing: only arrive here if no jump is performed in this frame (the jump block has returned)
                // After jumping, you may still be in the air after the interval has elapsed. You must first attack and land before continuing the subsequent logic (you cannot perform dismounting/cutting people while in the air) and avoid falling injuries.
                // Place it before approach processing to ensure that you can land first when approaching quickly after jumping; if you have successfully dismounted (PendingApproach=false), you will no longer perform basic attacks.
                // When the conditions for disembarking (mwkShouldApproach) have been met, a safe landing basic attack will be performed even if the jump interval has not yet reached, ensuring that you land first when approaching the node.
                if (_lastJumpFlyTime != DateTime.MinValue
                    && _jumpFlySafetyPending
                    && state.PendingApproach
                    && ((DateTime.UtcNow - _lastJumpFlyTime).TotalSeconds > interval
                        || (mwkShouldApproach && state.PendingApproach)))
                {
                    InputHub.Foreground.SimulateAction(GIActions.NormalAttack);
                    Logger.LogInformation("Automatically rush: Mavica landed safely. The distance to the next node is {d}", Math.Round(distance));
                    // After normal attack, tap the space once to interrupt the back shake.
                    await _runtime.Delay(50, ct);
                    InputHub.Foreground.SimulateAction(GIActions.Jump);
                    _jumpFlySafetyPending = false;
                }

                if (mwkShouldApproach && state.PendingApproach)
                {
                    if (PartyConfig.SwitchToWalkEnabled)
                    {
                        // Cut people off and get off: No need to detect the icon, directly switch to the walking character
                        InputHub.ReleaseAll();
                        var nextIdx = GetSwitchToWalkIndex();
                        Logger.LogInformation("Automatically rush: Mavica approaches the node and cuts off people walking {t}", nextIdx);
                        var nextAvatar = await SwitchAvatar(nextIdx);
                        // The alighting is considered successful only when the cut is successful. If it fails, the PendingApproach is retained for retry in subsequent frames.
                        if (nextAvatar != null)
                        {
                            state.PendingApproach = false;
                            _jumpFlySafetyPending = false;
                        }
                    }
                    else
                    {
                        // Press E to get off: Continuous detection, release the key and execute the get off only when the icon is getting off (3)
                        var approachIconState = GetMavikaESkillIconState(screen2);
                        if (approachIconState == 3 && Bv.GetMotionStatus(screen2) != MotionStatus.Fly)
                        {
                            InputHub.ReleaseAll();
                            Logger.LogInformation("Automatically rush: Mavica approaches the node, gets off the car and walks");
                            InputHub.Foreground.SimulateAction(GIActions.ElementalSkill);
                            await _runtime.Delay(100, ct);
                            InputHub.Foreground.SimulateAction(GIActions.ElementalSkill);
                            await _runtime.Delay(50, ct);
                        }
                        // When the icon 1/2 (continue skills/get on the bus) is detected, it is considered that the vehicle is successfully disembarked.
                        if (approachIconState is 1 or 2)
                        {
                            state.PendingApproach = false;
                            _jumpFlySafetyPending = false;
                        }
                    }
                    return false;
                }

                // First determine that the distance meets the riding conditions to avoid unnecessary reading of cooling; within 2 seconds of getting on the bus or getting off the icon (3), it is considered to be on the bus
                if (distance > PartyConfig.Distance
                    && (justBoarded || GetMavikaIconState() == 3))
                {
                    if (Bv.GetMotionStatus(screen2) == MotionStatus.Climb)
                    {
                        InputHub.Foreground.SimulateAction(GIActions.Drop);
                        await _runtime.Delay(500, ct);
                        InputHub.Foreground.SimulateAction(GIActions.NormalAttack);
                    }

                    var pos = screen2.SrcMat.At<Vec3b>(1012, 1574);
                    var pos2 = screen2.SrcMat.At<Vec3b>(1006, 1608);
                    var pos3 = screen2.SrcMat.At<Vec3b>(1028, 1584);
                    // RGB Euclidean distance between the two endpoints of the flight/taxi/climb status indicator
                    // < 15 → The indicator disappears → Mavic is stuck on flat ground (not in the air/sliding/climbing state)
                    var slopeDiff = Math.Sqrt(
                        Math.Pow(pos.Item0 - pos2.Item0, 2) +
                        Math.Pow(pos.Item1 - pos2.Item1, 2) +
                        Math.Pow(pos.Item2 - pos2.Item2, 2)
                    );
                    // The indicator disappears (slopeDiff < 15) → On flat ground, if the E skill icon is white at this time, it is judged to be in the air
                    // Press normal attack to perform a falling attack and land quickly.
                    if (slopeDiff < 15)
                    {
                        if (pos3.Item0 >= 250 && pos3.Item1 >= 250 && pos3.Item2 >= 250)
                        {
                            state.MavikaSlopeCount++;
                            // Logger.LogInformation("[Debugging on the go] Mavika air detection trigger: slopeDiff={sd}, count={c}", Math.Round(slopeDiff, 1), state.MavikaSlopeCount);
                            if (state.MavikaSlopeCount > 5 && avatar.IsActive(screen2))
                            {
                                if (nextWaypoint?.MoveMode != MoveModeEnum.Fly.Code)
                                    InputHub.Foreground.SimulateAction(GIActions.NormalAttack);
                                state.MavikaSlopeCount = 0;
                                Logger.LogInformation("Automatically rush: switch close to the node {t}...-h {t2}", "", waypoint?.MoveMode);
                            }
                        }
                    }

                }

                // Mavica's logic at the end: When disabling sprinting is checked, skip the general movement logic of this frame in the car (within 2 seconds after getting in the car or getting off the icon) to disable sprinting.
                if (PartyConfig.MwkDisableSprintEnabled
                    && (justBoarded || GetMavikaIconState() == 3))
                {
                    // The general movement logic may have set the sprint key to KeyDown before (Run section). Release it once here to prevent continuous sprinting after getting in the car from consuming night soul points.
                    InputHub.Foreground.SimulateAction(GIActions.SprintMouse, KeyType.KeyUp);
                    return true;
                }

                break;

            case "Varesa":
                if (state.PendingApproach)
                {
                    var shouldApproach = ShouldApproach(distance, nextDistance, waypoint, nextWaypoint, avatar.Name);

                    if (shouldApproach)
                    {
                        InputHub.ReleaseAll();
                        if (PartyConfig.SwitchToWalkEnabled)
                        {
                            var nextIdx = GetSwitchToWalkIndex();
                            Logger.LogInformation("Automatically rush: Varesa approaches the node and cuts off people walking {t}", nextIdx);
                            state.VaresaWalkSwitchAttempts++;
                            var nextAvatar = await SwitchAvatar(nextIdx);
                            if (nextAvatar != null)
                            {
                                // The approach state ends only when the person is successfully cut. If it fails, the PendingApproach is retained and retried in the next frame (consistent with Mavica).
                                state.PendingApproach = false;
                            }
                            else if (state.VaresaWalkSwitchAttempts >= 3)
                            {
                                // Continuous failure reaches the upper limit: give up the cutting position, retain the current character and return the general logic to continue on the road to avoid getting stuck on the route.
                                state.PendingApproach = false;
                                Logger.LogWarning("Automatically rush on the road: Varesa fails to switch to walking position {n} times in a row, gives up switching and continues on the road.",
                                    state.VaresaWalkSwitchAttempts);
                            }
                        }
                        else
                        {
                            state.PendingApproach = false;
                            var approachEOnCd = await AutoFightSkill.AvatarSkillAsync(_runtime, Logger, avatar, false, 2, ct);
                            if (approachEOnCd)
                            {
                                InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
                                await _runtime.Delay(300, ct);
                            }

                            // If you are still gliding when approaching a node, your falling attack will quickly land on the waypoint.
                            // Prevent slipping over the head; the falling state is read as Normal and cannot be distinguished from the ground. You can just fall to the ground naturally without any treatment.
                            if (Bv.GetMotionStatus(screen2) == MotionStatus.Fly)
                            {
                                Logger.LogInformation("Automatically rush: Varesa is gliding when approaching the node and lands safely.");
                                await SafeLanding(ct);
                            }
                        }
                        return false;
                    }
                }

                // When there is a jump action ahead (current or next waypoint), disable the skill and rush:
                // There is a high probability of taking off during the jump section. Varessa's E Night Soul State/Sprint will interfere with the normal take-off.
                // And this branch will force the road section to be Run, which will swallow the jump action of the Jump section.
                if (waypoint?.MoveMode == MoveModeEnum.Jump.Code
                    || nextWaypoint?.MoveMode == MoveModeEnum.Jump.Code)
                {
                    return true;
                }

                // Road guard: Only use skills to rush on the Run/Dash road section.
                // The entrance's segment filtering passes the end point (nextWaypoint == null), and "fly segment + end" means
                // There is a cliff/high altitude ahead, so you need to go to the edge, jump off and fly away - at this time, using E Night Soul Dash will directly rush off the cliff and fall to death.
                // And forcing MoveMode=Run will destroy the takeoff processing of the fly section.
                if (waypoint?.MoveMode != MoveModeEnum.Run.Code
                    && waypoint?.MoveMode != MoveModeEnum.Dash.Code)
                {
                    return false;
                }

                // The skill of rushing is only enabled when the road section is long enough: Night Soul sprints at a speed of about 17m/s. After releasing the key, it will slow down by coasting.
                // Gliding distance up to 15m+. If long pressing E is still triggered at a short distance (such as a short circuit section of 46m),
                // The inertia when braking will directly rush through the waypoint (actual measurement rushed into the river on the Aru Village route, log 13:58:49 dist=46.1 skill rush → 13:58:55 swimming).
                // Therefore, if you are within 50 meters away from the waypoint, you will no longer enter the skill to rush. You will return to the general logic and finish the run at normal speed and brake normally.
                if (distance > Math.Max(PartyConfig.Distance, HurryOnMinEntryDistance))
                {
                    await SwitchToHurryAvatarAsync(screen2, avatar, distance, num, ct);

                    waypoint.MoveMode = MoveModeEnum.Run.Code;

                    await _runtime.Delay(300, ct);
                    // How far an E can run is determined by the Night Soul value: the pink Night Soul bar is fully filled = still in the Night Soul dash, continue running;
                    // The padding drops below VaresaNextSkillPixels = this section is almost consumed before continuing to the second section E.
                    // Reuse the screenshot of this frame without taking additional screenshots; being able to enter this block itself shows that there is still distance (distance > 50 threshold).
                    var nsPixels = CountVaresaNightsoulPixels(screen2);
                    if (nsPixels >= VaresaNightsoulSeenPixels)
                    {
                        state.VaresaNightsoulSeen = true;
                    }

                    // State machine: E has never been released -> play the first paragraph; seen the night soul bar and the fill dropped below VaresaNextSkillPixels -> play the second paragraph;
                    // Let go of E but the bar never appears (UI not drawn yet/recognition failed) -> do nothing, avoid double-clicking the second segment right after casting.
                    var neverCast = double.IsNaN(state.VaresaLastSkillDistance);
                    var dashEnded = state.VaresaNightsoulSeen && nsPixels < VaresaNextSkillPixels;
                    var canDecide = (neverCast || dashEnded)
                        && (DateTime.UtcNow - _lastVaresaSkillTime).TotalMilliseconds >= VaresaSkillIntervalMs;
                    // Only take screenshots to count cyan charging points when you need to decide "whether to release E"; neither take screenshots nor perform connected domain recognition during sprinting.
                    if (canDecide)
                    {
                        // Varesa E has two stages of charging: judging by the cyan diamond points above the icon, without using the white connected field OCR
                        //(The charging number/night spirit icon will make it misjudge).
                        var charges = CountVaresaECharges();
                        if (charges > 0)
                        {
                            _lastVaresaSkillTime = DateTime.UtcNow;
                            InputHub.Foreground.SimulateAction(GIActions.ElementalSkill, KeyType.KeyDown);
                            await _runtime.Delay(300, ct);
                            InputHub.Foreground.SimulateAction(GIActions.ElementalSkill, KeyType.KeyUp);
                            await _runtime.Delay(200, ct);
                            avatar.LastSkillTime = DateTime.UtcNow;
                            state.VaresaLastSkillDistance = distance;
                            state.VaresaNightsoulSeen = false; // Wait for the next night soul bar to appear, and then press the 800 threshold to judge the next segment.
                            state.VaresaNoChargeLogged = false;
                            Logger.LogInformation("Automatically rush: Varesha casts Night Soul Rush, remaining {d}, available charge {n}",
                                Math.Round(distance), charges);
                            // Night Soul Sprint itself provides acceleration, no additional SprintMouse clicks are required.
                        }
                        else if (!state.VaresaNoChargeLogged)
                        {
                            state.VaresaNoChargeLogged = true;
                            Logger.LogDebug("Automatically rush: Varesa's night soul bar has been consumed (pixel {px}), but both charges are cooling down, so continue running", nsPixels);
                        }
                    }
                }

                return true;

            case "Xinonen":
                if (state.PendingApproach)
                {
                    var shouldApproach = ShouldApproach(distance, nextDistance, waypoint, nextWaypoint, avatar.Name);

                    if (shouldApproach)
                    {
                        InputHub.ReleaseAll();
                        // Logger.LogInformation("[Debugging on the go] Xinuoning trigger proximity: dist={d}, spaceExist={s}",
                        //     Math.Round(distance, 1), SpaceAtSecondPlaceExist(state));
                        state.PendingApproach = false;
                        if (PartyConfig.SwitchToWalkEnabled)
                        {
                            var nextIdx = GetSwitchToWalkIndex();
                            Logger.LogInformation("Automatically rush on the road: Xi Nuoning approaches the node and cuts off people walking {t}", nextIdx);
                            Task.Run(async () =>
                            {
                                await SwitchAvatar(nextIdx);
                            }, ct);
                        }
                        else if (SpaceAtSecondPlaceExist(state))
                        {
                            Logger.LogInformation("Automatically rush: Xinuoning approaches the node and turns off the rush state of the E skill");
                            var retries = 0;
                            while (SpaceAtSecondPlaceExist(state) && retries < 10)
                            {
                                InputHub.Foreground.SimulateAction(GIActions.ElementalSkill);
                                await _runtime.Delay(100, ct);
                                retries++;
                            }
                        }
                        return false;
                    }
                }

                if (distance > PartyConfig.Distance
                    && (waypoint?.MoveMode == MoveModeEnum.Run.Code || waypoint?.MoveMode == MoveModeEnum.Dash.Code))
                {
                    await SwitchToHurryAvatarAsync(screen2, avatar, distance, num, ct);

                    if ((DateTime.UtcNow - _lastSkillCheckTime).TotalSeconds < 1)
                        return false;
                    _lastSkillCheckTime = DateTime.UtcNow;

                    if (!SpaceAtSecondPlaceExist(state))
                    {
                        var cd = await ReadEskillCdAsync("Xinonen");
                        if (cd <= 0)
                        {
                            // Logger.LogInformation("[Debugging on the road] Xi Nuoning activates E skills: spaceExist=false, cd={cd}", cd);
                            InputHub.Foreground.SimulateAction(GIActions.ElementalSkill);
                            await _runtime.Delay(200, ct);
                            avatar.LastSkillTime = DateTime.UtcNow;
                        }
                    }

                    return false;
                }

                break;

            case "Xianyun":
            {
                if (distance > PartyConfig.Distance
                    && (waypoint?.MoveMode == MoveModeEnum.Run.Code || waypoint?.MoveMode == MoveModeEnum.Dash.Code))
                {
                    await SwitchToHurryAvatarAsync(screen2, avatar, distance, num, ct);

                    // C1 Xianyun has E available twice, so try to cast it directly; pressing the key when E is unavailable has no side effects and does not require OCR to detect CD.
                    // Use non-blocking time intervals (reuse _lastJumpFlyTime, similar to Vulcan jump) to avoid being unable to turn during blocking
                    if (state.RotationStableCount >= 1
                        && (DateTime.UtcNow - _lastJumpFlyTime).TotalSeconds >= interval / 2.0)
                    {
                        InputHub.Foreground.SimulateAction(GIActions.ElementalSkill);
                        _lastJumpFlyTime = DateTime.UtcNow;
                        return false;
                    }

                    return false;
                }
                break;
            }

            case "sandonie":
                try
                {
                    // Step 1: State synchronization — reconcile FlyingState with the actual game state every time you enter
                    //    FlyingState=true but the actual skill has ended → active landing
                    //    FlyingState=false but the actual skill has taken effect → synchronized state
                    if (state.FlyingState && !DashAtSecondPlaceExist())
                    {
                        state.FlyingState = false;
                        _lastSandroneSkillTime = DateTime.UtcNow;
                        await SafeLanding(ct);
                        Logger.LogInformation("Automatically rush: Sandonne's skills are exhausted and he lands safely");
                        return false;
                    }
                    if (!state.FlyingState && DashAtSecondPlaceExist())
                    {
                        state.FlyingState = true;
                    }

                    // Step 2: Less than the stopping distance → get off the car actively
                    if (state.FlyingState && distance < PartyConfig.ApproachStopDistance)
                    {
                        var shouldApproach = ShouldApproach(distance, nextDistance, waypoint, nextWaypoint, avatar.Name);
                        if (shouldApproach)
                        {
                            InputHub.ReleaseAll();
                            state.FlyingState = false;
                            var retries = 0;
                            while (DashAtSecondPlaceExist() && retries < 10)
                            {
                                InputHub.Foreground.SimulateAction(GIActions.NormalAttack);
                                await _runtime.Delay(50, ct);
                                retries++;
                            }
                            await _runtime.Delay(150, ct);
                            await SafeLanding(ct);
                            Logger.LogInformation("Automatically rushing: Sandonne approaches the node");
                            return false;
                        }
                    }

                    // Step 3: Greater than the enabling distance and not getting on the bus → Try to get on the bus
                    if (!state.FlyingState
                        && distance > PartyConfig.Distance
                        && (waypoint?.MoveMode == MoveModeEnum.Run.Code || waypoint?.MoveMode == MoveModeEnum.Dash.Code))
                    {
                        await SwitchToHurryAvatarAsync(screen2, avatar, distance, num, ct);

                        if (!DashAtSecondPlaceExist())
                        {
                            if ((DateTime.UtcNow - _lastSandroneSkillTime).TotalSeconds >= 1)
                            {
                                var sandroneCd = await ReadEskillCdAsync("sandonie");
                                if (sandroneCd <= 0)
                                {
                                    InputHub.Foreground.SimulateAction(GIActions.ElementalSkill);
                                    await _runtime.Delay(150, ct);
                                    if (DashAtSecondPlaceExist())
                                    {
                                        _lastSandroneSkillTime = DateTime.UtcNow;
                                        state.FlyingState = true;
                                    }
                                    else
                                    {
                                        await SafeLanding(ct);
                                        _lastSandroneSkillTime = DateTime.UtcNow;
                                    }
                                }
                            }
                        }

                        return false;
                    }

                    // Step 4: Already in the car: When the physical strength is < 120, it will float purely (Sandogne's skills will take the place of walking), otherwise it will walk/sprint normally.
                    if (state.FlyingState)
                    {
                        if (nextWaypoint?.MoveMode == MoveModeEnum.Fly.Code)
                        {
                            return true;
                        }
                        else if (DetectStamina() < 120)
                        {
                            return true;
                        }
                        else
                        {
                            return false;
                        }
                    }
                    else
                    {
                        return false;
                    }
                }
                catch (Exception e) when (e is not RetryException
                    and not RetryNoCountException
                    and not NormalEndException
                    and not HandledException
                    and not OperationCanceledException)
                {
                    Logger.LogError(e, $"[{avatar.Name}] 赶路逻辑异常");
                    return false;
                }

                break;

            case "Chaska":
            case "ifa":
                try
                {
                    if (state.PendingApproach)
                    {
                        var shouldApproach = ShouldApproach(distance, nextDistance, waypoint, nextWaypoint, avatar.Name);

                        if (shouldApproach)
                        {
                            InputHub.ReleaseAll();
                            // Logger.LogInformation("[Debugging on the go] {name} triggers proximity: dist={d}, flying={f}, spaceExist={s}",
                            //     avatar.Name, Math.Round(distance, 1), state.FlyingState, SpaceAtSecondPlaceExist(state));
                            state.PendingApproach = false;
                            // Check both the state field and the live pixel to make sure the end point (new HurryOnState, FlyingState=false) can also get off
                            if (state.FlyingState || SpaceAtSecondPlaceExist(state))
                            {
                                if (SpaceAtSecondPlaceExist(state))
                                {
                                    Logger.LogInformation($"Automatically rush: {avatar.Name} Approach the node and turn off the flight state");
                                    InputHub.Foreground.SimulateAction(GIActions.ElementalSkill, KeyType.KeyDown);
                                    for (var retries = 0; retries < 20; retries++)
                                    {
                                        await _runtime.Delay(100, ct);
                                        var cd = await ReadEskillCdAsync(avatar.Name);
                                        if (cd > 0)
                                        {
                                            break;
                                        }
                                    }
                                    InputHub.Foreground.SimulateAction(GIActions.ElementalSkill, KeyType.KeyUp);
                                }
                                state.FlyingState = false;
                            }
                            return false;
                        }
                    }

                    if (state.FlyingState)
                    {
                        if ((DateTime.UtcNow - _lastSkillCheckTime).TotalSeconds < 0.5)
                            return true;
                        _lastSkillCheckTime = DateTime.UtcNow;

                        if (!SpaceAtSecondPlaceExist(state))
                        {
                            state.FlyingState = false;
                            _lastLandingTime = DateTime.UtcNow;
                            Logger.LogInformation($"Automatically rush on the road: {avatar.Name}Flight ends");
                            await SafeLanding(ct);
                            return false;
                        }
                        return true;
                    }

                    if (distance > PartyConfig.Distance
                        && (waypoint?.MoveMode == MoveModeEnum.Run.Code || waypoint?.MoveMode == MoveModeEnum.Dash.Code))
                    {
                        await SwitchToHurryAvatarAsync(screen2, avatar, distance, num, ct);

                        if ((DateTime.UtcNow - _lastSkillCheckTime).TotalSeconds < 0.5)
                            return false;
                        _lastSkillCheckTime = DateTime.UtcNow;

                        if (state.RotationStableCount >= 1)
                        {
                            if ((DateTime.UtcNow - _lastLandingTime).TotalSeconds < 3)
                                return false;

                            var cd = await ReadEskillCdAsync(avatar.Name);
                            if (cd <= 0)
                            {
                                // Logger.LogInformation("[Debugging on the go] {name} Start flight: dist={d}, rotStable={rs}, cd={cd}",
                                //     avatar.Name, Math.Round(distance, 1), state.RotationStableCount, cd);
                                InputHub.Foreground.SimulateAction(GIActions.ElementalSkill, KeyType.KeyUp);
                                await _runtime.Delay(50, ct);
                                InputHub.Foreground.SimulateAction(GIActions.ElementalSkill);
                                await _runtime.Delay(100, ct);
                                InputHub.Foreground.SimulateAction(GIActions.SprintMouse, KeyType.KeyDown);

                                avatar.LastSkillTime = DateTime.UtcNow;
                                state.FlyingState = true;
                                Logger.LogInformation($"Automatically rush: {avatar.Name}Start flight");
                                return true;
                            }
                        }

                        return false;
                    }
                }
                catch (Exception e) when (e is not RetryException
                    and not RetryNoCountException
                    and not NormalEndException
                    and not HandledException
                    and not OperationCanceledException)
                {
                    Logger.LogError(e, $"[{avatar.Name}] 赶路逻辑异常");
                    state.FlyingState = false;
                    return false;
                }

                break;

            case "wanderer":
                if (state.PendingApproach)
                {
                    var shouldApproach = ShouldApproach(distance, nextDistance, waypoint, nextWaypoint, avatar.Name);

                    if (shouldApproach)
                    {
                        InputHub.ReleaseAll();
                        // Logger.LogInformation("[Debugging on the go] Wanderer trigger proximity: dist={d}, flying={f}, spaceExist={s}",
                        //     Math.Round(distance, 1), state.FlyingState, SpaceAtSecondPlaceExist(state));
                        state.PendingApproach = false;
                        // Check both the state field and the live pixel to make sure the end point (new HurryOnState, FlyingState=false) can also get off
                        if (state.FlyingState || SpaceAtSecondPlaceExist(state))
                        {
                            if (SpaceAtSecondPlaceExist(state))
                            {
                                Logger.LogInformation("Automatically rush: The wanderer approaches the node and turns off the flight state");
                                InputHub.Foreground.SimulateAction(GIActions.ElementalSkill);
                                await SafeLanding(ct);
                            }
                            state.FlyingState = false;
                        }
                        return false;
                    }
                }

                if (state.FlyingState)
                {
                    if ((DateTime.UtcNow - _lastSkillCheckTime).TotalSeconds < 0.5)
                        return true;
                    _lastSkillCheckTime = DateTime.UtcNow;

                    if (!SpaceAtSecondPlaceExist(state))
                    {
                        state.FlyingState = false;
                        _lastLandingTime = DateTime.UtcNow;
                        Logger.LogInformation("Autonomous Rush: Wanderer Flight Ends");
                        await SafeLanding(ct);
                        return false;
                    }
                    InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyDown);
                    state.WandererFlightCheckCount++;
                    if (state.WandererFlightCheckCount % 3 == 0)
                        InputHub.Foreground.Mouse.MiddleButtonClick();
                    return true;
                }

                if (distance > PartyConfig.Distance
                    && (waypoint?.MoveMode == MoveModeEnum.Run.Code || waypoint?.MoveMode == MoveModeEnum.Dash.Code))
                {
                    await SwitchToHurryAvatarAsync(screen2, avatar, distance, num, ct);

                    if ((DateTime.UtcNow - _lastSkillCheckTime).TotalSeconds < 0.5)
                        return false;
                    _lastSkillCheckTime = DateTime.UtcNow;

                    if (state.RotationStableCount >= 1)
                    {
                        if ((DateTime.UtcNow - _lastLandingTime).TotalSeconds < 3)
                            return false;

                        var cd = await ReadEskillCdAsync("wanderer");
                        if (cd <= 0)
                        {
                            // Logger.LogInformation("[Debugging on the go] Wanderer starts flight: dist={d}, rotStable={rs}, cd={cd}",
                            //     Math.Round(distance, 1), state.RotationStableCount, cd);
                            InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
                            InputHub.Foreground.SimulateAction(GIActions.SprintMouse, KeyType.KeyUp);
                            await _runtime.Delay(50, ct);
                            InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyDown);
                            await _runtime.Delay(100, ct);
                            InputHub.Foreground.SimulateAction(GIActions.ElementalSkill);
                            await _runtime.Delay(50, ct);
                            InputHub.Foreground.SimulateAction(GIActions.SprintMouse, KeyType.KeyDown);

                            avatar.LastSkillTime = DateTime.UtcNow;
                            state.FlyingState = true;
                            Logger.LogInformation("On autopilot: Wanderer launches flight");
                            return true;
                        }
                    }

                    return false;
                }

                break;

            case "Falga":
            {
                if (distance > PartyConfig.Distance
                    && (waypoint?.MoveMode == MoveModeEnum.Run.Code || waypoint?.MoveMode == MoveModeEnum.Dash.Code))
                {
                    await SwitchToHurryAvatarAsync(screen2, avatar, distance, num, ct);

                    // When Falga is not present, E skill CD recognition is invalid and the test is skipped (test and record again after playing)
                    if (!avatar.IsActive(screen2))
                    {
                        return false;
                    }

                    // Non-blocking time interval: No more casting within 2 seconds after casting E (null means it can be cast)
                    if (_falgaNextCheckTime.HasValue && DateTime.UtcNow < _falgaNextCheckTime.Value)
                    {
                        return false;
                    }

                    // 0.5 second throttling to avoid frequent OCR
                    if ((DateTime.UtcNow - _lastSkillCheckTime).TotalSeconds < 0.5)
                        return false;
                    _lastSkillCheckTime = DateTime.UtcNow;

                    // Detect and record the CD normally (recognition results are recorded as they are, and if there are no recognition results, they are processed by cover-up logic)
                    var cd = await ReadEskillCdAsync("Falga");

                    // When the viewing angle is stable and the CD is ready, cast E (press and hold for 500ms, the internal try/finally guarantees that the button will be released when canceling), and record the long press of CD for 8 seconds directly after casting.
                    if (cd <= 0 && state.RotationStableCount >= 2)
                    {
                        Logger.LogInformation("Thunderous jump!");
                        await _runtime.SimulateHoldActionAsync(GIActions.ElementalSkill, 500, ct);
                        ESkillCdTracker.Record("Falga", 8);
                        _falgaNextCheckTime = DateTime.UtcNow.AddSeconds(2);
                        return false;
                    }

                    return false;
                }
                break;
            }

            case "night orchid":
            {
                try
                {
                    // 1. Approach processing: The distance is less than the approach distance and proximity is required → Exit the rush (click to jump)
                    if (state.PendingApproach)
                    {
                        var shouldApproach = ShouldApproach(distance, nextDistance, waypoint, nextWaypoint, avatar.Name);

                        if (shouldApproach)
                        {
                            InputHub.ReleaseAll();
                            state.PendingApproach = false;
                            if (state.FlyingState)
                            {
                                state.FlyingState = false;
                                _lastLandingTime = DateTime.UtcNow;
                                Logger.LogInformation("Automatically rush: Yelan approaches the node and exits the rush");
                                InputHub.Foreground.SimulateAction(GIActions.Jump); // Type 1: Click to jump
                            }
                            return false;
                        }
                    }

                    // In a hurry
                    if (state.FlyingState)
                    {
                        // 0.5 second throttling to avoid frequent OCR
                        if ((DateTime.UtcNow - _lastSkillCheckTime).TotalSeconds < 0.5)
                            return true;
                        _lastSkillCheckTime = DateTime.UtcNow;

                        // 2. Recognize the CD (the skill ends and enters the cooldown) → Exit the rush (do not click to jump)
                        // Exit without OCR recognition within 1.5 seconds after entering flight to avoid misjudgment of OCR at startup and resulting in erroneous exit.
                        if ((DateTime.UtcNow - _lastFlyStartTime).TotalSeconds >= 1.5)
                        {
                            var cd = await ReadEskillCdAsync("night orchid");
                            if (cd > 0)
                            {
                                state.FlyingState = false;
                                _lastLandingTime = DateTime.UtcNow;
                                Logger.LogInformation("Automatically rush on the road: Ye Lan’s skill CD appears, and the rush on the road ends");
                                return false;
                            }
                        }

                        // 3. Timeout exceeds 5 seconds → Exit (click to jump)
                        if ((DateTime.UtcNow - _lastFlyStartTime).TotalSeconds >= 5)
                        {
                            state.FlyingState = false;
                            _lastLandingTime = DateTime.UtcNow;
                            Logger.LogInformation("Automatically rush on the road: Yelan times out and exits the rush.");
                            InputHub.Foreground.SimulateAction(GIActions.Jump); // Type 3: Click to jump
                            return false;
                        }

                        // 4. The distance change does not exceed 8 for 2 consecutive frames (stuck) → exit and rush (click to jump)
                        if (Math.Abs(distance - _lastFlyDistance) <= 8)
                        {
                            _flyStillFrames++;
                        }
                        else
                        {
                            _flyStillFrames = 0;
                        }
                        _lastFlyDistance = distance;

                        if (_flyStillFrames >= 2)
                        {
                            state.FlyingState = false;
                            _lastLandingTime = DateTime.UtcNow;
                            Logger.LogInformation("Automatically rush on the road: Yelan Caton, exit the rush");
                            InputHub.Foreground.SimulateAction(GIActions.Jump); // Type 4: Click to jump
                            return false;
                        }

                        return true;
                    }

                    // 2. Entering flight: long press E for 300ms when the distance is greater than the driving distance and the E skill CD recognition has no results (available).
                    if (distance > PartyConfig.Distance
                        && (waypoint?.MoveMode == MoveModeEnum.Run.Code || waypoint?.MoveMode == MoveModeEnum.Dash.Code))
                    {
                        await SwitchToHurryAvatarAsync(screen2, avatar, distance, num, ct);

                        if (!avatar.IsActive(screen2))
                        {
                            return false;
                        }

                        // 0.5 second throttling to avoid frequent OCR
                        if ((DateTime.UtcNow - _lastSkillCheckTime).TotalSeconds < 0.5)
                            return false;
                        _lastSkillCheckTime = DateTime.UtcNow;

                        var cd = await ReadEskillCdAsync("night orchid");
                        // Skills available: OCR has no CD, or the skill slot has available highlight color #00DCFA (OCR is not the only judgment)
                        var skillReady = cd <= 0 || secondESkillAvailable();
                        if (skillReady && state.RotationStableCount >= 1
                            && (DateTime.UtcNow - _lastLandingTime).TotalSeconds >= 2)
                        {
                            Logger.LogInformation("Automatically rush on the road: Yelan starts to rush on the road");
                            await _runtime.SimulateHoldActionAsync(GIActions.ElementalSkill, 300, ct);
                            state.FlyingState = true;
                            _lastFlyStartTime = DateTime.UtcNow;
                            _lastFlyDistance = distance;
                            _flyStillFrames = 0;
                            return true;
                        }

                        return false;
                    }
                }
                catch (Exception e) when (e is not RetryException
                    and not RetryNoCountException
                    and not NormalEndException
                    and not HandledException
                    and not OperationCanceledException)
                {
                    Logger.LogError(e, $"[{avatar.Name}] 赶路逻辑异常");
                    state.FlyingState = false;
                    return false;
                }
                break;
            }

            default:
                break;
        }

        if ((waypoint?.MoveMode == MoveModeEnum.Fly.Code && PartyConfig.TravelMode == "Continuously rushing"
                || waypoint?.Action == ActionEnum.StopFlying.Code
                || waypoint?.MoveMode == MoveModeEnum.Dash.Code)
            && distance > 4)
        {
            var isClimb = Bv.GetMotionStatus(screen2) == MotionStatus.Climb;
            if (isClimb && state.ClimbLogo < 2 && waypoint.MoveMode != MoveModeEnum.Climb.Code)
            {
                await _runtime.Delay(1000, ct);
                InputHub.Foreground.SimulateAction(GIActions.Drop);
                await _runtime.Delay(500, ct);
                state.ClimbLogo++;
            }
        }

        return false;
    }

    /// <summary>
    /// Mavica's E skill icon status recognition threshold (the score must be strictly greater than this value to be considered a match to prevent misjudgment by the empty model)
    /// </summary>
    private const double MavikaESkillIconThreshold = 0.5;

    /// <summary>
    /// Mavica's E skill icon status model: 1=continue skill
    /// Feature model data is exported by the training tool (Indicator-Continued Skills.json)
    /// </summary>
    private static readonly FeatureScorerExportData MavikaESkillContinueModel = new()
    {
        Features =
        {
            new FeatureScorerItem
            {
                Type = "F2", Channel = "V", X = 1676, Y = 971, W = 2, H = 2,
                IsCircular = false, Range = 1, RefVal = 0.9824, Weight = 0.8834,
                RefHist = [0.0277, 0, 0, 0, 0, 0, 0.0114, 0.9609],
                ProbTable = [0, 0, 0, 0.0001, 0.0002, 0.0007, 0.0018, 0.0049, 0.0133, 0.0355, 0.0908, 0.2136, 0.4247, 0.6674, 0.8451, 0.9368, 0.9758, 0.991, 0.9967, 0.9988, 0.9995]
            },
            new FeatureScorerItem
            {
                Type = "F2", Channel = "S", X = 1691, Y = 988, W = 2, H = 2,
                IsCircular = false, Range = 1, RefVal = 0.9954, Weight = 0.879,
                RefHist = [0, 0.0052, 0.9827, 0.012, 0, 0, 0, 0],
                ProbTable = [0, 0, 0, 0, 0, 0, 0, 0.0001, 0.0002, 0.0005, 0.0013, 0.0036, 0.0096, 0.0258, 0.0671, 0.1635, 0.347, 0.5909, 0.797, 0.9143, 0.9667]
            },
            new FeatureScorerItem
            {
                Type = "F2", Channel = "V", X = 1692, Y = 988, W = 2, H = 2,
                IsCircular = false, Range = 1, RefVal = 0.9796, Weight = 0.8914,
                RefHist = [0, 0.0203, 0.9703, 0.0094, 0, 0, 0, 0],
                ProbTable = [0, 0.0001, 0.0003, 0.0009, 0.0024, 0.0064, 0.0171, 0.0452, 0.114, 0.2591, 0.4873, 0.7209, 0.8754, 0.9502, 0.9811, 0.993, 0.9974, 0.999, 0.9996, 0.9999, 1]
            },
            new FeatureScorerItem
            {
                Type = "F2", Channel = "V", X = 1728, Y = 990, W = 3, H = 2,
                IsCircular = false, Range = 1, RefVal = 0.9995, Weight = 0.9179,
                RefHist = [0, 0, 0, 0, 0.0011, 0.9916, 0.0068, 0.0005],
                ProbTable = [0, 0, 0, 0, 0, 0, 0, 0.0001, 0.0003, 0.0007, 0.0019, 0.0052, 0.0141, 0.0375, 0.0957, 0.2234, 0.4388, 0.68, 0.8524, 0.9401, 0.9771]
            },
        }
    };

    /// <summary>
    /// Mavica's E skill icon status model: 2=Get in the car
    /// Feature model data is exported by the training tool (metric-getting.json)
    /// </summary>
    private static readonly FeatureScorerExportData MavikaESkillBoardModel = new()
    {
        Features =
        {
            new FeatureScorerItem
            {
                Type = "F2", Channel = "V", X = 1685, Y = 962, W = 2, H = 2,
                IsCircular = false, Range = 1, RefVal = 0.9923, Weight = 0.8962,
                RefHist = [0, 0, 0, 0.0019, 0.9895, 0.0085, 0, 0],
                ProbTable = [0, 0, 0, 0, 0.0001, 0.0002, 0.0004, 0.0012, 0.0032, 0.0086, 0.023, 0.0601, 0.148, 0.3208, 0.5622, 0.7773, 0.9046, 0.9627, 0.9859, 0.9948, 0.9981]
            },
            new FeatureScorerItem
            {
                Type = "F2", Channel = "S", X = 1694, Y = 974, W = 2, H = 2,
                IsCircular = false, Range = 1, RefVal = 0.9914, Weight = 0.8569,
                RefHist = [0, 0, 0.0149, 0.9851, 0, 0, 0, 0],
                ProbTable = [0, 0, 0, 0, 0, 0.0001, 0.0002, 0.0006, 0.0017, 0.0046, 0.0125, 0.0333, 0.0855, 0.2027, 0.4087, 0.6527, 0.8363, 0.9328, 0.9742, 0.9903, 0.9964]
            },
            new FeatureScorerItem
            {
                Type = "F2", Channel = "S", X = 1710, Y = 992, W = 2, H = 2,
                IsCircular = false, Range = 1, RefVal = 0.9884, Weight = 0.8708,
                RefHist = [0, 0, 0, 0, 0.009, 0.9751, 0.0159, 0],
                ProbTable = [0, 0, 0, 0.0001, 0.0003, 0.0009, 0.0026, 0.0069, 0.0187, 0.0491, 0.1231, 0.2763, 0.5092, 0.7383, 0.8846, 0.9542, 0.9827, 0.9935, 0.9976, 0.9991, 0.9997]
            },
            new FeatureScorerItem
            {
                Type = "F2", Channel = "V", X = 1712, Y = 993, W = 2, H = 3,
                IsCircular = false, Range = 1, RefVal = 0.9942, Weight = 0.8852,
                RefHist = [0, 0, 0, 0.0006, 0.0014, 0.9909, 0.0071, 0],
                ProbTable = [0, 0, 0, 0, 0, 0, 0.0001, 0.0003, 0.0008, 0.0021, 0.0056, 0.0151, 0.0401, 0.1019, 0.2357, 0.456, 0.695, 0.861, 0.9439, 0.9786, 0.992]
            },
            new FeatureScorerItem
            {
                Type = "F2", Channel = "V", X = 1717, Y = 1011, W = 2, H = 2,
                IsCircular = false, Range = 1, RefVal = 0.9934, Weight = 0.8908,
                RefHist = [0, 0, 0, 0, 0.008, 0.992, 0, 0],
                ProbTable = [0, 0, 0, 0, 0, 0.0001, 0.0002, 0.0006, 0.0015, 0.0042, 0.0113, 0.03, 0.0776, 0.1861, 0.3833, 0.6281, 0.8212, 0.9258, 0.9714, 0.9893, 0.996]
            },
        }
    };

    /// <summary>
    /// Mavica's E skill icon status model: 3=get off
    /// Feature model data is exported by the training tool (metric-get-off.json)
    /// </summary>
    private static readonly FeatureScorerExportData MavikaESkillDismountModel = new()
    {
        Features =
        {
            new FeatureScorerItem
            {
                Type = "F2", Channel = "V", X = 1697, Y = 966, W = 2, H = 2,
                IsCircular = false, Range = 1, RefVal = 0.9821, Weight = 0.8096,
                RefHist = [0, 0, 0.0062, 0.954, 0.0398, 0, 0, 0],
                ProbTable = [0, 0, 0, 0, 0.0001, 0.0001, 0.0004, 0.001, 0.0028, 0.0075, 0.02, 0.0526, 0.131, 0.2907, 0.527, 0.7518, 0.8917, 0.9572, 0.9838, 0.994, 0.9978]
            },
            new FeatureScorerItem
            {
                Type = "F2", Channel = "V", X = 1705, Y = 988, W = 2, H = 2,
                IsCircular = false, Range = 1, RefVal = 0.9913, Weight = 0.8934,
                RefHist = [0, 0, 0, 0, 0, 0, 0.0175, 0.9825],
                ProbTable = [0, 0, 0, 0, 0, 0, 0.0001, 0.0002, 0.0005, 0.0014, 0.0038, 0.0102, 0.0272, 0.0706, 0.1711, 0.3594, 0.604, 0.8057, 0.9185, 0.9684, 0.9881]
            },
            new FeatureScorerItem
            {
                Type = "F2", Channel = "V", X = 1706, Y = 991, W = 2, H = 2,
                IsCircular = false, Range = 1, RefVal = 0.9947, Weight = 0.8306,
                RefHist = [0, 0, 0, 0, 0, 0, 0.0222, 0.9778],
                ProbTable = [0, 0, 0, 0, 0, 0, 0, 0, 0.0001, 0.0003, 0.0008, 0.0022, 0.006, 0.0162, 0.0428, 0.1084, 0.2483, 0.4731, 0.7094, 0.869, 0.9475]
            },
        }
    };

    /// <summary>
    /// Identify the status of Mavica's E skill icon in the current frame.
    /// 1=continue skill icon, 2=get in the car icon, 3=get off the icon, 4=other/unknown.
    /// Score the three icon feature models separately, and take the one with the highest score that strictly exceeds the threshold as the current state.
    /// </summary>
    private int GetMavikaESkillIconState(ImageRegion screen)
    {
        try
        {
            var continueScore = ImageFeatureScorer.Score(MavikaESkillContinueModel, screen.SrcMat);
            var boardScore = ImageFeatureScorer.Score(MavikaESkillBoardModel, screen.SrcMat);
            var dismountScore = ImageFeatureScorer.Score(MavikaESkillDismountModel, screen.SrcMat);

            if (continueScore >= boardScore && continueScore >= dismountScore && continueScore > MavikaESkillIconThreshold)
            {
                return 1;
            }
            if (boardScore >= continueScore && boardScore >= dismountScore && boardScore > MavikaESkillIconThreshold)
            {
                return 2;
            }
            if (dismountScore >= continueScore && dismountScore >= boardScore && dismountScore > MavikaESkillIconThreshold)
            {
                return 3;
            }
            return 4;
        }
        catch (Exception e)
        {
            Logger.LogWarning("Mavica’s E skill icon status recognition error: {Message}", e.Message);
            return 4;
        }
    }

    /// <summary>
    /// Calculate the steering angle (degrees) formed by the previous node→current node→next node.
    /// Use GameX/GameY (Genshin Impact world coordinates) to ensure the coordinate system is consistent.
    /// </summary>
    private static double CalculateTurnAngle(WaypointForTrack? prev, WaypointForTrack curr, WaypointForTrack? next)
    {
        if (prev == null || next == null) return 0;

        double baX = curr.GameX - prev.GameX;
        double baY = curr.GameY - prev.GameY;
        double bcX = next.GameX - curr.GameX;
        double bcY = next.GameY - curr.GameY;

        double dot = baX * bcX + baY * bcY;
        double magBA = Math.Sqrt(baX * baX + baY * baY);
        double magBC = Math.Sqrt(bcX * bcX + bcY * bcY);

        if (magBA < 0.001 || magBC < 0.001) return 0;

        double cosAngle = dot / (magBA * magBC);
        cosAngle = Math.Clamp(cosAngle, -1.0, 1.0);

        return Math.Acos(cosAngle) * 180.0 / Math.PI;
    }

    /// <summary>
    /// Check whether the steering angle of the current path exceeds the character's threshold, if so, you should get off the vehicle early.
    /// </summary>
    private bool IsTurnTooSharp(WaypointForTrack waypoint, WaypointForTrack? nextWaypoint, string avatarName)
    {
        if (CurWaypoint.Item1 <= 0) return false;
        var prev = CurWaypoints.Item2[CurWaypoint.Item1 - 1];
        var angle = CalculateTurnAngle(prev, waypoint, nextWaypoint);
        var threshold = TurnAngleThresholds.GetValueOrDefault(avatarName, 120);
        return angle >= threshold;
    }

    private bool ShouldApproach(double distance, double? nextDistance, WaypointForTrack waypoint, WaypointForTrack? nextWaypoint, string avatarName)
    {
        var effectiveStopDist = Math.Min(PartyConfig.ApproachStopDistance, PartyConfig.Distance);

        // Directly use the stopping distance threshold in precise approach mode
        if (PartyConfig.TravelMode == "Accurate approach"
            && distance < effectiveStopDist)
        {
            return true;
        }

        if (PartyConfig.TravelMode == "Continuously rushing"                            // Continuous rush mode
            && distance < Math.Max(effectiveStopDist, 15)                   // Close enough to the current waypoint
            && (nextDistance < 25                                           // The next waypoint is also very close (dense area)
                || nextWaypoint?.Type == WaypointType.Target.Code           // Next is the target point
                || (nextWaypoint == null                                        // end node
                    || nextWaypoint?.Type == WaypointType.Teleport.Code)     // or transfer node
                || (nextWaypoint?.MoveMode != MoveModeEnum.Run.Code         // The next node is not Run/Dash
                    && nextWaypoint?.MoveMode != MoveModeEnum.Dash.Code)
                || waypoint?.Action == ActionEnum.Fight.Code                // It is currently a battle node
                || waypoint.Type == WaypointType.Target.Code                // Currently the target point
                || waypoint?.Action == ActionEnum.CombatScript.Code         // The current node has a simple strategy script
                || IsTurnTooSharp(waypoint, nextWaypoint, avatarName)))      // Path steering angle is too large
        {
            // Logger.LogInformation("[Debugging on the go] ShouldApproach continuous rush + special conditions: dist={d}, stopDist={s}, nextDist={nd}, nextType={nt}, waypointType={wt}",
            //     Math.Round(distance, 1), effectiveStopDist, nextDistance, nextWaypoint?.Type, waypoint?.Type);
            return true;
        }

        // Logger.LogInformation("[Debugging on the go] ShouldApproach is not triggered: dist={d}, stopDist={s}, travelMode={tm}, avatar={a}",
        //     Math.Round(distance, 1), effectiveStopDist, PartyConfig.TravelMode, avatarName);
        return false;
    }

    private int DetectStamina(ImageRegion? existingCapture = null)
    {
        // When entering a new node and the previous node was combat or teleportation, the physical strength will be reset to full value.
        if (CurWaypoint.Item1 != _lastWaypointIndex
            && CurWaypoint.Item1 > 0)
        {
            var prev = CurWaypoints.Item2[CurWaypoint.Item1 - 1];
            var isFightOrTeleport = prev.Type == WaypointType.Teleport.Code
                || prev.Action == ActionEnum.Fight.Code;
            if (isFightOrTeleport)
            {
                _lastStamina = 240;
                _lastWaypointIndex = CurWaypoint.Item1;
                RecordStaminaResult(240);
                return 240;
            }
        }

        var ownedCapture = existingCapture == null ? _runtime.CaptureToRectArea() : null;
        try
        {
            var ra = ownedCapture ?? existingCapture!;

            // Stamina bar area: 1000,430 - 1100,630 (1920×1080)
            using var crop = ra.DeriveCrop(1000, 430, 100, 200);

            // #FFC700 → BGR(0, 199, 255), exact match, no color difference
            using var mask = new Mat();
            Cv2.InRange(crop.SrcMat, new Scalar(0, 199, 255), new Scalar(0, 199, 255), mask);

            using var labels = new Mat();
            using var stats = new Mat();
            using var centroids = new Mat();

            var numLabels = Cv2.ConnectedComponentsWithStats(mask, labels, stats, centroids,
                connectivity: PixelConnectivity.Connectivity4, ltype: MatType.CV_32S);

            int totalArea = 0;
            for (int i = 1; i < numLabels; i++)
            {
                var area = stats.At<int>(i, 4); // CC_STAT_AREA = 4
                if (area >= 21)
                {
                    totalArea += area;
                }
            }

            if (totalArea > 0)
            {
                _lastStamina = totalArea;
                // Logger.LogInformation("INF physical strength identification: {Value}", totalArea);
                RecordStaminaResult(totalArea);
                return totalArea;
            }

            // No valid yellow connected domain → check historical trend force return value
            int forced;
            if (HasStaminaStreak(0, 20, 39))
                forced = 0;
            else if (HasStaminaStreak(240, 20, 39))
                forced = 240;
            else
                forced = _lastStamina > 120 ? 240 : 0;

            // Logger.LogInformation("INF physical strength identification: no valid area, last={Last}, forced={Forced}", _lastStamina, forced);
            RecordStaminaResult(forced);
            return forced;
        }
        finally
        {
            ownedCapture?.Dispose();
        }
    }

    /// <summary>
    /// Record the return value of physical strength recognition and retain the latest 50 times at most.
    /// </summary>
    private void RecordStaminaResult(int value)
    {
        _staminaHistory.Add(value);
        if (_staminaHistory.Count > 50)
        {
            _staminaHistory.RemoveRange(0, _staminaHistory.Count - 50);
        }
    }

    /// <summary>
    /// In the recent lookback history, check whether there are consecutive streakCount records equal to target.
    /// </summary>
    private bool HasStaminaStreak(int target, int streakCount, int lookback)
    {
        var count = _staminaHistory.Count;
        if (count < streakCount) return false;
        var start = Math.Max(0, count - lookback);
        var consecutive = 0;
        for (int i = start; i < count; i++)
        {
            if (_staminaHistory[i] == target)
            {
                consecutive++;
                if (consecutive >= streakCount) return true;
            }
            else
            {
                consecutive = 0;
            }
        }
        return false;
    }

    private bool DashAtSecondPlaceExist()
    {
        using var capture = _runtime.CaptureToRectArea();
        using var region = capture.DeriveCrop(1595, 1028, 9, 7);
        using var mask = OpenCvCommonHelper.Threshold(region.SrcMat,
            new Scalar(242, 223, 39), new Scalar(255, 233, 44));
        using var labels = new Mat();
        using var stats = new Mat();
        using var centroids = new Mat();

        var numLabels = Cv2.ConnectedComponentsWithStats(mask, labels, stats, centroids,
            connectivity: PixelConnectivity.Connectivity4, ltype: MatType.CV_32S);

        return numLabels > 1;
    }

    private bool SpaceAtSecondPlaceExist(HurryOnState state)
    {
        using var region = _runtime.CaptureToRectArea();
        var pixel = region.SrcMat.At<Vec3b>(1028, 1584);
        return pixel.Item0 >= 250 && pixel.Item1 >= 250 && pixel.Item2 >= 250;
    }

    /// <summary>
    /// Whether the second E skill slot is available: There is a #00DCFA (RGB 0,220,250) connected domain with an area ≥ 5 in the 11×11 area centered on the skill slot coordinate (1691,953) (1920×1080 basis)
    /// </summary>
    private bool secondESkillAvailable()
    {
        using var region = _runtime.CaptureToRectArea();
        // Reference AutoFightAssets: Based on 1920 width, scale the coordinates according to the actual capture width (not exceeding 1)
        var scale = Math.Min(region.Width / 1920d, 1d);
        // Skill slot center (1691,953) → 11×11 area upper left corner (1686,948)
        using var crop = region.DeriveCrop(
            (int)(1686 * scale), (int)(948 * scale),
            Math.Max(1, (int)(11 * scale)), Math.Max(1, (int)(11 * scale)));
        // Threshold internally first BGR2RGB, Scalar is RGB order: #00DCFA = R0,G220,B250
        return HasColoredBlob(crop.SrcMat, new Scalar(0, 210, 240), new Scalar(15, 235, 255), 5);
    }

    /// <summary>
    /// Varessa E's current charging points (0~2): There are up to two #00DCFA cyan diamond points above the skill icon. Press E once to consume one.
    /// Coordinates are based on 1920×1080, scaled by SystemInfo.AssetScale (covering DPI / window resolution differences),
    /// And anchor from the lower right corner of the screen to avoid offset from the upper left corner when scaling or scaling.
    /// </summary>
    private int CountVaresaECharges()
    {
        using var region = _runtime.CaptureToRectArea();
        var s = _runtime.SystemInfo.AssetScale;
        // The centers of the two charging points are approximately (1676,953) and (1691,953), each approximately 10px wide;
        // Take a horizontal bar (1666,944) 40×18 covering both, with the right edge 214 from the right side of the screen and the bottom edge 118 from the bottom.
        const int rightMargin1080 = 214;
        const int bottomMargin1080 = 118;
        const int width1080 = 40;
        const int height1080 = 18;

        var w = Math.Max(12, (int)Math.Round(width1080 * s));
        var h = Math.Max(8, (int)Math.Round(height1080 * s));
        var x = region.Width - (int)Math.Round(rightMargin1080 * s) - w;
        var y = region.Height - (int)Math.Round(bottomMargin1080 * s) - h;
        if (x < 0 || y < 0 || x + w > region.Width || y + h > region.Height)
        {
            return 0;
        }

        using var crop = region.DeriveCrop(x, y, w, h);
        // Threshold internally first BGR2RGB, Scalar is RGB order: #00DCFA = R0,G220,B250
        using var mask = OpenCvCommonHelper.Threshold(crop.SrcMat,
            new Scalar(0, 200, 225), new Scalar(30, 240, 255));
        using var labels = new Mat();
        using var stats = new Mat();
        using var centroids = new Mat();
        var numLabels = Cv2.ConnectedComponentsWithStats(mask, labels, stats, centroids,
            connectivity: PixelConnectivity.Connectivity4, ltype: MatType.CV_32S);
        // A single diamond is about 50 pixels, and the area is scaled by scale²; upper and lower limits filter anti-aliasing noise and icon highlight large blocks
        var minArea = Math.Max(3, (int)Math.Round(8 * s * s));
        var maxArea = Math.Max(60, (int)Math.Round(300 * s * s));
        var count = 0;
        for (var i = 1; i < numLabels && count < 2; i++)
        {
            var area = stats.At<int>(i, 4);
            if (area >= minArea && area <= maxArea) count++;
        }
        return count;
    }

    /// <summary>
    /// Count the number of pixels filling the pink Night Soul bar to the left of the center of the screen. Bar fully filled = still in Night Soul Rush;
    /// The filling decreases as the Night Soul value is consumed, and it falls below VaresaNextSkillPixels before proceeding to the next E.
    /// Coordinates are based on 1920×1080, anchored relative to the center of the screen (the character is fixed near the center), and scaled by AssetScale to fit the DPI/resolution.
    /// Reuse the existing screenshots of this frame in the main loop without taking additional screenshots.
    /// </summary>
    private int CountVaresaNightsoulPixels(ImageRegion screen)
    {
        var s = _runtime.SystemInfo.AssetScale;
        // Calibrated based on BGI's own screenshots: the night soul bar is a "(" shaped arc, which will drift up and down by about 60px as the character moves.
        // The measured vertical distribution is about y 420..660, the horizontal x 785..845, and the center is about (-134,-40) relative to the center of the screen.
        // ROI takes x=791..861, y=420..660: it completely covers the drift range vertically, and there is still a 9px margin between the right edge 861 and the pink color on the character (x870+);
        // Lateral drift is not widened to avoid counting characters; lateral drift is absorbed by the margin left by the 800 threshold itself.
        const int offsetX1080 = -134;
        const int offsetY1080 = 0;
        const int width1080 = 70;
        const int height1080 = 240;

        var w = Math.Max(20, (int)Math.Round(width1080 * s));
        var h = Math.Max(45, (int)Math.Round(height1080 * s));
        var x = (int)Math.Round(screen.Width / 2d + (offsetX1080 - width1080 / 2d) * s);
        var y = (int)Math.Round(screen.Height / 2d + (offsetY1080 - height1080 / 2d) * s);
        if (x < 0 || y < 0 || x + w > screen.Width || y + h > screen.Height)
        {
            return 0;
        }

        using var crop = screen.DeriveCrop(x, y, w, h);
        var mat = crop.SrcMat;
        // In the BGI chart, bright pinks are (240,208,208) and dark pinks (192,128,128). The common feature is that R is significantly higher than G.
        // Only writing the upper and lower limits per channel will include the light blue and white sky, yellow leaves, and beaches (the actual measured false positive in the sky area when there is no stripe is 153 pixels).
        // Even if the cause bar disappears, it will still be judged as "rushing", and the second E will never be triggered. Add the inter-channel color difference constraint according to the criteria during calibration.
        // Note that SrcMat is in BGR order: Item0=B / Item1=G / Item2=R.
        var pixels = 0;
        for (var row = 0; row < mat.Rows; row++)
        {
            for (var col = 0; col < mat.Cols; col++)
            {
                var c = mat.At<Vec3b>(row, col);
                var b = c.Item0;
                var g = c.Item1;
                var r = c.Item2;
                if (r >= 160 && g >= 80 && g <= 225 && b >= 95 && b <= 245
                    && r - g > 30 && b - g > -10)
                {
                    pixels++;
                }
            }
        }

        return pixels;
    }

    private async Task SafeLanding(CancellationToken ct)
    {
        await _runtime.Delay(250, ct);
        InputHub.Foreground.SimulateAction(GIActions.Jump);
        await _runtime.Delay(150, ct);

        using var screen = _runtime.CaptureToRectArea();
        var stamina = DetectStamina(screen);
        if (Bv.GetMotionStatus(screen) == MotionStatus.Fly
            || stamina == 0
            || stamina == 240)
        {
            InputHub.Foreground.SimulateAction(GIActions.NormalAttack);
            await _runtime.Delay(300, ct);
            for (int i = 0; i < 5; i++)
            {
                using var retryRegion = _runtime.CaptureToRectArea();
                if (Bv.GetMotionStatus(retryRegion) == MotionStatus.Fly)
                {
                    InputHub.Foreground.SimulateAction(GIActions.NormalAttack);
                    await _runtime.Delay(300, ct);
                }
                else break;
            }
        }
    }

    private static bool SwimmingConfirm(Region region)
    {
        var fullRegion = region.ToImageRegion();
        bool ownRegion = fullRegion != region;
        try
        {
            return HasColoredBlob(fullRegion, 1819, 1028, 9, 7,
                new Scalar(242, 223, 39), new Scalar(255, 233, 44), 4);
        }
        finally
        {
            if (ownRegion) fullRegion.Dispose();
        }
    }

    /// <summary>
    /// Check whether the current state is unavailable.
    /// Fontaine Underwater: The icons at (1500, 1031) are yellow, and (1380, 1031) have no yellow icons (used to distinguish them from Xinoning). Based on this, it is determined that the character is currently underwater;
    /// Possessed Dragon Soul/Axia: There is #FFCC32 orange connected domain (area greater than 4) nearby (832,1010).
    /// Ren Yicheng immediately thought that he could not use the road.
    /// </summary>
    private static bool CannotUseHurryConfirm(Region region)
    {
        var fullRegion = region.ToImageRegion();
        bool ownRegion = fullRegion != region;
        try
        {
            var underwater = HasColoredBlob(fullRegion, 1500, 1031, 9, 7, new Scalar(242, 223, 39), new Scalar(255, 233, 44), 4)
                && !HasColoredBlob(fullRegion, 1380, 1031, 9, 7, new Scalar(242, 223, 39), new Scalar(255, 233, 44), 4);
            var possessed = HasColoredBlob(fullRegion, 832, 1010, 9, 7, new Scalar(245, 194, 40), new Scalar(255, 214, 60), 5);
            return underwater || possessed;
        }
        finally
        {
            if (ownRegion) fullRegion.Dispose();
        }
    }

    /// <summary>
    /// Whether there is a connected region of the specified color with area ≥ <paramref name="minArea"/> within the region with the specified starting point coordinates and dimensions (convenience overload).
    /// <paramref name="lower"/>/<paramref name="upper"/> is the RGB sequence threshold (Threshold internally performs BGR2RGB first).
    /// </summary>
    private static bool HasColoredBlob(ImageRegion region, int x, int y, int w, int h, Scalar lower, Scalar upper, int minArea)
    {
        using var regionMat = region.DeriveCrop(x, y, w, h);
        return HasColoredBlob(regionMat.SrcMat, lower, upper, minArea);
    }

    /// <summary>
    /// Whether there is a connected domain of the specified color with area ≥ <paramref name="minArea"/> in the image.
    /// <paramref name="lower"/>/<paramref name="upper"/> is the RGB sequence threshold (Threshold internally performs BGR2RGB first).
    /// </summary>
    private static bool HasColoredBlob(Mat src, Scalar lower, Scalar upper, int minArea)
    {
        using var mask = OpenCvCommonHelper.Threshold(src, lower, upper);
        using var labels = new Mat();
        using var stats = new Mat();
        using var centroids = new Mat();

        var numLabels = Cv2.ConnectedComponentsWithStats(mask, labels, stats, centroids,
            connectivity: PixelConnectivity.Connectivity4, ltype: MatType.CV_32S);

        // Exclude isolated noise points smaller than minArea (CC_STAT_AREA = 4)
        for (int i = 1; i < numLabels; i++)
        {
            if (stats.At<int>(i, 4) >= minArea) return true;
        }
        return false;
    }

    /// <summary>
    /// Read the cooling down seconds of the specified character's E skill.
    /// When <paramref name="updateTracking"/> is true (default), the cooling tracking (Record + Digging) is also updated.
    /// It is only used to refresh the tracker after the skill is cast; for pure read judgment, please pass false to avoid side effects.
    /// </summary>
    private async Task<double> ReadEskillCdAsync(string avatarName, bool updateTracking = true)
    {
        using var cdRegion = _runtime.CaptureToRectArea();
        var eRa = cdRegion.DeriveCrop(AutoFightAssets.Get(cdRegion).ECooldownRect);
        using var eRaWhite = OpenCvCommonHelper.InRangeHsv(eRa.SrcMat, new Scalar(0, 0, 235), new Scalar(0, 25, 255));
        var text = OcrFactory.Paddle.OcrWithoutDetector(eRaWhite);
        var cd = StringUtils.TryParseDouble(text);
        // OCR often loses decimal points: for example, "0.3" is read as "03", and is processed as 0.x seconds.
        if (text != null && text.Length == 2 && text[0] == '0' && char.IsAsciiDigit(text[1]))
        {
            cd = (text[1] - '0') / 10.0;
        }
        if (updateTracking)
        {
            ESkillCdTracker.Record(avatarName, cd);
            if (cd <= 0)
            {
                ESkillCdTracker.ApplyFallback(avatarName, log: false);
            }
        }
        return cd;
    }

    /// <summary>
    /// Try to implement rush skill logic (including rotation stability tracking, node type filtering)
    /// </summary>
    /// <returns>true indicates that the rush logic has been processed and the main loop should continue</returns>
    private async Task<bool> TryHurryOnAsync(double diff, WaypointForTrack waypoint, double distance, ImageRegion screen, int num, HurryOnState hurryOnState)
    {
        try
        {
            // Fontaine cannot use rush when underwater or possessed by Dragon Soul/Axia, skipping any rush logic and not entering the character branch.
            if (CannotUseHurryConfirm(screen))
            {
                return false;
            }

            // Update rotation stability count
            if (Math.Abs(diff) <= 60)
            {
                hurryOnState.RotationStableCount++;
            }
            else
            {
                hurryOnState.RotationStableCount = 0;
            }

            var avatar = _combatScenes?.SelectAvatar(_hurryOnAvatar);
            // Logger.LogInformation("[Debug on the go] TryHurryOnAsync entry: avatar={a}(hurryOn={ha}), dist={d}, moveMode={m}, type={t}, diff={df}, rotStable={rs}",
            //     _hurryOnAvatar, PartyConfig.HurryOnAvatar, Math.Round(distance, 1), waypoint?.MoveMode, waypoint?.Type, Math.Round(diff, 1), hurryOnState.RotationStableCount);
            // Resolve next waypoint from current route context
            WaypointForTrack? nextWaypoint = null;
            double? nextDistance = null;
            var currentList = CurWaypoints.Item2;
            var currentIndex = CurWaypoint.Item1;
            if (currentList != null
                && currentIndex >= 0
                && currentIndex + 1 < currentList.Count)
            {
                nextWaypoint = currentList[currentIndex + 1];
                nextDistance = Navigation.GetDistance(waypoint, new Point2f((float)nextWaypoint.X, (float)nextWaypoint.Y));
            }

            var result = await ExecuteHurryOnAsync(waypoint, nextWaypoint, distance, nextDistance, true, avatar, screen, num, hurryOnState, default);
            // Logger.LogInformation("[Debugging on the go] TryHurryOnAsync exit: result={r}", result);
            return result;
        }
        catch (Exception e) when (e is not RetryException
            and not RetryNoCountException
            and not NormalEndException
            and not HandledException
            and not OperationCanceledException)
        {
            Logger.LogError(e, "Execution exception of rush logic");
            return false;
        }
    }

    private void InitHurryOnConfig()
    {
        if (PartyConfig.HurryOnAvatar == "automatic" && _combatScenes != null)
        {
            var avatars = _combatScenes.GetAvatars();

            // Step 1: Check whether the character corresponding to the walking position (MainAvatarIndex) is a character in a hurry
            if (!string.IsNullOrEmpty(PartyConfig.MainAvatarIndex)
                && int.TryParse(PartyConfig.MainAvatarIndex, out var mainIdx)
                && mainIdx >= 1 && mainIdx <= avatars.Count)
            {
                var mainAvatar = avatars[mainIdx - 1];
                if (PartyConfig.HurryOnAvatarList.Contains(mainAvatar.Name))
                {
                    _hurryOnAvatar = mainAvatar.Name;
                    Logger.LogInformation("Automatically rushing character: walking position {Name}({Index})", mainAvatar.Name, mainIdx);
                    return;
                }
            }

            // Step 2: Check whether you are in the team in sequence according to HurryOnAvatarList
            foreach (var name in PartyConfig.HurryOnAvatarList)
            {
                if (string.IsNullOrEmpty(name) || name == "automatic") continue;
                if (avatars.Any(a => a.Name == name))
                {
                    _hurryOnAvatar = name;
                    Logger.LogInformation("Automatic hurried character: Select according to priority {Name}", name);
                    return;
                }
            }

            _hurryOnAvatar = "";
        }
        else
        {
            _hurryOnAvatar = PartyConfig.HurryOnAvatar;

            // Verify whether the manually specified character is in the team. If not, the rush will not be enabled.
            if (_combatScenes != null && !string.IsNullOrEmpty(_hurryOnAvatar))
            {
                var avatars = _combatScenes.GetAvatars();
                if (!avatars.Any(a => a.Name == _hurryOnAvatar))
                {
                    Logger.LogWarning("The manually designated rushing character {Name} is not in the current team, and rushing is not enabled.", _hurryOnAvatar);
                    _hurryOnAvatar = "";
                }
                else
                {
                    Logger.LogInformation("Automatically rushing role: manually specified {Name}", _hurryOnAvatar);
                }
            }
        }

        if (string.IsNullOrEmpty(PartyConfig.TravelMode))
        {
            PartyConfig.TravelMode = "Accurate approach";
        }
    }
}
