using System;
using System.ComponentModel;

namespace BetterGenshinImpact.GameTask.Common.Map.Maps.Base;

public enum MapTypes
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
public static class MapTypesExtensions
{
    public static MapTypes ParseFromDescription(string description)
    {
        foreach (var field in typeof(MapTypes).GetFields())
        {
            if (Attribute.GetCustomAttribute(field, typeof(DescriptionAttribute)) is DescriptionAttribute attribute)
            {
                if (attribute.Description == description)
                {
                    return (MapTypes)field.GetValue(null)!;
                }
            }
        }
        throw new ArgumentException($"The enumeration value described as '{description}' cannot be found", nameof(description));
    }
    
    public static MapTypes ParseFromName(string name)
    {
        if (Enum.TryParse<MapTypes>(name, true, out var result))
        {
            return result;
        }
        throw new ArgumentException($"Unable to find enumeration value with name '{name}'", nameof(name));
    }
}