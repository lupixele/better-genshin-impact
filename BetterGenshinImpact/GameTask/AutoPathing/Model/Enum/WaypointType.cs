using System.Collections.Generic;

namespace BetterGenshinImpact.GameTask.AutoPathing.Model.Enum;

public class WaypointType(string code, string msg)
{
    public static readonly WaypointType Path = new("path", "way point");
    public static readonly WaypointType Target = new("target", "target point");
    public static readonly WaypointType Teleport = new("teleport", "Teleport point");
    public static readonly WaypointType Orientation = new("orientation", "bearing point");

    public static IEnumerable<WaypointType> Values
    {
        get
        {
            yield return Path;
            yield return Target;
            yield return Teleport;
            yield return Orientation;
        }
    }

    public string Code { get; private set; } = code;
    public string Msg { get; private set; } = msg;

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
