using System;
using System.Collections.Generic;
using System.Drawing;
using BetterGenshinImpact.Core.Script.Dependence;
using BetterGenshinImpact.Core.Script.Dependence.Model;
using Microsoft.ClearScript;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Script.Repositories;
using BetterGenshinImpact.Core.BgiVision;
using OpenCvSharp;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.Core.Script.Utils;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.Common.Resin;
using BetterGenshinImpact.GameTask.Common.Reward;
using BetterGenshinImpact.GameTask.AutoDomain;
using BetterGenshinImpact.GameTask.AutoBoss;
using BetterGenshinImpact.GameTask.AutoFight;
using BetterGenshinImpact.GameTask.AutoFight.Model;
using BetterGenshinImpact.GameTask.AutoLeyLineOutcrop;
using BetterGenshinImpact.GameTask.AutoSkip;
using BetterGenshinImpact.GameTask.AutoStygianOnslaught;
using BetterGenshinImpact.GameTask.CharacterDevelopment;
using BetterGenshinImpact.GameTask.Model.GameUI;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Service;
using Region = BetterGenshinImpact.GameTask.Model.Area.Region;

namespace BetterGenshinImpact.Core.Script;

public class EngineExtend
{
    /// <summary>
    /// Wrap the host type that requires the running environment into a boot script with a JS constructor of the same name.
    /// <para>
    /// The original host type of each type is registered with <c>__bgiHostType_type name</c>, and the global variable with the same name is replaced by a JS function wrapped by Proxy:
    /// 1. <c>new X(...args)</c> / <c>X(...args)</c> 转发到绑定了运行环境的工厂 <c>__bgiHostTypeFactory.CreateX(...args)</c>
    ///    (The construction of GameCaptureRegion does not require a running environment and directly constructs the original host type);
    /// 2. Static methods that require a running environment (case-insensitive matching by name, consistent with the engine’s member binding rules) are forwarded to the corresponding method in the factory;
    /// 3. Reads and writes of remaining static members (such as BvLocator.DefaultTimeout, Avatar.ParseActionSchedulerByCd) are forwarded to the original host type.
    /// </para>
    /// </summary>
    private const string RuntimeBoundHostTypesScript = """
        (() => {
            'use strict';
            const factory = __bgiHostTypeFactory;
            const findStatic = (statics, prop) => {
                if (!statics || typeof prop !== 'string') {
                    return undefined;
                }
                const lower = prop.toLowerCase();
                const key = Object.keys(statics).find(k => k.toLowerCase() === lower);
                return key === undefined ? undefined : statics[key];
            };
            const define = (name, hostType, create, statics) => {
                const ctor = function (...args) {
                    return create(...args);
                };
                globalThis[name] = new Proxy(ctor, {
                    get: (target, prop, receiver) => {
                        const bound = findStatic(statics, prop);
                        if (bound !== undefined) {
                            return bound;
                        }
                        return (prop in target) ? Reflect.get(target, prop, receiver) : hostType[prop];
                    },
                    set: (target, prop, value, receiver) => {
                        if (prop in target) {
                            return Reflect.set(target, prop, value, receiver);
                        }
                        hostType[prop] = value;
                        return true;
                    }
                });
            };
            define('BvPage', __bgiHostType_BvPage, (...a) => factory.CreateBvPage(...a));
            define('BvLocator', __bgiHostType_BvLocator, (...a) => factory.CreateBvLocator(...a));
            define('BvImage', __bgiHostType_BvImage, (...a) => factory.CreateBvImage(...a));
            define('KeyMouseHook', __bgiHostType_KeyMouseHook, (...a) => factory.CreateKeyMouseHook(...a));
            define('CombatScenes', __bgiHostType_CombatScenes, (...a) => factory.CreateCombatScenes(...a), {
                GetCombatScenesWithRetry: () => factory.GetCombatScenesWithRetry(),
                FromAvatars: (avatars) => factory.CombatScenesFromAvatars(avatars)
            });
            define('Avatar', __bgiHostType_Avatar, (...a) => factory.CreateAvatar(...a), {
                ThrowWhenDefeated: (region, ct) => factory.AvatarThrowWhenDefeated(region, ct),
                TpForRecover: (ct, retryException) => factory.AvatarTpForRecover(ct, retryException)
            });
            // GameCaptureRegion 的构造不需要运行环境，直接交给原始宿主类型；原来的五个坐标静态方法都需要绑定运行环境
            define('GameCaptureRegion', __bgiHostType_GameCaptureRegion, (...a) => new __bgiHostType_GameCaptureRegion(...a), {
                GameRegionClick: (posFunc) => factory.GameRegionClick(posFunc),
                GameRegionMove: (posFunc) => factory.GameRegionMove(posFunc),
                GameRegionMoveBy: (deltaFunc) => factory.GameRegionMoveBy(deltaFunc),
                GameRegion1080PPosClick: (x, y) => factory.GameRegion1080PPosClick(x, y),
                GameRegion1080PPosMove: (x, y) => factory.GameRegion1080PPosMove(x, y)
            });
        })();
        """;

    /// <summary>
    /// ! ! ! Note: This method will add some global methods and objects, do not add them casually to avoid security risks! ! !
    /// <para>
    /// This method belongs to the orchestration layer (L4): the process-level services (such as screenshot services) required by the host object (L3) are obtained here and handed over to them through the constructor.
    /// The host object itself does not use App.GetService.
    /// </para>
    /// </summary>
    /// <param name="engine"></param>
    /// <param name="runtime">The running environment used by this script to run, and all host objects are bound to it. </param>
    /// <param name="allConfig">Configure root. </param>
    /// <param name="workDir"></param>
    /// <param name="searchPaths"></param>
    /// <param name="config">Optional configuration used by the current script. </param>
    /// <param name="ct">The cancellation token for the current script execution. </param>
    /// <param name="repositoryResources">Pulonia Source confirmed; retains traditional user directory semantics when empty. </param>
    public static void InitHost(IScriptEngine engine, GameRuntime runtime, AllConfig allConfig, string workDir,
        string[]? searchPaths, object? config,
        CancellationToken ct, ScriptRepositoryResourceContext? repositoryResources = null)
    {
        // engine.AddHostObject("xHost", new ExtendedHostFunctions()); // There is a security risk of exceeding authority

        // The screenshot service is a process-level DI singleton; InitHost is the orchestration layer, which is taken out here and handed over to the required host object (keyframe screenshots of automatic fishing)
        var screenshots = App.GetService<GameScreenshotService>();

        // Add my custom instantiated object
        engine.AddHostObject("keyMouseScript", new KeyMouseScript(runtime, workDir, ct));
        engine.AddHostObject("pathingScript", new AutoPathingScript(runtime, allConfig, workDir, config, ct, repositoryResources));
        engine.AddHostObject("genshin", new Dependence.Genshin(runtime, allConfig, ct, screenshots));
        engine.AddHostObject("characterDevelopmentTask", new CharacterDevelopmentTask(runtime, ct));
        engine.AddHostObject("log", new Log());
        engine.AddHostObject("file", new LimitedFile(workDir)); // Restrict file access
        engine.AddHostObject("http", new Http()); // Restrict network access
        engine.AddHostObject("yolo", new YoloPredictorFactory(runtime, workDir)); // YOLO ONNX reasoning
        engine.AddHostObject("notification", new Notification(allConfig));

        // task scheduler
        engine.AddHostObject("dispatcher", new Dispatcher(runtime, allConfig, config, ct, screenshots));
        engine.AddHostType("RealtimeTimer", typeof(RealtimeTimer));
        engine.AddHostType("SoloTask", typeof(SoloTask));
        engine.AddHostType("AutoSkipConfig", typeof(AutoSkipConfig));

        // Add cancellation token related types
        engine.AddHostType("CancellationTokenSource", typeof(CancellationTokenSource));
        engine.AddHostType("CancellationToken", typeof(CancellationToken));

        // PostMessage instantiated as type
        engine.AddHostType("PostMessage", typeof(Dependence.Simulator.PostMessage));

        // Add methods directly (one GlobalMethod instance for each engine, the setting of setGameMetrics only affects this script)
        AddAllGlobalMethod(engine, new GlobalMethod(runtime, allConfig), ct);

        // Related to picture recognition module
        engine.AddHostType("Mat", typeof(Mat));
        engine.AddHostType("Point2f", typeof(Point2f)); // Add Point2f type exposure
        engine.AddHostType("RecognitionObject", typeof(RecognitionObject));
        engine.AddHostType("DesktopRegion", typeof(DesktopRegion));
        // The original five coordinate static methods of GameCaptureRegion require a running environment and are packaged uniformly in RegisterRuntimeBoundHostTypes below.
        engine.AddHostType("ImageRegion", typeof(ImageRegion));
        engine.AddHostType("Region", typeof(Region));

        engine.AddHostType("Pen", typeof(Pen));
        engine.AddHostType("Color", typeof(Color));

        // The construction of CombatScenes and Avatar requires a running environment, which is packaged uniformly in RegisterRuntimeBoundHostTypes below.


        engine.AddHostObject("OpenCvSharp", new HostTypeCollection("OpenCvSharp"));

        engine.AddHostType("ServerTime", typeof(ServerTime));

        engine.AddHostType("AutoDomainParam", typeof(AutoDomainParam));
        engine.AddHostType("AutoBossParam", typeof(AutoBossParam));
        engine.AddHostType("CountInventoryItemParam", typeof(CountInventoryItemParam));
        engine.AddHostType("GridScreenName", typeof(GridScreenName));
        engine.AddHostType("ItemIconRecognitionMode", typeof(ItemIconRecognitionMode));
        engine.AddHostType("AutoFightParam", typeof(AutoFightParam));
        engine.AddHostType("AutoLeyLineOutcropParam", typeof(AutoLeyLineOutcropParam));
        engine.AddHostType("TargetItem", typeof(TargetItem));
        engine.AddHostType("AutoStygianOnslaughtParam", typeof(AutoStygianOnslaughtParam));
        // Unified resin settings: new scripts can directly modify param.ResinUsage (such as Mode, RunCount, Allowed, Counts, OriginalTier),
        // The old compatible properties such as SpecifyResinUse, RunCount, IsResinExhaustionMode continue to be available
        engine.AddHostType("ResinUsage", typeof(ResinUsage));
        engine.AddHostType("ResinUsageMode", typeof(ResinUsageMode));
        engine.AddHostType("OriginalResinTier", typeof(OriginalResinTier));
        engine.AddHostType("ResinKind", typeof(ResinKind));
        engine.AddHostObject("strategyFile", new StrategyFile());
        // Add C# type
        engine.AddHostType(typeof(Task));

        // New types that require a running environment: mouse callback KeyMouseHook, new BvPage class (BvPage, BvLocator, BvImage), CombatScenes, Avatar,
        // And static methods require the GameCaptureRegion of the running environment
        RegisterRuntimeBoundHostTypes(engine, runtime, allConfig);

        engine.AddHostObject("host", new CustomHostFunctions());

        // HTML mask
        engine.AddHostObject("htmlMask", new HtmlMask(workDir));

        // Import JavaScript module
        // https://microsoft.github.io/ClearScript/2023/01/24/module-interop.html
        // https://github.com/microsoft/ClearScript/blob/master/ClearScriptTest/V8ModuleTest.cs
        engine.DocumentSettings.AccessFlags = DocumentAccessFlags.AllowCategoryMismatch;
        if (searchPaths != null)
        {
            var normalizedPaths = new List<string>();
            foreach (var path in searchPaths)
            {
                try
                {
                    var normalizedPath = ScriptUtils.NormalizePath(workDir, path);
                    normalizedPaths.Add(normalizedPath);
                }
                catch (Exception ex)
                {
                    throw new Exception($"Failed to read path '{path}' from library field: {ex.Message}", ex);
                }
            }

            if (normalizedPaths.Count > 0)
            {
                engine.DocumentSettings.SearchPath = string.Join(';', normalizedPaths);
            }
        }
    }

    /// <summary>
    /// The registration script can be directly new, but the construction requires the host type of the running environment.
    /// The original host type is registered with a hidden name, and the global variable with the same name is replaced by a JS constructor forwarded to the factory (see <see cref="RuntimeBoundHostTypesScript"/>).
    /// In the script, the writing methods such as <c>new BvPage()</c> remain unchanged.
    /// </summary>
    /// <param name="engine">Script Engine</param>
    /// <param name="runtime">The running environment used to run this script</param>
    /// <param name="allConfig">Configure root </param>
    private static void RegisterRuntimeBoundHostTypes(IScriptEngine engine, GameRuntime runtime, AllConfig allConfig)
    {
        // 1. Factory object bound to the running environment
        engine.AddHostObject("__bgiHostTypeFactory", new ScriptHostTypeFactory(runtime, allConfig));

        // 2. The original host type is registered with a hidden name for the JS wrapper function to forward the remaining static members
        engine.AddHostType("__bgiHostType_BvPage", typeof(BvPage));
        engine.AddHostType("__bgiHostType_BvLocator", typeof(BvLocator));
        engine.AddHostType("__bgiHostType_BvImage", typeof(BvImage));
        engine.AddHostType("__bgiHostType_KeyMouseHook", typeof(KeyMouseHook));
        engine.AddHostType("__bgiHostType_CombatScenes", typeof(CombatScenes));
        engine.AddHostType("__bgiHostType_Avatar", typeof(Avatar));
        engine.AddHostType("__bgiHostType_GameCaptureRegion", typeof(GameCaptureRegion));

        // 3. Define the JS constructor with the same name
        engine.Execute(RuntimeBoundHostTypesScript);
    }

    /// <summary>
    /// Register a global method compatible with the existing script name and bind this script token for the async await.
    /// Methods that depend on the running environment and script game size are registered as instance methods of <paramref name="globalMethod"/>, and the rest are static methods; the JS side function name and parameters remain unchanged.
    /// </summary>
    /// <param name="engine">Script Engine</param>
    /// <param name="globalMethod">Global method instance exclusive to this engine</param>
    /// <param name="ct">Cancellation token for this script execution</param>
    public static void AddAllGlobalMethod(IScriptEngine engine, GlobalMethod globalMethod, CancellationToken ct)
    {
        // // Get all static methods of the GlobalMethod class
        // var methods = typeof(GlobalMethod).GetMethods(BindingFlags.Static | BindingFlags.Public);
        //
        // foreach (var method in methods)
        // {
        //     //Use the first letter of the method name in lowercase as the name of the HostObject
        //     var methodName = char.ToLowerInvariant(method.Name[0]) + method.Name[1..];
        //     engine.AddHostObject(methodName, method);
        // }

#pragma warning disable CS8974 // Converting method group to non-delegate type
        engine.AddHostObject("sleep", new Func<int, Task>(millisecondsTimeout =>
            GlobalMethod.Sleep(millisecondsTimeout, ct)));
        engine.AddHostObject("getVersion", GlobalMethod.GetVersion);
        engine.AddHostObject("keyDown", GlobalMethod.KeyDown);
        engine.AddHostObject("keyUp", GlobalMethod.KeyUp);
        engine.AddHostObject("keyPress", GlobalMethod.KeyPress);
        engine.AddHostObject("setGameMetrics", globalMethod.SetGameMetrics);
        engine.AddHostObject("getGameMetrics", globalMethod.GetGameMetrics);
        engine.AddHostObject("moveMouseBy", globalMethod.MoveMouseBy);
        engine.AddHostObject("moveMouseTo", globalMethod.MoveMouseTo);
        engine.AddHostObject("click", globalMethod.Click);
        engine.AddHostObject("leftButtonClick", GlobalMethod.LeftButtonClick);
        engine.AddHostObject("leftButtonDown", GlobalMethod.LeftButtonDown);
        engine.AddHostObject("leftButtonUp", GlobalMethod.LeftButtonUp);
        engine.AddHostObject("rightButtonClick", GlobalMethod.RightButtonClick);
        engine.AddHostObject("rightButtonDown", GlobalMethod.RightButtonDown);
        engine.AddHostObject("rightButtonUp", GlobalMethod.RightButtonUp);
        engine.AddHostObject("middleButtonClick", GlobalMethod.MiddleButtonClick);
        engine.AddHostObject("middleButtonDown", GlobalMethod.MiddleButtonDown);
        engine.AddHostObject("middleButtonUp", GlobalMethod.MiddleButtonUp);
        engine.AddHostObject("verticalScroll", GlobalMethod.VerticalScroll);
        engine.AddHostObject("captureGameRegion", globalMethod.CaptureGameRegion);
        engine.AddHostObject("getAvatars", globalMethod.GetAvatars);
        engine.AddHostObject("inputText", GlobalMethod.InputText);
#pragma warning restore CS8974 // Converting method group to non-delegate type
    }
}
