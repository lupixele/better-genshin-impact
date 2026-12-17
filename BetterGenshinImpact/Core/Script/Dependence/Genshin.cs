using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.AutoTrackPath;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Service;
using Vanara.PInvoke;
using BetterGenshinImpact.GameTask.AutoFishing;
using BetterGenshinImpact.ViewModel.Pages;
using System;
using System.Threading;
using BetterGenshinImpact.GameTask.AutoPathing;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using OpenCvSharp;
using static BetterGenshinImpact.GameTask.Common.TaskControl;
using BetterGenshinImpact.GameTask.Common.Map;
using BetterGenshinImpact.GameTask.Common.Map.Maps.Base;

using BetterGenshinImpact.GameTask.Common.Exceptions;
using BetterGenshinImpact.GameTask.Common.Map.Maps;
using BetterGenshinImpact.Helpers.Extensions;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Core.Script.Dependence;

public class Genshin
{
    private RECT captureAreaRect;
    private readonly ILogger<Genshin> _logger = App.GetLogger<Genshin>();

    /// <summary>
    /// Cancellation token for the current script execution.
    /// </summary>
    private readonly CancellationToken _ct;

    /// <summary>
    /// The running environment used to run this script, all screenshots and subtasks are applied to it
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Configuration root, passed in when creating a subtask
    /// </summary>
    private readonly AllConfig _config;

    /// <summary>
    /// Screenshot saving service, only required when keyframe screenshots are enabled for automatic fishing; if not provided, the fishing task will skip saving.
    /// </summary>
    private readonly GameScreenshotService? _screenshots;

    /// <summary>
    /// Create a Genshin Impact script ability host.
    /// </summary>
    /// <param name="runtime">The running environment used to run this script</param>
    /// <param name="config">Configure root </param>
    /// <param name="ct">Cancellation token for the current script execution</param>
    /// <param name="screenshots">Screenshot saving service (process level, passed in by the creator such as InitHost), can be empty</param>
    public Genshin(GameRuntime runtime, AllConfig config, CancellationToken ct, GameScreenshotService? screenshots = null)
    {
        _runtime = runtime;
        _config = config;
        _ct = ct;
        _screenshots = screenshots;
        // Construction period snapshot: record the size information of this running environment when creating the host (consistent with the value timing of the original field initializer)
        captureAreaRect = runtime.SystemInfo.CaptureAreaRect;
        ScaleTo1080PRatio = runtime.SystemInfo.ScaleTo1080PRatio;
        LazyNavigationInstance = new Lazy<NavigationInstance>(() =>
        {
            var matchingMethod = _config.PathingConditionConfig.MapMatchingMethod;
            Navigation.WarmUp(matchingMethod);
            return new NavigationInstance();
        });
    }

    /// <summary>
    /// game width
    /// </summary>
    public int Width => captureAreaRect.Width;

    /// <summary>
    /// game height
    /// </summary>
    public int Height => captureAreaRect.Height;

    /// <summary>
    /// Scaling ratio of game window size compared to 1080P
    /// </summary>
    public double ScaleTo1080PRatio { get; }

    /// <summary>
    /// DPI scaling of the system screen
    /// </summary>
    public double ScreenDpiScale => _runtime.SystemInfo.DpiScale;
    
    /// <summary>
    /// Identify the UID of the current role via OCR
    /// </summary>
    /// <returns>UID number, if recognition fails, return 0</returns>
    public Task<int> Uid()
    {
        // Register this round of JS host operations; after the script stops, you must wait for the business method to actually exit before releasing the game ownership.
        using var scriptOperation = ScriptHostOperations.Enter();
        return Task.FromResult(Bv.Uid(_runtime));
    }
    
    public Lazy<NavigationInstance> LazyNavigationInstance { get; }

    /// <summary>
    /// Teleport to specified location
    /// </summary>
    /// <param name="x"></param>
    /// <param name="y"></param>
    /// <returns></returns>
    public async Task Tp(double x, double y)
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        await Pluggable.Get<ITpTaskFactory>().Create(_runtime, _config, _ct).Tp(x, y);
    }

    public async Task Tp(double x, double y, string mapName, bool force)
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        await Pluggable.Get<ITpTaskFactory>().Create(_runtime, _config, _ct).Tp(x, y, mapName, force);
    }

    public async Task Tp(double x, double y, bool force)
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        await Pluggable.Get<ITpTaskFactory>().Create(_runtime, _config, _ct).Tp(x, y, MapTypes.Teyvat.ToString(), force);
    }

    /// <summary>
    /// Teleport to specified location
    /// </summary>
    /// <param name="x"></param>
    /// <param name="y"></param>
    /// <returns></returns>
    public async Task Tp(string x, string y)
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        double.TryParse(x, out var dx);
        double.TryParse(y, out var dy);
        await Tp(dx, dy);
    }

    public async Task Tp(string x, string y, bool force)
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        double.TryParse(x, out var dx);
        double.TryParse(y, out var dy);
        await Tp(dx, dy, force);
    }


    #region 大地图操作

    /// <summary>
    /// Move the large map to specified coordinates
    /// </summary>
    /// <remarks>
    /// Unlike the built-in teleport feature, this method does not retry multiple times.
    /// To avoid failure in initial center point identification, it is recommended to first use SetBigMapZoomLevel to set an appropriate large map zoom level.
    /// </remarks>
    /// <param name="x">Target X coordinate</param>
    /// <param name="y">Target Y coordinate</param>
    /// <param name="forceCountry">Force to specify the country to switch first when moving the big map, the default is null</param>
    public async Task MoveMapTo(double x, double y, string? forceCountry = null)
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        var tpTask = Pluggable.Get<ITpTaskFactory>().Create(_runtime, _config, _ct);
        await tpTask.CheckInBigMapUi();
        await tpTask.SwitchRecentlyCountryMap(x, y, forceCountry);
        await tpTask.MoveMapTo(x, y, MapTypes.Teyvat.ToString());
    }

    /// <summary>
    /// Click on the specified coordinates on the large map.
    /// </summary>
    /// <remarks>
    /// This method will first move the target to a clickable safe area of ​​the large map, and then perform a click.
    /// </remarks>
    /// <param name="x">Target X coordinate. </param>
    /// <param name="y">Target Y coordinate. </param>
    /// <param name="forceCountry">Force to specify the country to switch first when moving the big map, the default is null. </param>
    public async Task ClickMapPoint(double x, double y, string? forceCountry = null)
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        var tpTask = Pluggable.Get<ITpTaskFactory>().Create(_runtime, _config, _ct);
        await tpTask.CheckInBigMapUi();
        await tpTask.SwitchRecentlyCountryMap(x, y, forceCountry);
        await tpTask.ClickMapPoint(x, y, MapTypes.Teyvat.ToString());
    }

    /// <summary>
    /// Move the large map to specified coordinates
    /// </summary>
    /// <remarks>
    /// Unlike the built-in teleport feature, this method does not retry multiple times.
    /// To avoid failure in initial center point identification, it is recommended to first use SetBigMapZoomLevel to set an appropriate large map zoom level.
    /// </remarks>
    /// <param name="x">Target X coordinate</param>
    /// <param name="y">Target Y coordinate</param>
    /// <param name="mapName">Specify the large map to be moved</param>
    public async Task MoveIndependentMapTo(int x, int y, string mapName, string? forceCountry = null)
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        var tpTask = Pluggable.Get<ITpTaskFactory>().Create(_runtime, _config, _ct);
        await tpTask.CheckInBigMapUi();
        // Switch region
        if (mapName == MapTypes.Teyvat.ToString())
        {
            // Calculate which map's center point the teleport point is closest to after switching, and switch to that map
            await tpTask.SwitchRecentlyCountryMap(x, y, forceCountry);
        }
        else
        {
            // Switch regions directly
            await tpTask.SwitchArea(MapTypesExtensions.ParseFromName(mapName).GetDescription());
        }
        await tpTask.MoveMapTo(x, y, mapName);
    }

    /// <summary>
    /// Get the current large map zoom level
    /// </summary>
    /// <returns>Current big map zoom level, range 1.0-6.0</returns>
    public double GetBigMapZoomLevel()
    {
        var tpTask = Pluggable.Get<ITpTaskFactory>().Create(_runtime, _config, _ct);
        using var capture = _runtime.CaptureToRectArea();
        return tpTask.GetBigMapZoomLevel(capture);
    }

    /// <summary>
    /// Sets the large map zoom level to the specified value
    /// </summary>
    /// <remarks>
    /// Zoom level description:
    /// - Value range: 1.0 (largest map) to 6.0 (smallest map)
    /// - Zoom effect: The larger the value, the wider the map display range and the fewer details.
    /// - Zoom position: 1.0 corresponds to the top of the zoom bar, 6.0 corresponds to the bottom of the zoom bar
    /// - Recommended range: It is recommended to adjust between 2.0 and 5.0. If it is too large or too small, it may affect the operation.
    /// </remarks>
    /// <param name="zoomLevel">Target zoom level, range 1.0-6.0</param>
    public async Task SetBigMapZoomLevel(double zoomLevel)
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        var tpTask = Pluggable.Get<ITpTaskFactory>().Create(_runtime, _config, _ct);
        double currentZoomLevel = GetBigMapZoomLevel();
        await tpTask.AdjustMapZoomLevel(currentZoomLevel, zoomLevel);
    }

    /// <summary>
    /// Teleport to the seven-day statue specified by the user
    /// </summary>
    public async Task TpToStatueOfTheSeven()
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        var tpTask = Pluggable.Get<ITpTaskFactory>().Create(_runtime, _config, _ct);
        await tpTask.TpToStatueOfTheSeven();
    }

    /// <summary>
    /// Get the current location coordinates on the big map
    /// </summary>
    /// <returns> Point2f structure containing X and Y coordinates </returns>
    public Point2f? GetPositionFromBigMap()
    {
        var tpTask = Pluggable.Get<ITpTaskFactory>().Create(_runtime, _config, _ct);
        return tpTask.GetPositionFromBigMap(MapTypes.Teyvat.ToString());
    }

    /// <summary>
    /// Get the current location coordinates on the big map
    /// </summary>
    /// <param name="mapName">Large map name</param>
    /// <returns> Point2f structure containing X and Y coordinates </returns>
    public Point2f? GetPositionFromBigMap(string mapName)
    {
        var tpTask = Pluggable.Get<ITpTaskFactory>().Create(_runtime, _config, _ct);
        return tpTask.GetPositionFromBigMap(mapName);
    }

    /// <summary>
    /// Get the current location coordinates on the mini map
    /// </summary>
    /// <returns> Point2f structure containing X and Y coordinates </returns>
    public Point2f? GetPositionFromMap()
    {
        return GetPositionFromMap(MapTypes.Teyvat.ToString());
    }
    
    public Point2f? GetPositionFromMapWithMatchingMethod(string matchingMethod)
    {
        return GetPositionFromMapWithMatchingMethod(nameof(MapTypes.Teyvat), matchingMethod);
    }

    public float GetCameraOrientation()
    {
        using var imageRegion = _runtime.CaptureToRectArea();
        return CameraOrientation.Compute(imageRegion.SrcMat);
    }

    /// <summary>
    /// Get the current position coordinates on the mini map. If there are successfully matched coordinates within the cache time, the cache coordinates will be returned first. Otherwise, getPositionStable of NavigationInstance is called.
    /// </summary>
    /// <param name="mapName">Large map name</param>
    /// <param name="cacheTimeMs">Cache time in milliseconds, default 900ms</param>
    /// <returns> Point2f structure containing X and Y coordinates </returns>
    public Point2f? GetPositionFromMap(string mapName, int cacheTimeMs = 900)
    {
        var matchingMethod = _config.PathingConditionConfig.MapMatchingMethod;
        return GetPositionFromMapWithMatchingMethod(mapName,matchingMethod, cacheTimeMs);
    }
    
    public Point2f? GetPositionFromMapWithMatchingMethod(string mapName, string matchingMethod, int cacheTimeMs = 900)
    {
        using var imageRegion = _runtime.CaptureToRectArea();
        if (!Bv.IsInMainUi(imageRegion))
        {
            throw new InvalidOperationException("Not on the main interface, unable to identify minimap coordinates");
        }
        return MapManager.GetMap(mapName, matchingMethod)
            .ConvertImageCoordinatesToGenshinMapCoordinates(LazyNavigationInstance.Value
                .GetPositionStableByCache(imageRegion, mapName, matchingMethod, cacheTimeMs));
    }
    
    /// <summary>
    /// Get the current position coordinates on the mini map. Local matching requires world coordinates. Matching occurs near the coordinates. If it fails, global matching will not be performed.
    /// </summary>
    /// <param name="mapName">Large map name</param>
    /// <param name="x">World coordinate x</param>
    /// <param name="y">World coordinate y</param>
    /// <returns> Point2f structure containing X and Y coordinates </returns>
    public Point2f? GetPositionFromMap(string mapName, float x, float y)
    {
        using var imageRegion = _runtime.CaptureToRectArea();
        if (!Bv.IsInMainUi(imageRegion))
        {
            throw new InvalidOperationException("Not on the main interface, unable to identify minimap coordinates");
        }
        var matchingMethod = _config.PathingConditionConfig.MapMatchingMethod;
        var sceneMap = MapManager.GetMap(mapName, matchingMethod);
        var navigationInstance = LazyNavigationInstance.Value;
        var pos = sceneMap.ConvertGenshinMapCoordinatesToImageCoordinates(new Point2f(x, y));
        navigationInstance.SetPrevPosition(pos.X, pos.Y);
        return sceneMap.ConvertImageCoordinatesToGenshinMapCoordinates(navigationInstance.GetPosition(imageRegion, mapName, matchingMethod));
    }

    #endregion 大地图操作

    /// <summary>
    /// Switch Party
    /// </summary>
    /// <param name="partyName">Customized team name on team interface</param>
    /// <returns></returns>
    public async Task<bool> SwitchParty(string partyName)
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        try
        {
            return await new SwitchPartyTask(_runtime).Start(partyName, _ct);
        }
        catch (PartySetupFailedException)
        {
            return false;//Release the failure status to the caller, otherwise the task will exit after failure.
        }
    }

    /// <summary>
    /// Reorganize current team roles by slot.
    /// </summary>
    /// <param name="slot1">1 character name. </param>
    /// <param name="slot2">The name of the character at position 2. </param>
    /// <param name="slot3">3 character name. </param>
    /// <param name="slot4">The name of the character at position 4. </param>
    /// <param name="usePhysicalSlots"> Whether to interpret slot1-slot4 as the team’s physical slots; if false, interpret them in the order of the characters controllable by the current player. </param>
    /// <returns>Complete saving and returning to the main interface returns true; parameters are invalid, the target role is not found or the process fails and returns false. </returns>
    /// <remarks>
    /// Slots not passed in are skipped by default; an empty string means skipping the corresponding slot.
    /// Example of physical slot call: <c>await genshin.SwitchCharacter("Walnut", "Yelan", "", "Zhongli");</c>
    /// Controlled sequence call example: <c>await genshin.SwitchCharacter("Walnut", "Yelan", "", "", false);</c>
    /// This method means reorganizing the team slot roles, rather than pressing the number keys to switch the currently playing roles.
    /// </remarks>
    public async Task<bool> SwitchCharacter(
        string slot1 = "",
        string slot2 = "",
        string slot3 = "",
        string slot4 = "",
        bool usePhysicalSlots = true)
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        try
        {
            return await new SwitchCharacterStateMachineTask(_runtime, _config).Start(
                slot1,
                slot2,
                slot3,
                slot4,
                usePhysicalSlots,
                _ct);
        }
        catch (PartySetupFailedException ex)
        {
            _logger.LogError(ex, "Failed to switch roles: {Message}", ex.Message);
            return false;
        }
    }

    /// <summary>
    /// Clear the current scheduler's team cache
    /// </summary>
    public void ClearPartyCache()
    {
        RunnerContext.Instance.ClearCombatScenes();
    }


    /// <summary>
    /// Automatically click on the empty moon blessing
    /// </summary>
    /// <returns></returns>
    public async Task BlessingOfTheWelkinMoon()
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        await new BlessingOfTheWelkinMoonTask(_runtime).Start(_ct);
    }

    /// <summary>
    /// Continue the conversation and select target options
    /// </summary>
    /// <param name="option">Option text</param>
    /// <param name="skipTimes">Number of skips</param>
    /// Whether <param name="isOrange"> is the orange option </param>
    /// <returns></returns>
    public async Task ChooseTalkOption(string option, int skipTimes = 10, bool isOrange = false)
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        await new ChooseTalkOptionTask(_runtime).SingleSelectText(option, _ct, skipTimes, isOrange);
    }

    /// <summary>
    /// Receive travel rewards with one click
    /// </summary>
    /// <returns></returns>
    public async Task ClaimBattlePassRewards()
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        await new ClaimBattlePassRewardsTask(_runtime, _config).RunAsync(NoParam.Instance, _ct);
    }

    /// <summary>
    /// Receive long-term experience point rewards
    /// </summary>
    /// <returns></returns>
    public async Task<bool> ClaimEncounterPointsRewards()
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        var result = await new ClaimEncounterPointsRewardsTask(_runtime, _config).RunAsync(NoParam.Instance, _ct);
        return result.Kind != SoloTaskResultKind.Failed;
    }

    /// <summary>
    /// Receive email rewards, and exceptions will be returned directly to the current script caller.
    /// </summary>
    public async Task ClaimMailRewards()
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        await new ClaimMailRewardsTask(_runtime).RunAsync(NoParam.Instance, _ct);
    }

    /// <summary>
    /// Receive the Chensong Pot reward, and the exception will be returned directly to the current script caller.
    /// </summary>
    public async Task<bool> ClaimSereniteaPotRewards()
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        // The method of entering the pot and the purchase list follow the original logic: read the currently selected one-stop configuration
        var result = await new GoToSereniteaPotTask(_runtime, _config)
            .RunAsync(SereniteaPotParam.FromSelectedOneDragonConfig(_config), _ct);
        return result.Kind != SoloTaskResultKind.Failed;
    }

    /// <summary>
    /// Go to the Adventurers Association to receive rewards
    /// </summary>
    /// <param name="country">Country name</param>
    /// <returns></returns>
    public async Task GoToAdventurersGuild(string country)
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        await new GoToAdventurersGuildTask(_runtime, _config).Start(country, _ct);
    }

    /// <summary>
    /// Go to synthesis table
    /// </summary>
    /// <param name="country">Country name</param>
    /// <returns></returns>
    public async Task GoToCraftingBench(string country)
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        await new GoToCraftingBenchTask(_runtime, _config).GoToCraftingBench(country, _ct);
    }

    /// <summary>
    /// Go to the synthesis station to synthesize concentrated resin
    /// </summary>
    /// <param name="country">Country name</param>
    /// <returns></returns>
    public async Task GoCraftResin(string country)
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        // Keep the resin number and use the original logic: read the currently selected one-stop configuration; maintain the original behavior of throwing exceptions when it fails.
        var result = await new GoToCraftingBenchTask(_runtime, _config)
            .RunAsync(CraftCondensedResinParam.FromSelectedOneDragonConfig(_config, country), _ct);
        if (result.Kind == SoloTaskResultKind.Failed)
        {
            throw new InvalidOperationException(result.Message);
        }
    }

    /// <summary>
    /// Synthesize the specified material in the currently opened synthesis interface.
    /// </summary>
    /// <param name="materialName">Target finished product material name. </param>
    /// <param name="quantity">The target number of synthesis must be greater than 0. </param>
    /// <param name="materialType">Material filter type; when empty, read from the item model CSV. </param>
    /// <param name="bonusType">Synthetic bonus character type, which can be "probability of returning materials" or "probability of additional output"; when it is empty, the bonus will not be switched. </param>
    /// <returns>Synthetic execution result. </returns>
    public async Task<CraftMaterialResult> CraftMaterial(string materialName, int quantity, string? materialType = null, string? bonusType = null)
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        return await new CraftMaterialTask(_runtime, materialName, quantity, materialType, bonusType).Start(_ct);
    }

    /// <summary>
    /// Return to main interface
    /// </summary>
    /// <returns></returns>
    public async Task ReturnMainUi()
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        await new ReturnMainUiTask(_runtime).Start(_ct);
    }

    /// <summary>
    /// fishing
    /// </summary>
    /// <returns></returns>
    public async Task AutoFishing(int fishingTimePolicy = 0)
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        var taskSettingsPageViewModel = App.GetService<TaskSettingsPageViewModel>();
        if (taskSettingsPageViewModel == null)
        {
            throw new ArgumentNullException(nameof(taskSettingsPageViewModel), "Internal view model object is empty");
        }

        var param = AutoFishingTaskParam.BuildFromConfig(_config.AutoFishingConfig, taskSettingsPageViewModel.SaveScreenshotOnKeyTick);
        param.FishingTimePolicy = (FishingTimePolicy)fishingTimePolicy;
        await new AutoFishingTask(_runtime, _config, _screenshots).RunAsync(param, _ct);
    }

    /// <summary>
    /// Log in again to Genshin Impact
    /// </summary>
    /// <returns></returns>
    public async Task Relogin()
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        await new ExitAndReloginJob(_runtime).Start(_ct);
    }
    
    /// <summary>
    /// In and out of the Thousand Stars Wonderland
    /// </summary>
    /// <returns></returns>
    public async Task WonderlandCycle()
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        await new EnterAndExitWonderlandJob(_runtime).Start(_ct);
    }

    /// <summary>
    /// Adjust time
    /// </summary>
    /// <param name="hour">Target hour(0-24)</param>
    /// <param name="minute">Target Minutes (0-59)</param>
    /// <param name="skip">Whether to skip animation (default is No) </param>
    /// <returns></returns>
    public async Task SetTime(int hour, int minute, bool skip = false)
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        if ( hour < 0 || hour > 24)
            throw new ArgumentException($"Invalid hour value: {hour}, must be an integer character between 0-24", nameof(hour));
        if (minute < 0 || minute > 59)
            throw new ArgumentException($"Invalid minute value: {minute}, must be an integer character between 0-59", nameof(minute));
        await new SetTimeTask(_runtime).Start(hour, minute, _ct, skip);
    }
    
    /// <summary>
    /// Adjust time
    /// </summary>
    /// <param name="hour">Target hour (character type 0-24)</param>
    /// <param name="minute">Target minute (character type 0-59)</param>
    /// <param name="skip">Whether to skip animation (default is No) </param>
    /// <returns></returns>
    public async Task SetTime(string hour, string minute, bool skip = false)
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        if (!int.TryParse(hour, out var h) || h < 0 || h > 24)
            throw new ArgumentException($"Invalid hour value: {hour}, must be an integer character between 0-24", nameof(hour));
        if (!int.TryParse(minute, out var m) || m < 0 || m > 59)
            throw new ArgumentException($"Invalid minute value: {minute}, must be an integer character between 0-59", nameof(minute));
        await new SetTimeTask(_runtime).Start(h, m, _ct, skip);
    }

    // /// <summary>
    // /// Linaya mining, debugging use, temporary comments
    // /// </summary>
    // /// <param name="mineCount">Number of arrows, default 1</param>
    // /// <param name="scanRounds">Number of large cycle ore searches. If not passed, the default is 5; when a single number is passed, it is the same as the number of arrows</param>
    // public async Task StartMining(int? mineCount = null, int? scanRounds = null)
    // {
    //     var actualMine = mineCount ?? 1;
    //     var actualScan = scanRounds ?? (mineCount ?? 5);
    //     if (actualScan < actualMine) actualScan = actualMine;
    //     await new LinneaMiningTask(actualScan, actualMine).Start(_ct);
    // }
}
