using System;

namespace BetterGenshinImpact.GameTask.AutoGeniusInvokation.Model
{
    public enum ElementalType
    {
        Omni,
        Cryo,
        Hydro,
        Pyro,
        Electro,
        Dendro,
        Anemo,
        Geo
    }

    public static class ElementalTypeExtension
    {
        public static ElementalType ToElementalType(this string type)
        {
            type = type.ToLower();
            return type switch
            {
                "omni" => ElementalType.Omni,
                "cryo" => ElementalType.Cryo,
                "hydro" => ElementalType.Hydro,
                "pyro" => ElementalType.Pyro,
                "electro" => ElementalType.Electro,
                "dendro" => ElementalType.Dendro,
                "anemo" => ElementalType.Anemo,
                "geo" => ElementalType.Geo,
                _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
            };
        }

        public static ElementalType ChineseToElementalType(this string type)
        {
            type = type.ToLower();
            return type switch
            {
                "Complete" => ElementalType.Omni,
                "ice" => ElementalType.Cryo,
                "water" => ElementalType.Hydro,
                "fire" => ElementalType.Pyro,
                "thunder" => ElementalType.Electro,
                "Grass" => ElementalType.Dendro,
                "wind" => ElementalType.Anemo,
                "rock" => ElementalType.Geo,
                _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
            };
        }

        public static string ToChinese(this ElementalType type)
        {
            return type switch
            {
                ElementalType.Omni => "Complete",
                ElementalType.Cryo => "ice",
                ElementalType.Hydro => "water",
                ElementalType.Pyro => "fire",
                ElementalType.Electro => "thunder",
                ElementalType.Dendro => "Grass",
                ElementalType.Anemo => "wind",
                ElementalType.Geo => "rock",
                _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
            };
        }

        public static string ToLowerString(this ElementalType type)
        {
            return type.ToString().ToLower();
        }
    }
}