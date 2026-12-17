using System;
using System.Collections.Concurrent;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Model;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.Runtime;

namespace BetterGenshinImpact.GameTask.AutoPathing.Handler;

/// <summary>
/// Waypoint action handler factory. The processor holds the running environment, and the cache is only valid within this factory instance (created by PathExecutor each time it runs)
/// </summary>
/// <param name="runtime">The operating environment used for this operation</param>
/// <param name="config">Configure root </param>
public class ActionFactory(GameRuntime runtime, AllConfig config)
{
    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime = runtime;

    /// <summary>
    /// Configure root
    /// </summary>
    private readonly AllConfig _config = config;

    /// <summary>
    /// Created processor cache with key of action type. The processor is bound to <see cref="_runtime"/> and cannot be shared across running environments, so it is no longer a static cache.
    /// </summary>
    private readonly ConcurrentDictionary<string, IActionHandler> _handlers = new();

    public IActionHandler GetAfterHandler(string handlerType)
    {
        return _handlers.GetOrAdd(handlerType, (key) =>
        {
            return key switch
            {
                "nahida_collect" => new NahidaCollectHandler(_runtime, _config),
                "pick_around" => new PickAroundHandler(_runtime),
                "fight" => new AutoFightHandler(_runtime, _config),
                "normal_attack" => new NormalAttackHandler(_runtime),
                "elemental_skill" => new ElementalSkillHandler(_runtime),
                "hydro_collect" => new ElementalCollectHandler(_runtime, _config, ElementalType.Hydro),
                "electro_collect" => new ElementalCollectHandler(_runtime, _config, ElementalType.Electro),
                "anemo_collect" => new ElementalCollectHandler(_runtime, _config, ElementalType.Anemo),
                "pyro_collect" => new ElementalCollectHandler(_runtime, _config, ElementalType.Pyro),
                "combat_script" => new CombatScriptHandler(_runtime, _config),
                "mining" => new MiningHandler(_runtime, _config),
                "linnea_mining" => new LinneaMiningHandler(_runtime, _config),
                "fishing" => new FishingHandler(_runtime, _config),
                "exit_and_relogin" => new ExitAndReloginHandler(_runtime),
                "wonderland_cycle" => new EnterAndExitWonderlandHandler(_runtime),
                "set_time" => new SetTimeHandler(_runtime),
                "use_gadget" => new UseGadgetHandler(_runtime),
                "pick_up_collect" => new PickUpCollectHandler(_runtime, _config),
                _ => throw new ArgumentException("Unknown back action type")
            };
        });
    }

    public IActionHandler GetBeforeHandler(string handlerType)
    {
        return _handlers.GetOrAdd(handlerType, (key) =>
        {
            return key switch
            {
                "up_down_grab_leaf" => new UpDownGrabLeafHandler(_runtime),
                "stop_flying" => new StopFlyingHandler(_runtime),
                _ => throw new ArgumentException("Unknown pre-action type")
            };
        });
    }
}
