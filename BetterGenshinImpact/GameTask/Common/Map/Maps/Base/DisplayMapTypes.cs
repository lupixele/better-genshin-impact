using System;
using System.ComponentModel;

namespace BetterGenshinImpact.GameTask.Common.Map.Maps.Base;

public enum DisplayMapTypes
{
    [Description("Teyvat Continent")]
    Teyvat,

    [Description("stratified abyss")]
    TheChasm,

    [Description("Yuanxia Palace")]
    Enkanomiya,

    [Description("sea ​​of ​​old")]
    SeaOfBygoneEras,

    [Description("ancient holy mountain")]
    AncientSacredMountain,

    [Description("Temple of the Sky")]
    TempleOfSpace,

    [Description("frost moon")]
    MoonCanon,
}