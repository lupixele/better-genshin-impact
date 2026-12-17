using System.Collections.Generic;

namespace BetterGenshinImpact.GameTask.AutoPathing.Model.Enum;

public class MoveModeEnum(string code, string msg)
{
    public static readonly MoveModeEnum Walk = new("walk", "walk");
    public static readonly MoveModeEnum Run = new("run", "run");
    public static readonly MoveModeEnum Dash = new("dash", "Continuous sprint");
    public static readonly MoveModeEnum Climb = new("climb", "climb");
    public static readonly MoveModeEnum Fly = new("fly", "flight");
    public static readonly MoveModeEnum Jump = new("jump", "jump");
    public static readonly MoveModeEnum Swim = new("swim", "swim");

    public static IEnumerable<MoveModeEnum> Values
    {
        get
        {
            yield return Walk;
            yield return Fly;
            yield return Jump;
            yield return Swim;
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
