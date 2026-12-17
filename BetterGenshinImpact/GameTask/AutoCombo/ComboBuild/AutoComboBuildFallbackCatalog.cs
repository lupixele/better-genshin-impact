using BetterGenshinImpact.GameTask.AutoFight.Model;
using CsTrees.FluentBuilder;
using System;
using System.ComponentModel;
using System.Linq;

namespace BetterGenshinImpact.GameTask.AutoCombo.ComboBuild
{
    /// <summary>
    /// Catalog of hidden attacks
    /// Only basic actions are provided (basic attack/critical attack/walk/sprint/jump)
    /// </summary>
    public class AutoComboBuildFallbackCatalog(Avatar[] avatars) : IBehaviourCatalog
    {
        /// <summary>
        /// Parsing team members by name, an exception is thrown when there is no such name (the name error is exposed during the Build period)
        /// </summary>
        private Avatar GetAvatarByName(string avatarName)
        {
            return avatars.FirstOrDefault(a => a.Name == avatarName)
                ?? throw new ArgumentException(
                    $"Character '{avatarName}' is not in the current team (Current team: {string.Join('、', avatars.Select(a => a.Name))})",
                    nameof(avatarName));
        }

        [Description("Basic attack: Press the left button continuously for 1 second to attack. ReturnSuccess")]
        public Attack Attack(
            string name,
            [Description("Character name; if not present, the character will be switched to that character first")] string avatarName)
            => new(name, GetAvatarByName(avatarName), 1);

        [Description("Heavy attack: Press and hold the left button for 1 second to charge up the attack. ReturnSuccess")]
        public Charge Charge(
            string name,
            [Description("Character name; if not present, the character will be switched to that character first")] string avatarName)
            => new(name, GetAvatarByName(avatarName), 1);

        [Description("Walk in the specified direction for the specified number of seconds. ReturnSuccess")]
        public Walk Walk(
            string name,
            [Description("Character name; if not present, the character will be switched to that character first")] string avatarName,
            [Description("行走方向，只能是w(前)/a(左)/s(后)/d(右)之一")] string direction,
            [Description("Number of seconds to continue walking")] double seconds)
            => new(name, GetAvatarByName(avatarName), direction, seconds);

        [Description("Sprint for a specified number of seconds. ReturnSuccess")]
        public Dash Dash(
            string name,
            [Description("Character name; if not present, the character will be switched to that character first")] string avatarName,
            [Description("Number of seconds to continue sprinting")] double seconds)
            => new(name, GetAvatarByName(avatarName), seconds);

        [Description("Jump once. ReturnSuccess")]
        public Jump Jump(
            string name,
            [Description("Character name; if not present, the character will be switched to that character first")] string avatarName)
            => new(name, GetAvatarByName(avatarName));
    }
}
