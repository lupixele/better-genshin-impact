using System;
using System.Threading;
using BetterGenshinImpact.Core.BgiVision;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Recognition.ONNX;
using BetterGenshinImpact.GameTask.AutoFight.Assets;
using BetterGenshinImpact.GameTask.AutoFight.Model;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using Microsoft.Extensions.Logging;
using OpenCvSharp;

namespace BetterGenshinImpact.Core.Script.Dependence;

/// <summary>
/// The script can directly new the host type factory, which binds the running environment and configuration of this script.
/// <para>
/// C# constructors for BvPage, BvLocator, BvImage, KeyMouseHook, CombatScenes, Avatar require GameRuntime,
/// The script cannot provide it. EngineExtend.InitHost registers this factory as a hidden host object, and then defines a JS constructor with the same name to forward it here.
/// The script still writes <c>new BvPage()</c>, <c>new BvImage("xx:yy.png")</c>, etc., and the parameters are the same as before.
/// </para>
/// <para>
/// Static methods that require a running environment (CombatScenes.GetCombatScenesWithRetry / FromAvatars, Avatar.ThrowWhenDefeated / TpForRecover,
/// GameCaptureRegion.GameRegionClick / GameRegionMove / GameRegionMoveBy / GameRegion1080PPosClick / GameRegion1080PPosMove）
/// A version bound to the runtime environment is also provided here, exposed by the JS wrapper function according to its original name.
/// </para>
/// </summary>
public sealed class ScriptHostTypeFactory
{
    /// <summary>
    /// The operating environment used to run this script
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Configure root
    /// </summary>
    private readonly AllConfig _config;

    /// <summary>
    /// Create a host type factory bound to the specified runtime environment
    /// </summary>
    /// <param name="runtime">The running environment used to run this script</param>
    /// <param name="config">Configure root </param>
    public ScriptHostTypeFactory(GameRuntime runtime, AllConfig config)
    {
        _runtime = runtime;
        _config = config;
    }

    /// <summary>
    /// Corresponding to <c>new BvPage(cancellationToken?)</c> in the corresponding script
    /// </summary>
    /// <param name="cancellationToken">Cancel token, if not passed it will be the same as default</param>
    /// <returns>Bound to the page object </returns> of this running environment
    public BvPage CreateBvPage(CancellationToken cancellationToken = default)
    {
        return new BvPage(_runtime, cancellationToken);
    }

    /// <summary>
    /// Corresponding to <c>new BvLocator(recognitionObject, cancellationToken)</c> in the corresponding script
    /// </summary>
    /// <param name="recognitionObject">Recognize object</param>
    /// <param name="cancellationToken">Cancel token</param>
    /// <returns>Bound to the locator </returns> of this running environment
    public BvLocator CreateBvLocator(RecognitionObject recognitionObject, CancellationToken cancellationToken)
    {
        return new BvLocator(_runtime, recognitionObject, cancellationToken);
    }

    /// <summary>
    /// Corresponding to <c>new BvImage(templateAssert, roi?, threshold?)</c> in the script
    /// </summary>
    /// <param name="templateAssert">The material name, the format is "function name: file name" </param>
    /// <param name="roi">Area of ​​Interest</param>
    /// <param name="threshold">Match threshold</param>
    /// <returns>Load the template object of the material according to the resolution of this running environment</returns>
    public BvImage CreateBvImage(string templateAssert, Rect roi = default, double threshold = 0.8)
    {
        return new BvImage(_runtime, templateAssert, roi, threshold);
    }

    /// <summary>
    /// Corresponding to <c>new KeyMouseHook()</c> in the script
    /// </summary>
    /// <returns>Bound to the keyboard and mouse hooks of this running environment</returns>
    public KeyMouseHook CreateKeyMouseHook()
    {
        return new KeyMouseHook(_runtime);
    }

    /// <summary>
    /// Corresponding to <c>new CombatScenes(predictor?, autoFightAssets?, logger?)</c> in the script (the original 4th parameter systemInfo has been deleted and is provided by the running environment instead)
    /// </summary>
    /// <param name="predictor">YOLO Predictor</param>
    /// <param name="autoFightAssets">Auto combat material</param>
    /// <param name="logger">Log</param>
    /// <returns>Bound to the team scene</returns> of this operating environment
    public CombatScenes CreateCombatScenes(BgiYoloPredictor? predictor = null, AutoFightAssets? autoFightAssets = null, ILogger? logger = null)
    {
        return new CombatScenes(_runtime, _config, predictor, autoFightAssets, logger);
    }

    /// <summary>
    /// Corresponding to <c>new Avatar(combatScenes, name, index, nameRect, manualSkillCd?)</c> in the corresponding script
    /// </summary>
    /// <param name="combatScenes">Team scene</param>
    /// <param name="name">Character name</param>
    /// <param name="index">Serial number in the team</param>
    /// <param name="nameRect">The rectangular position where the name is located</param>
    /// <param name="manualSkillCd"> Manually configured skill CD, less than 0 means automatic </param>
    /// <returns>The role bound to this running environment</returns>
    public Avatar CreateAvatar(CombatScenes combatScenes, string name, int index, Rect nameRect, double manualSkillCd = -1)
    {
        return new Avatar(_runtime, _config, combatScenes, name, index, nameRect, manualSkillCd);
    }

    /// <summary>
    /// Corresponding to the static method in the script <c>CombatScenes.GetCombatScenesWithRetry()</c>
    /// </summary>
    /// <returns>Recognized team scene</returns>
    public CombatScenes GetCombatScenesWithRetry()
    {
        return CombatScenes.GetCombatScenesWithRetry(_runtime, _config);
    }

    /// <summary>
    /// Corresponds to the static method <c>CombatScenes.FromAvatars(avatars)</c> in the script, accepting both host arrays and JS arrays
    /// </summary>
    /// <param name="avatars">Team member to take over</param>
    /// <returns>Take over the team scene of these members</returns>
    public CombatScenes CombatScenesFromAvatars(object avatars)
    {
        var avatarList = BvPage.ParseCollection<Avatar>(avatars, nameof(avatars));
        return CombatScenes.FromAvatars(_runtime, _config, avatarList.ToArray());
    }

    /// <summary>
    /// Corresponding to the static method in the script <c>Avatar.ThrowWhenDefeated(region, ct)</c>
    /// </summary>
    /// <param name="region">Current screenshot</param>
    /// <param name="ct">Cancel token</param>
    public void AvatarThrowWhenDefeated(ImageRegion region, CancellationToken ct)
    {
        Avatar.ThrowWhenDefeated(_runtime, _config, region, ct);
    }

    /// <summary>
    /// Corresponding to the static method in the script <c>Avatar.TpForRecover(ct, retryException)</c>
    /// </summary>
    /// <param name="ct">Cancel token</param>
    /// <param name="retryException">Retry exception thrown after recovery</param>
    public void AvatarTpForRecover(CancellationToken ct, RetryException retryException)
    {
        Avatar.TpForRecover(_runtime, _config, ct, retryException);
    }

    /// <summary>
    /// Corresponds to the original static method <c>GameCaptureRegion.GameRegionClick(posFunc)</c> in the script.
    /// </summary>
    /// <param name="posFunc"> Calculate the click position based on the game area size and zoom ratio </param>
    public void GameRegionClick(Func<Size, double, (double, double)> posFunc)
    {
        _runtime.GameRegionClick(posFunc);
    }

    /// <summary>
    /// Corresponds to the original static method <c>GameCaptureRegion.GameRegionMove(posFunc)</c> in the script.
    /// </summary>
    /// <param name="posFunc"> Calculate mouse position based on game area size and zoom ratio </param>
    public void GameRegionMove(Func<Size, double, (double, double)> posFunc)
    {
        _runtime.GameRegionMove(posFunc);
    }

    /// <summary>
    /// Corresponds to the original static method <c>GameCaptureRegion.GameRegionMoveBy(deltaFunc)</c> in the script.
    /// </summary>
    /// <param name="deltaFunc"> Calculate relative displacement based on game area size and zoom ratio </param>
    public void GameRegionMoveBy(Func<Size, double, (double, double)> deltaFunc)
    {
        _runtime.GameRegionMoveBy(deltaFunc);
    }

    /// <summary>
    /// Corresponding to the original static method in the script <c>GameCaptureRegion.GameRegion1080PPosClick(x, y)</c> (the C# side has been changed to an extension method of the runtime environment)
    /// </summary>
    /// X coordinate </param> at <param name="cx">1080P
    /// Y coordinate </param> at <param name="cy">1080P
    public void GameRegion1080PPosClick(double cx, double cy)
    {
        _runtime.GameRegion1080PPosClick(cx, cy);
    }

    /// <summary>
    /// Corresponds to the original static method <c>GameCaptureRegion.GameRegion1080PPosMove(x, y)</c> in the script (the C# side has been changed to an extension method of the running environment)
    /// </summary>
    /// X coordinate </param> at <param name="cx">1080P
    /// Y coordinate </param> at <param name="cy">1080P
    public void GameRegion1080PPosMove(double cx, double cy)
    {
        _runtime.GameRegion1080PPosMove(cx, cy);
    }
}
