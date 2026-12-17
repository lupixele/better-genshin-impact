using System.Collections.Generic;

namespace BetterGenshinImpact.GameTask.AutoPathing.Model.Enum;

public class ActionEnum(string code, string msg, ActionUseWaypointTypeEnum useWaypointTypeEnum)
{
    public static readonly ActionEnum StopFlying = new("stop_flying", "drop attack", ActionUseWaypointTypeEnum.Custom);
    public static readonly ActionEnum ForceTp = new("force_tp", "Current point teleport", ActionUseWaypointTypeEnum.Custom);
    public static readonly ActionEnum NahidaCollect = new("nahida_collect", "Nasida long press E to collect", ActionUseWaypointTypeEnum.Custom);
    public static readonly ActionEnum PickAround = new("pick_around", "Try to pick up around", ActionUseWaypointTypeEnum.Custom);
    public static readonly ActionEnum Fight = new("fight", "fighting", ActionUseWaypointTypeEnum.Path);
    public static readonly ActionEnum UpDownGrabLeaf = new("up_down_grab_leaf", "four-leaf seal", ActionUseWaypointTypeEnum.Custom);

    public static readonly ActionEnum HydroCollect = new("hydro_collect", "Water element power collection", ActionUseWaypointTypeEnum.Target);
    public static readonly ActionEnum ElectroCollect = new("electro_collect", "Thunder element force collection", ActionUseWaypointTypeEnum.Target);
    public static readonly ActionEnum AnemoCollect = new("anemo_collect", "Collection of wind elemental power", ActionUseWaypointTypeEnum.Target);
    public static readonly ActionEnum PyroCollect = new("pyro_collect", "Fire elemental power collection", ActionUseWaypointTypeEnum.Target);

    public static readonly ActionEnum CombatScript = new("combat_script", "battle strategy script", ActionUseWaypointTypeEnum.Custom); // This must have a script in action_params

    public static readonly ActionEnum Mining = new("mining", "Mining", ActionUseWaypointTypeEnum.Custom);
    public static readonly ActionEnum LinneaMining = new("linnea_mining", "Linaya Mining", ActionUseWaypointTypeEnum.Custom);
    public static readonly ActionEnum LogOutput = new("log_output", "Output log", ActionUseWaypointTypeEnum.Custom);
    
    public static readonly ActionEnum Fishing = new("fishing", "fishing", ActionUseWaypointTypeEnum.Custom);
    public static readonly ActionEnum ExitAndRelogin = new("exit_and_relogin", "Log out and log in again", ActionUseWaypointTypeEnum.Custom);

    public static readonly ActionEnum EnterAndExitWonderland =
        new("wonderland_cycle", "In and out of the Thousand Stars Wonderland", ActionUseWaypointTypeEnum.Custom);
    public static readonly ActionEnum SetTime = new("set_time", "Set time", ActionUseWaypointTypeEnum.Custom);
    public static readonly ActionEnum UseGadget = new("use_gadget", "Use props", ActionUseWaypointTypeEnum.Custom);
    public static readonly ActionEnum PickUpCollect = new("pick_up_collect", "aggregate material", ActionUseWaypointTypeEnum.Custom);

    // There are other actions to add
    // Roller F
    // Trigger automatic combat mission
    // Execute js script (recommended)
    // Execute keyboard and mouse script
    // Naseda Collection

    public static IEnumerable<ActionEnum> Values
    {
        get { yield return StopFlying; }
    }

    public string Code { get; private set; } = code;
    public string Msg { get; private set; } = msg;

    public ActionUseWaypointTypeEnum UseWaypointTypeEnum { get; private set; } = useWaypointTypeEnum;

    public static ActionEnum? GetEnumByCode(string? code)
    {
        if (string.IsNullOrEmpty(code))
        {
            return null;
        }

        foreach (var item in Values)
        {
            if (item.Code == code)
            {
                return item;
            }
        }

        return null;
    }

    public static string GetMsgByCode(string code)
    {
        foreach (var item in Values)
        {
            if (item.Code == code)
            {
                return item.Msg;
            }
        }

        return code;
    }
}

public enum ActionUseWaypointTypeEnum
{
    Custom, // Follow waypoint Type
    Path, // Mandatory Path
    Target // Mandatory Target
}