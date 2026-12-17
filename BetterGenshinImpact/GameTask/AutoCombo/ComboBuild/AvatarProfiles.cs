using BetterGenshinImpact.GameTask.AutoFight.Config;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BetterGenshinImpact.GameTask.AutoCombo.ComboBuild;

/// <summary>
/// Character Profile: Character Name, Tactics Description, and Category Tags
/// Multiple Tags can be stored at the same time, such as ["Thunder Element", "Moon Sign"]; use "X Element" for elements, "Moon Sign" for moon reaction systems, and "Star Wedge" for star reaction systems.
/// Only Name/Description is used when saving the configuration as a description overlay. Tags are determined by the built-in file.
/// </summary>
public sealed record AvatarProfile
{
    public AvatarProfile(string name, string description, string[] tags)
    {
        Name = name;
        Description = description;
        Tags = tags;
    }

    public string Name { get; set; }
    public string Description { get; set; }
    public string[] Tags { get; set; }
}

/// <summary>
/// Tags are described in pairs (such as "fire element + water element → evaporation" reaction knowledge)
/// Sparse entry: only record pairs of tags that actually interact (for example, if the fire element and the moon sign have no interaction, they will not be recorded), and the order does not matter.
/// </summary>
internal sealed record TagPairProfile(string TagA, string TagB, string Description);

/// <summary>
/// Character tactics description table (for LLM establishment prompt words)
/// Name must be consistent with the standard role name in DefaultAutoFightConfig.CombatAvatarNames, and is verified during static construction
/// Traveler, Ying, Sora, Odd and Even (protagonist type, elements change with fate) are not supported at the moment.
/// </summary>
internal static class AvatarProfiles
{
    /// <summary>
    /// Character names covered by built-in files (characters that are currently unsupported have been eliminated) for drop-down selection
    /// </summary>
    public static List<string> GetProfileNames() => Profiles.Select(p => p.Name).ToList();

    /// <summary>
    /// Character tactical description: positioning, skill points, combo notes, free text
    /// </summary>
    private static readonly List<AvatarProfile> Profiles =
    [
        new("Kamisato Ayaka", "The basic attack is physical damage; the E skill dash causes ice damage and hangs ice, and increases the damage of its own basic attack and critical attack within 6 seconds; the Q skill lasts for 5 seconds and causes a large amount of ice damage. Don't stand for long periods of time.", ["ice element"]),
        new("piano", "The basic attack is physical damage; the E skill causes wind damage and can knock enemies away; the Q skill lasts for 10 seconds to cause large-scale wind damage and continuously heals the entire team. Short stay available.", ["wind element"]),
        new("Lisa", "The basic attack is of thunder attribute; pressing the E skill causes lightning damage; the Q skill causes lightning damage that lasts for 15 seconds and causes thunder damage. Don’t take a stand.", ["Thunder element"]),
        new("barbara", "The basic attack is water-type; the E skill lasts for 15 seconds, during which it drains water and periodically heals the foreground character, and its own basic attacks and heavy attacks can heal the entire team; the Q skill instantly heals the entire team in large quantities. Don’t take a stand.", ["water element"]),
        new("Kaia", "The basic attack is physical damage; the E skill causes ice damage and hangs ice; the Q skill activates the background and lasts for 8 seconds to cause ice damage and hang ice. Don’t take a stand.", ["ice element"]),
        new("Diluc", "The basic attack is physical damage; the E skill can be cast three times in a row, causing three sections of fire damage; the Q skill causes a large area of ​​fire damage. Can stand", ["fire element"]),
        new("Lei Ze", "The basic attack is physical damage; the E skill causes lightning damage and hangs thunder; the Q skill lasts for 15 seconds to strengthen itself, and inflicts thunder damage when it attacks itself. Can stand.", ["Thunder element"]),
        new("Amber", "Basic attack, general attack and falling damage are physical damage, heavy attack with full charge is fire damage; E skill places delayed explosives; Q skill causes area fire damage. Don’t take a stand.", ["fire element"]),
        new("Wendy", "The basic attack and fall are physical damage, and the full charge of heavy attack is wind damage; pressing the E skill causes wind damage and gathers monsters in a small area; the Q skill lasts for 8 seconds to gather monsters in a large area and spread them. Don’t take a stand.", ["wind element"]),
        new("Xiangling", "The basic attack is physical damage; the E skill places a summon that continues to breathe fire and is set on fire; the Q skill causes a large amount of fire damage in the background for 10 seconds. Don’t take a stand.", ["fire element"]),
        new("Beidou", "The basic attack is physical damage; pressing the E skill causes thunder damage and causes thunder damage; the Q skill causes thunder damage, activates the thunder shield, and within 15 seconds adds thunder damage and thunder damage to all team characters when their basic attacks and critical hits hit. Don’t take a stand.", ["Thunder element"]),
        new("Autumn", "The basic attack is physical damage; the E skill causes water damage and drains water; the Q skill lasts for 15 seconds and coordinates the team's normal attacks in the background to cause water damage and drain water, and reduces damage to the front desk. Don’t take a stand.", ["water element"]),
        new("elf", "基础攻击为物理伤害；E技能突进造成风伤，可连续使用2次；Q技能持续15秒，期间基础攻击伤害提升并转为风伤、加强自身跳跃，期间应通过[跳跃-普攻]打出下落攻击，但持续损失生命值，退场时解除。", ["wind element"]),
        new("condensed light", "The basic attack is rock attribute; the E skill causes rock damage and places a barrier; the Q skill causes a large amount of rock damage. It can stay on the field for a short time and use the sequence of 3 basic attacks and 1 heavy attack to output.", ["rock element"]),
        new("Keli", "The basic attack is of fire attribute; the E skill causes fire damage and sets fire; the Q skill continuously causes fire damage while standing on the field, lasting up to 10 seconds or until exiting. You can stand on the field for a short time and use normal attacks and heavy attacks to attack alternately.", ["fire element"]),
        new("Zhongli", "The basic attack is physical damage; long press the E skill to generate a shield; the Q skill petrifies the field and causes rock damage. Don’t take a stand.", ["rock element"]),
        new("Fischer", "The basic attack and fall are physical damage, and the full charge of a heavy attack is lightning damage; the E skill places a summon in the background that sustains lightning damage and hangs thunder, lasting 10 seconds, and the cooldown must be manually set to 25 seconds; the Q skill causes lightning damage and refreshes the summon. Don’t take a stand.", ["Thunder element"]),
        new("Bennett", "The basic attack is physical damage; the E skill causes fire damage; the Q skill provides the entire team's attack power bonus and continuous healing within 12 seconds. No station output.", ["fire element"]),
        new("Dadalia", "Basic attacks in the bow form and falling damage are physical damage, and heavy attacks with full charge are water damage; E skill switches to melee form and draws water, press E again to switch to long range; Q skill causes large-scale water damage.", ["water element"]), // todo
        new("Noelle", "The basic attack is physical damage; the E skill generates a shield; the Q skill lasts for 15 seconds to strengthen the output of one's own station and becomes invalid when exiting the field. Can be output during Q period.", ["rock element"]),
        new("Qiqi", "The basic attack is physical damage; the E skill lasts for 15 seconds, causing ice damage and healing characters on the field; the Q skill causes ice damage and adds a curse to the enemy. Within 15 seconds, any character can recover blood when it causes damage to a cursed enemy. Don’t take a stand.", ["ice element"]),
        new("Chongyun", "The basic attack is physical damage; the E skill causes ice damage, and adds ice elements to the melee weapon characters in the team within 12 seconds and increases the speed of basic attacks; the Q skill causes three stages of ice damage. Don’t take a stand.", ["ice element"]),
        new("Ganyu", "The basic attack and fall are physical damage, and the heavy attack is charged ice damage; the E skill causes ice damage and places a taunt that lasts for 5 seconds; the Q skill continues ice damage in the background for 15 seconds and hangs ice. Currently not standing.", ["ice element"]),
        new("Abedo", "The basic attack is physical damage; the E skill places summons in the background to coordinate rock damage; the Q skill causes large-scale rock damage. The default position is the deputy C in the background. The normal cycle is: immediately switch away after releasing E, the summons will be automatically output in the background, and only in critical situations, Q will be used to switch up, and then switch away. Don’t take a stand.", ["rock element"]),
        new("Diona", "The basic attack and fall are physical damage, and the full charge of heavy attack is ice damage; the E skill is long-pressed to generate an ice shield; the Q skill continues to hang ice and heal for 12 seconds. Don’t take a stand.", ["ice element"]),
        new("Mona", "The basic attack is water-based; the E skill places a taunt that lasts for 5 seconds and adds water; the Q skill adds water and causes the enemy to take increased damage for at least 4 seconds. Don’t take a stand.", ["water element"]),
        new("Qingqing", "The basic attack is physical damage; the E skill's displacement causes lightning damage and hangs mines; the Q skill causes lightning damage in a large area. You can stand on the field for a short period of time and use heavy attacks and basic attacks to attack alternately.", ["Thunder element"]),
        new("granulated sugar", "The basic attack is of wind attribute; pressing the E skill causes wind damage and gathers monsters to spread in a small area; the Q skill causes continuous wind damage for 6 seconds and gathers monsters to spread. Don’t take a stand.", ["wind element"]),
        new("Xin Yan", "The basic attack is physical damage; the E skill causes fire damage and generates a shield; the Q skill causes fire damage and knocks you up. The default position is shield physical auxiliary, and the normal cycle is: E opens the shield and sets fire, then cuts away. No station output.", ["fire element"]),   // Todos mixed with "default positioning" text need to be adjusted.
        new("Rosalia", "The basic attack is physical damage; the E skill rushes in and causes ice damage; the Q skill continues to cause ice damage within 8 seconds. Don’t take a stand.", ["ice element"]),
        new("walnut", "The basic attack is physical damage; the E skill strengthens one's own status for 9 seconds, greatly increasing the attack power, changing the basic attack into fire damage, and strengthening the critical hit. It is released when the player exits the field. When the E status ends or is released, it will also increase the critical hits of other teammates for 12 seconds; the Q skill causes area fire damage and restores blood. Can stand during E period.", ["fire element"]),
        new("Maplehara Manyo", "The basic attack is physical damage; the E skill causes wind damage, jumps up, and enables the user to use a falling attack with wind damage and traction effects. A basic attack must be made immediately following E to complete the falling attack; the Q skill continues to cause wind damage within 8 seconds. Don’t take a stand.", ["wind element"]),
        new("Yanfei", "The basic attack is fire attribute; the E skill causes fire damage and hangs fire; the Q skill causes area fire damage. The default positioning is C, the front station leader. The normal cycle is: E then hits hard for normal attack output, and hits one set to cut away. Can stand.", ["fire element"]),
        new("Xiaogong", "The basic attack is physical damage, and the critical attack is charged as fire damage; the E skill lasts for 10 seconds, strengthens the basic attack and turns it into fire damage, and becomes invalid when exiting the field; the Q skill causes fire damage and causes additional fire damage within 10 seconds when other teammates' basic attacks, elemental combat skills, and elemental bursts hit.", ["fire element"]),
        new("Thoma", "The basic attack is physical damage; the E skill rushes in to cause fire damage and generates a shield; the Q skill causes area fire damage and causes the whole team's normal attack to cause area fire damage within 15 seconds. Don’t take a stand.", ["fire element"]),
        new("Yura", "The basic attack is physical damage; pressing the E skill causes ice damage and obtains the cold heart effect, which can be stacked up to 2 times and lasts for 18 seconds; the Q skill causes ice damage and summons a sword of light that follows you, which lasts for up to 7 seconds. During this period, the basic attack hits it to accumulate energy, and when it ends, it will drop to cause a large amount of physical damage, and it will explode immediately when you exit the field.", ["ice element"]), // todo
        new("Thunder General", "The basic attack is physical damage; the E skill causes lightning damage and hangs thunder, and will perform coordinated thunder attribute attacks when teammates attack within 25 seconds; the Q skill causes a large amount of lightning damage, and the basic attack damage will be increased and converted into thunder damage within 7 seconds. When the attack hits, it will restore energy to the entire team, and will be released when exiting. Can stand.", ["Thunder element"]),
        new("Zaomeo", "The basic attack is physical damage; the E skill causes wind damage; the Q skill causes continuous wind damage and heals characters on the field within 12 seconds. No output.", ["wind element"]),
        new("coral palace heart sea", "The basic attack is of water attribute; the E skill places a summon that continuously adds water and heals; the Q skill strengthens one's own standing water and heals. The default positioning is water treatment auxiliary. The normal cycle is: E water treatment, cut away after milking in the background, and switch to Q station to replenish water treatment when necessary. No station output.", ["water element"]),
        new("Goro", "The basic attack and fall are physical damage, and the heavy attack is fully charged as rock damage; the E skill causes rock damage and improves the defense of the front character within 10 seconds; the Q skill causes rock damage in a range and continues to cause rock damage within 9 seconds and improves the defense of the entire team. Don’t take a stand.", ["rock element"]),
        new("Kujo Sora", "The basic attack and fall are physical damage, and the heavy attack with full charge is lightning damage; the E skill causes lightning damage and adds attack to the front desk; the Q skill causes area thunder damage. The default positioning is the thunder attack. The normal cycle is: E adds attack to the main C and then cuts away, and Q only replenishes the thunder or finishes. Don’t take a stand.", ["Thunder element"]),
        new("A fight with Arataki", "The basic attack is physical damage; the E skill throws the summoned object to cause rock damage and taunts the enemy, which lasts for 6 seconds; the Q skill lasts for 11 seconds, during which the basic attack damage is increased and converted into rock damage, and is released when exiting. Recommended station output.", ["rock element"]),
        new("Yae Shenzi", "The basic attack is of thunder attribute; the E skill places a summon with thunder in the background; the Q skill causes a wide range of lightning damage. Don’t take a stand.", ["Thunder element"]),
        new("Kanoin Heizang", "The basic attack is wind-type; the E skill causes wind damage; the Q skill causes large-scale wind damage and slightly gathers monsters. Self-triggered diffusion can enhance the damage of the next E skill", ["wind element"]),
        new("night orchid", "The basic attack and fall are physical damage, and the heavy attack with full charge is water damage; the E skill rushes in, causing water damage and causing water damage; the Q skill frequently causes water damage in the background and increases damage to the front desk. The default positioning is to hang water in the background as deputy C and increase damage. The normal cycle is: E hangs water, then open Q to cut away. Don’t take a stand.", ["water element"]),
        new("Qi Liangliang", "The basic attack is physical damage; the E skill causes grass damage in a range and generates a grass shield; the Q skill causes grass damage in a range. Don’t take a stand.", ["grass element"]),
        new("Eloi", "The basic attack and fall are physical damage, and the full charge of heavy attack is ice damage; the E skill causes ice damage and strengthens its own basic attack and increases the attack power within 10 seconds; the Q skill causes ice damage in an area. Can stand during E period.", ["ice element"]),
        new("Shen He", "The basic attack is physical damage; pressing the E skill causes ice damage and adds normal attack and heavy falling damage to the front desk; the Q skill opens the ice damage field. The default positioning is ice-type special turn. The normal cycle is: before ice C comes on stage, cut Shenhe E and then cut away. Q only fills up before ice C explodes. Don’t take a stand.", ["ice element"]), // todo
        new("Pansy", "The basic attack is physical damage; pressing the E skill causes rock damage; the Q skill causes rock damage and increases the team's normal attack damage within 12 seconds. If you don’t stand, you won’t output.", ["rock element"]),
        new("Kuki Shinobu", "The basic attack is physical damage; the E skill lasts for 12 seconds, provides background range lightning damage and hanging mines, and periodically heals the foreground character; the Q skill causes lightning damage. Don’t take a stand.", ["Thunder element"]),
        new("Kamisato Ayato", "The basic attack is physical damage; the E skill lasts for 6 seconds, during which the normal attack is strengthened into water damage and is drained, and is released when the player exits the field; the Q skill continues to cause water damage for 18 seconds, during which the normal attack damage of all characters is increased.", ["water element"]),
        new("Cole", "The basic attack and fall are physical damage, and the heavy attack with full charge is grass damage; the E skill causes grass damage and background grass damage and hangs grass for 3 seconds; the Q skill lasts for 6 seconds and causes grass damage and hangs grass. Don’t take a stand.", ["grass element"]),
        new("Dolly", "The basic attack is physical damage; the E skill causes multiple thunder damage; the Q skill lasts for 12 seconds, restores energy and heals the foreground character and hangs thunder. Don’t take a stand.", ["Thunder element"]),
        new("Tinari", "The basic attack and fall are physical damage, and the critical attack charge is grass damage; the E skill causes grass damage and taunts within 8 seconds; the Q skill causes multiple grass damage.", ["grass element"]),
        new("Nilu", "The basic attack is physical damage; the two stages of the E skill cause water damage and activate the bloom enhancement state; the Q skill causes water damage and causes water damage. The default positioning is blooming specialized auxiliary. The normal cycle is: E opens the enhanced state in two stages and then cuts away. The double water and double grass team does not stand on the field.", ["water element"]),
        new("Sano", "The basic attack is physical damage; the E skill causes lightning damage and enters the foreground to strengthen the normal attack state; the Q skill prolongs this state. The default positioning is the main C in the front desk. The normal cycle is: after the grass system hangs the grass, Chesano opens E to attack the field hard, and when the state is about to end, open Q to continue the output. Typical long station.", ["Thunder element"]),
        new("Candice", "The basic attack is physical damage; pressing the E skill causes water damage; the Q skill causes water damage and increases the team's normal attack damage within 9 seconds. During this period, melee characters in the team gain water enchantment. Don’t take a stand.", ["water element"]),
        new("Nasida", "The basic attack is grass-type; pressing the E skill will cause continuous grass damage and hanging grass, long pressing cannot adapt and prohibits its use; the Q skill opens the field of increasing damage to the whole team. Don’t take a stand.", ["grass element"]),
        new("Layla", "The basic attack is physical damage; the E skill generates an ice shield and synergistically hangs ice in the background; the Q skill continuously causes ice damage within 12 seconds. Don’t take a stand.", ["ice element"]),
        new("wanderer", "The basic attack is of the wind attribute; the E skill causes wind damage and enters an enhanced state. During this period, basic attacks and heavy attacks are strengthened into higher wind damage. The state lasts for up to 10 seconds. During this period, pressing E again will end the state early; the Q skill causes multiple wind damage, and if cast in the E state, the state will end.", ["wind element"]),
        new("Fa Lushan", "The basic attack and fall are physical damage, and the heavy attack is charged wind damage; the E skill causes wind damage and reduces wind resistance; the Q skill increases wind damage to the entire team and reduces the enemy's wind resistance within 12 seconds. Don’t take a stand.", ["wind element"]),
        new("Yaoyao", "The basic attack is physical damage; the E skill places a summon that hangs grass and heals for 10 seconds; the Q skill lasts for 5 seconds, during which it summons a summon that hangs grass and heals. During this period, it should keep jumping to improve the effect. It will be invalidated when it exits and the summons will be cleared. Don’t take a stand.", ["grass element"]),
        new("elhaysen", "The basic attack is physical damage; after the E skill is turned on, you should use this character to perform basic attacks and hit several times (causing grass damage and hanging grass); the Q skill causes grass damage in a large area. The default positioning is the main C in the front desk. The normal cycle is: after setting up the mine, cut to Alhaysen, then use E to attack the station with a basic attack, and Q to finish and cut away. Can stand.", ["grass element"]),
        new("Disiya", "The basic attack is physical damage; the E skill causes fire damage and hangs fire; after the Q skill is turned on, you should use yourself to perform normal attacks for 4 seconds, during which you cannot hit hard or drop attacks. The default position is the secondary C with fire in the background, and it can also be used to perform basic attacks on the field.", ["fire element"]),
        new("Mika", "The basic attack is physical damage; the E skill causes ice damage and increases the attack speed of the entire team; the Q skill opens the field of healing and increasing attack speed. The default positioning is the attack speed milk assistant, and the normal cycle is: before the physical main C comes to the stage, cut Mica E and then Q to cut away. Don’t take a stand.", ["ice element"]),
        new("kawi", "The basic attack is physical damage; the E skill causes grass damage and activates the enhanced state, and then the character should be used to perform basic attacks several times (causing grass damage); the Q skill strengthens this state and causes grass damage. The default positioning is Bloom's specialized front desk, and the regular cycle is: Bloom team Chekawi opens the E field for a few seconds to detonate the seeds and move away. Short stops are available.", ["grass element"]),
        new("Atractylodes", "The basic attack is grass-type; the E skill causes grass damage and heals it; the Q skill continuously causes grass damage and heals the foreground character within 14 seconds, and will also continue to generate a grass shield during this period. Don’t take a stand.", ["grass element"]),
        new("Lynette", "The basic attack is physical damage; the E skill causes wind damage; the Q skill causes wind damage within 12 seconds and additional damage from other elements it comes into contact with, and can also taunt during the period. Don’t take a stand.", ["wind element"]),
        new("Linney", "The basic attack and fall are physical damage, and the critical attack is charged fire damage; the E skill causes fire damage and hangs fire; the Q skill causes a burst of fire damage. The default positioning is to hit the main C in the foreground. The normal cycle is: after hanging water, Chilini's E connects to the heavy hit output, and Q ends up cutting away. Can stand and hit hard but not equal to A.", ["fire element"]),
        new("Fimini", "The basic attack is physical damage; the E skill causes ice damage, and within 10 seconds, the next 5 basic attacks will cause ice damage, and the power of the last one is strengthened; the Q skill causes ice damage and enters the enhanced state for 10 seconds, strengthening the E skill and resetting and shortening the cooldown. You can continuously play the E skill cycle, and it will be invalid after exiting the field.", ["ice element"]),
        new("Leosley", "The basic attack is of ice attribute; the E skill enters the foreground to strengthen basic attacks and critical hits; the Q skill causes ice damage. The default positioning is the main C of the front station. The normal cycle is: after hanging the element, cut Leo Ousili and open E to attack the station hard, and Q ends and cuts away. Typical site.", ["ice element"]), // todo
        new("Navelle", "The basic attack is water-based; the E skill produces water droplets, and a heavy hit absorbs the water droplets to deliver a strengthened critical hit; the Q skill causes water damage. The default positioning is to hit the main C in the foreground. The normal cycle is: long press Chena Vilet E and then hit the station output, and then switch away when full. Typical long standing field heavy hit C.", ["water element"]),
        new("Charlotte", "The basic attack is ice attribute; pressing the E skill causes area ice damage and 6 seconds of continuous ice damage; the Q skill causes 4 seconds of continuous ice damage and heals the entire team. Don’t take a stand.", ["ice element"]),
        new("Fonina", "The basic attack is physical damage; the E skill clicks in the background to continuously hang water to cause water damage; the Q skill increases the damage to the whole team according to the change of the whole team's health value. The default positioning is to increase the damage of the whole team, the deputy C and the background water. The normal cycle is: E water, then cut away, the main C cuts her in the middle of the output to open Q to increase damage and then cut away. Don’t take a stand.", ["water element"]), // todo
        new("Schiavore", "The basic attack is physical damage; the E skill causes fire damage and continues to heal the foreground character within 12 seconds; the Q skill causes two areas of fire damage. Don’t take a stand.", ["fire element"]),
        new("Navia", "The basic attack is physical damage; clicking the E skill causes rock damage, the closer to the enemy, the higher the damage. You can click it twice in a row; the Q skill causes rock damage to explode. The default positioning is the front rock C, and the regular cycle is: Chenavia's E followed by a basic attack to hit the field, and her Q ends and she cuts away. Can stand.", ["rock element"]),
        new("Jiaming", "The basic attack is physical damage; the E skill jumps up and allows you to use a falling attack with fire damage. You must follow E and immediately perform a normal attack to complete the falling attack; the Q skill causes area fire damage and enters the enhanced state for 12 seconds. During this period, you can use additional E skills, which will expire when you exit the field.", ["fire element"]),
        new("Xianyun", "基础攻击为风属性；E技能造成风伤并飞跃，使用方法为连续点按1-3次，必须紧跟1次普攻完成降落；Q技能持续治疗16秒，期间加强跳跃并为下落攻击附带风伤8次，在次数范围内可使用任意角色以[跳跃-普攻]打出下落攻击进行输出。不站场。", ["wind element"]),
        new("Chiori", "The basic attack is physical damage; the E skill summons a summon in the background that sustains rock damage; the Q skill causes rock damage. The default positioning is rock and deputy C in the background. The normal cycle is: cut away after E, and the rock team fills in the background and does not stand on the field.", ["rock element"]),
        new("Higwen", "The basic attack and fall are physical damage, and the heavy attack is charged water damage; the E skill causes water damage and continues to heal the entire team when pressed; the Q skill causes water damage and heals the entire team. The default positioning is water and milk supplement, and the normal cycle is: E hangs water for treatment and then cuts away, Q when the blood is low. Don’t take a stand.", ["water element"]),
        new("Arecino", "The basic attack is physical damage; the E skill marks the enemy and turns on the enhanced state. After that, the character should be used to perform basic attacks and hit several times, causing fire damage and setting fire; the Q skill causes fire damage and restores blood. The default positioning is the main C in the front station. The normal cycle is: hang water or cut behind the ice. Arecino opens E to attack the station with a basic attack, and Q ends and cuts away. Typical station, self-bred blood.", ["fire element"]),
        new("Sethos", "The basic attack's general attack and falling damage are physical damage, and the heavy attack is charged thunder damage; the E skill causes area thunder damage and retreats; the Q skill enters the enhanced state for 8 seconds, during which its own basic attack becomes thunder damage and is treated as a heavy hit damage. During this period, heavy attacks cannot be used, and will be released after exiting the field.", ["Thunder element"]),
        new("Clolinde", "The basic attack is physical damage; the E skill enters a state that strengthens the basic attack and heavy hits and sucks blood. The basic attack and heavy hits cause thunder damage and hang thunder; the Q skill causes thunder damage. The default positioning is the main C of the front station. The normal cycle is: hang the element, then cut Clolinde and open E to attack the station hard, and Q ends and cuts away. Typical site.", ["Thunder element"]), // todo
        new("Amelie", "基础攻击为物理伤害；E技能放置后台持续草伤的机关；Q技能造成草伤并强化草伤。默认定位为后台草副C，常规循环为：E后切走，燃烧/激化队补草不站场。", ["grass element"]),
        new("Katsina", "The basic attack is physical damage; press the E skill to cause rock damage and continue the rock damage in the background; long press the E skill to enter the gyro state, during which it will strengthen its basic attack up to 6 times to cause area rock damage; the Q skill will cause area rock damage. Don’t take a stand.", ["rock element"]),
        new("Kinic", "The basic attack is physical damage; press the E skill to enter a state of enhanced heavy attack, during which you can press E again to cause a large amount of grass damage; the Q skill bursts the grass damage. The default positioning is to hit the main C in the foreground. The normal cycle is: Ceckinic receives E and hits hard on the field. You can press E again to explode, Q to finish, and end to cut away. Don't use E when you are invincible, otherwise you will be displaced from the battlefield.", ["grass element"]), // todo
        new("Marani", "The basic attack is water attribute; the E skill enters the collision state and is exposed to water; the Q skill causes water damage. The default positioning is to collide with the main C at the front desk. The normal cycle is: after setting fire, Chemalani drives E to collide with the station, and then ends the cut away.", ["water element"]), // todo
        new("Xinonen", "The basic attack is physical damage; the E skill is temporarily unavailable and should not be used alone. It can only be used in the sequence where E is followed by two basic attacks to hit the enemy to activate resistance reduction; the Q skill automatically heals the entire team or causes rock damage. The default positioning is resistance reduction and treatment auxiliary. The normal cycle is: Cheshinonin E receives two basic attacks and then cuts away, and Q is replenished when the blood is low. Don’t take a stand.", ["rock element"]), // todo
        new("Chaska", "The basic attack and fall are physical damage, and the full charge of a heavy attack is wind damage; press the E skill to enter the suspended state for 10 seconds, during which period, press and hold for 2 seconds to hit hard to cause wind damage and teammate elemental damage. It should not be played for the full 10 seconds, but press E after the 4th heavy hit to end the suspension early; Q skill wind damage burst.", ["wind element"]),
        new("Oloran", "The basic attack and fall are physical damage, and the heavy attack is fully charged as thunder damage; the E skill causes thunder damage and hangs mines; the Q skill causes range thunder damage and continues to taunt within 9 seconds, causing thunder damage and hanging mines. Don’t take a stand.", ["Thunder element"]),
        new("Mavica", "The basic attack is physical damage; pressing the E skill will continuously cause fire damage within 12 seconds, or long pressing will change one's basic attack into fire damage within 7 seconds. The cooldown must be manually set to 15 seconds; the Q skill causes a large amount of fire damage in the area, and increases the damage of its own basic attack and critical attack within 7 seconds, and will become invalid after exiting the field. The Q skill requires team members, including yourself, to consume night soul points or basic attacks to charge it.", ["fire element"]),
        new("Sitrali", "The basic attack is ice attribute; the E skill turns on the ice damage shield and continues to cause ice damage and ice damage when the night soul value is greater than 50; the Q skill causes ice damage and restores the night soul value. Don’t take a stand.", ["ice element"]),
        new("blue inkstone", "The basic attack is wind attribute; click the E skill to dash forward and generate a wind shield; the Q skill causes wind damage and gathers monsters. Don’t take a stand.", ["wind element"]),
        new("Dreaming about Yue Ruixi", "The basic attack is of the wind attribute; the E skill enters the suspended state for 5 to 10 seconds or until E is pressed again, it will automatically cause wind damage while it is on the scene and increase the spread damage of the whole team, but it cannot hit hard with normal attacks. During this period, it should keep walking left and right alternately, and it will be ineffective when it exits the field; the Q skill causes wind damage and lasts for 12 seconds to generate unstable wind damage and treatment. Only use the E skill mechanism for output.", ["wind element"]),
        new("Ian Shan", "The basic attack is physical damage; the E skill rushes forward to cause thunder damage, and only one basic attack within 5 seconds will cause additional range thunder damage; the Q skill causes lightning damage and adds attack to the front desk within 12 seconds. You need to E first, then basic attack once, and finally Q to maximize the bonus attack effect. Don’t take a stand.", ["Thunder element"]),
        new("Varesa", "The basic attack is thunder; press the E skill to dash forward to cause thunder damage and strengthen the falling attack; the Q skill causes a large amount of thunder damage. The default positioning is to drop the main C in the foreground. The regular cycle is: cut Varesa's E and then drop to attack the station, Q to finish, and end to cut away.", ["Thunder element"]), // todo
        new("Aikefei", "The basic attack is physical damage; pressing the E skill causes ice damage and continues to cause ice damage and ice damage in the background for 20 seconds; the Q skill causes ice damage and heals the entire team and continues to heal the foreground characters within 9 seconds. Don’t take a stand.", ["ice element"]),
        new("ifa", "The basic attack is wind attribute; the E skill enters the floating state for up to 10 seconds or until E is pressed again. During this period, it strengthens its own basic attack to cause wind damage and heals the entire team. After stopping the basic attack, you must press E again to ensure timely landing. You cannot cut people before landing; Q skill causes wind damage and gathers monsters. Don’t take a stand.", ["wind element"]),
        new("Kirk", "The basic attack is physical damage; click the E skill to turn on the enhanced state for about 8 seconds. During this period, your basic attack becomes ice damage. It should be output at a ratio of more than 2 parts of normal attack and 1 part of critical attack. During this period, you should cast additional Q skills to obtain the effect of strengthening the normal attack. Press and hold the E skill to accumulate special energy; the Q skill causes a large amount of ice damage in a wide area.", ["ice element"]),
        new("Thalia", "The basic attack is physical damage; click the E skill to place a trap, which will explode when the enemy touches it, causing water damage; the Q skill causes water damage and provides attack speed bonus and shield. The default positioning is water attack speed shield auxiliary. The normal cycle is: before the main C comes on stage, cut Talia E and then cut away, and Q supplements the attack speed shield. Don’t take a stand.", ["water element"]),
        new("Inev", "The basic attack is physical damage; the E skill opens a shield and continues to cause lightning damage and lightning damage within 20 seconds; the Q skill causes a large amount of lightning damage and refreshes the E duration. Don’t take a stand.", ["Thunder element", "Moon sign"]),
        new("La Uma", "The basic attack is grass-type; click the E skill to expand the field that follows the foreground to continuously hang grass and reduce water and grass resistance; the Q skill increases the team's bloom reaction damage. The default positioning is Bloom's special turn, and the normal cycle is: E spreads the field and then cuts away, and the Bloom team's leader opens Q before C outputs. Don’t take a stand.", ["grass element", "Moon sign"]), // todo
        new("films", "The basic attack is physical damage; the E skill is in the enhanced state for 10 seconds, during which the basic attacks and heavy attacks become thunder damage, and cannot be attacked from the ground. During the period, additional E skills and Q skills can be used, and the enhancement is lost when off the field; the Q skill causes multiple ranges of thunder damage. Can stand.", ["Thunder element", "Moon sign"]),
        new("Aino", "The basic attack is physical damage; the E skill causes water damage and rushes to the enemy and draws water; the Q skill lasts for 14 seconds, causing water damage and drawing water in the background. Don’t take a stand.", ["water element", "Moon sign"]),
        new("neffel", "The basic attack is grass-type; the E skill rushes into a state of enhanced heavy attack, during which the heavy attack causes grass damage and consumes the grass dew of the team; the Q skill causes grass damage. The default positioning is to hit the main C in the foreground. The normal cycle is: lay water grass to trigger Moon Bloom, accumulate grass dew, then switch to Neffel to open E, hit the station to output two or three rounds and cut away. A typical short pitch, do not cut her stance when there is no grass exposed.", ["grass element", "Moon sign"]), // todo
        new("Dulin", "The basic attack is physical damage; the E skill needs to be followed by a basic attack after being pressed to complete the activation, causing fire damage and recovering energy; the Q skill causes fire damage and activates background continuous fire damage. The default positioning is the background fire deputy C. The normal cycle is: E connects to the basic attack, then starts the Q to cut away, and the background continues to fire for reaction. Don’t take a stand.", ["fire element"]),
        new("Yakota", "The basic attack and fall are physical damage, and the heavy attack with full charge is wind damage; the E skill is difficult to adapt and is forbidden to be used; the Q skill is wind damage and will continue to heal the front and backstage members with the lowest health within 12 seconds. Don’t take a stand.", ["wind element", "Moon sign"]),
        new("Colombia", "The basic attack is water-based; the E skill continuously causes water damage and water damage within 25 seconds; the Q skill causes water damage and provides Moonlight damage to the entire team within 20 seconds. If there are grass characters and other moon characters in the team, you can use heavy attacks intermittently for output.", ["water element", "Moon sign"]),
        new("Zibai", "The basic attack is physical damage; the E skill turns on the enhanced state, and then the character should be used to perform basic attacks to hit several times (causing rock damage), during which E will be replaced by a powerful rock damage attack; the Q skill causes rock damage and prolongs the state. The default positioning is C, the front station master. The normal cycle is: after hanging water, Chez opens E for free and attacks the station hard. Press E again when it lights up. Q can be released at will in the E state. When full, cut away. Typical long station.", ["rock element", "Moon sign"]), // todo
        new("yeloya", "The basic attack is physical damage; the E skill causes rock damage; the Q skill causes rock damage and enhances the rock elemental damage of the foreground character within 20 seconds and adds a critical hit to the rock damage of the entire team. Don’t take a stand.", ["rock element", "Moon sign"]),
        new("Falga", "The basic attack is physical damage; the E skill causes mixed damage and activates the enhanced state for 12 seconds. During this period, the basic attack changes to mixed damage and you can use additional E skills (causing mixed damage), but cannot perform falling attacks and will be ineffective at the end; the Q skill causes mixed damage. Only output during E skill. Mixed damage refers to wind damage plus elemental damage from teammates", ["wind element"]),
        new("Linea", "The basic attack and fall are physical damage, and the full charge of heavy attack is rock damage; the E skill summons a summon that lasts for 25 seconds, providing continuous rock damage and reducing rock resistance; the Q skill summons or refreshes the summon and heals the entire team, and continues to heal characters on the field for 12 seconds. Don’t take a stand.", ["rock element", "Moon sign"]),
        new("Lorne", "The basic attack is physical damage; the E skill turns on the enhanced state, and then the character should be used to perform basic attacks several times (causing ice damage and causing ice damage). During this period, E will be replaced by a powerful ice damage attack. The higher the teammate's background damage, the higher the bonus; the Q skill consumes the accumulation to cause an ice damage burst. The default position is the front station and the main C. The normal cycle is: after teammates damage the background, Cheloun opens E and attacks the station hard. Press E again when it lights up. Q ends and cuts away. A typical position, relying on the output of teammates in the background.", ["ice element"]), // todo
        new("Nico", "The basic attack is fire attribute; the E skill increases the attack of the whole team and opens the shield; the Q skill causes fire damage and follows the front desk to coordinate attacks. The default positioning is to attack the shield and turn, and the normal cycle is: before the main C comes to the stage, it can cut through the enemy with E, and Q can supplement the coordinated damage. Don't stand on the field, E starts and goes.", ["fire element"]), // todo
        new("Brennie", "The basic attack is wind attribute; the E skill causes wind damage and increases damage to the front desk; the Q skill follows the front desk and continuously causes wind damage and hangs the wind. The default positioning is to increase wind damage, and the normal cycle is: E adds damage to the main C and then cuts away, Q supplements the wind damage and hangs the wind for diffusion. Don’t take a stand.", ["wind element"]), // todo
        new("sandonie", "The basic attack and fall are physical damage, and the critical hit is ice damage; the E skill causes ice damage and recovers the energy of the critical hit; the Q skill causes a burst of ice damage. The default positioning is to hit the main C in the foreground. The normal cycle is: Chesandone hits the field hard. When the heavy hit is weak, press E to recover and continue to hit hard. Q ends and cuts away. Typical heavy attack position, relying on the thunder element for teammates to hang mines.", ["ice element", "Star Wedge"]),  // todo
        new("Arosha", "The basic attack is physical damage; the E skill causes range lightning damage; the Q skill continues lightning damage and taunts within 14 seconds, and heals the front desk and increases the front desk's attack power. Don’t take a stand.", ["Thunder element"]),
        new("Odetta", "The basic attack is physical damage; the E skill summon provides ice damage in the background for 20 seconds, and after casting, an additional E skill (which deals powerful ice damage) is obtained, which should be cast immediately within 6 seconds; the Q skill causes ice damage and increases the own starlight reaction damage within 20 seconds. Don’t take a stand.", ["ice element", "Star Wedge"]),
        new("Weisner", "The basic attack is physical damage; the E skill causes wind damage and activates the enhanced state for 15 seconds, during which the basic attack becomes wind damage and additional E skills can be used; the Q skill causes area wind damage.", ["wind element", "Star Wedge"]),
        new("Woyanisa", "The basic attack is water attribute; the E skill causes area water damage and causes continuous water damage within 16 seconds, during which it also reduces the enemy's water element resistance and ice element resistance, and can continue to heal the front desk character during this period; the Q skill causes area water damage, and when in the E skill state, the damage caused will be further increased. Don’t take a stand.", ["water element"]),
        new("Medea", "The basic attack is thunder. Press the E skill to cause a range of thunder damage and cause continuous thunder damage in the background within 25 seconds, or long press to cause a range of thunder damage and enter an overload state for 25 seconds. During the overload period, when the team triggers the superconducting reaction, the damage of its own heavy hits will be increased; the Q skill causes a range of thunder damage.", ["Thunder element", "Star Wedge"]),
        new("Valery", "The basic attack is physical damage; the E skill causes area thunder damage and activates the thunder shield, and turns one of its own heavy hits into area thunder damage, which should be dealt immediately; the Q skill causes area thunder damage, and causes continuous background area thunder damage within 12 seconds. Not taking a stand", ["Thunder element"]),
    ];

    /// <summary>
    /// Description of elemental reactions
    /// </summary>
    private static readonly List<TagPairProfile> TagPairs =
    [
        new("fire element", "water element", "Evaporate: Increase the damage of this attack"),
        new("fire element", "ice element", "Melt: Increase the damage of this attack"),
        new("fire element", "Thunder element", "Overload: Additional upheaval damage"),
        new("water element", "Thunder element", "Electric shock: additional continuous damage"),
        new("ice element", "Thunder element", "Superconducting: Adds upheaval damage and reduces enemy physical resistance"),
        new("water element", "ice element", "Freeze: Control the enemy. Blunt hits while frozen can trigger ice-breaking damage."),
        new("wind element", "water element", "Diffusion: Triggered by the wind element, it adds upheaval damage and spreads water elements to surrounding enemies."),
        new("wind element", "fire element", "Diffusion: Triggered by the wind element, it adds catastrophic damage and spreads the fire element to surrounding enemies."),
        new("wind element", "ice element", "Diffusion: Triggered by the wind element, it adds upheaval damage and spreads ice elements to surrounding enemies."),
        new("wind element", "Thunder element", "Diffusion: Triggered by the wind element, it adds catastrophic damage and spreads the thunder element to surrounding enemies."),
        new("rock element", "water element", "Crystallization: Generates a water elemental shield"),
        new("rock element", "fire element", "Crystallization: Generates a fire elemental shield"),
        new("rock element", "ice element", "Crystallization: Generates an ice elemental shield"),
        new("rock element", "Thunder element", "Crystal: Generates thunder elemental shield"),
        new("grass element", "fire element", "Burning: Produces continuous fire element damage"),
        new("grass element", "water element", "Bloom: Generate grassland cores, which will explode in a delayed manner and cause grass element damage. When the grassland core encounters the fire element, it changes to 'Fierce Bloom', and when it encounters the thunder element, it changes to 'Super Bloom', both of which increase the damage."),
        new("grass element", "Thunder element", "激化：进入激化状态，提高后续草/雷属性伤害"),
    ];

    /// <summary>
    /// Legal tags: Seven Elements + Moon Sign (Moon Reaction System) + Star Wedge (Star Reaction System)
    /// </summary>
    private static readonly HashSet<string> ValidTags = ["fire element", "water element", "wind element", "Thunder element", "grass element", "ice element", "rock element", "Moon sign", "Star Wedge"];

    static AvatarProfiles()
    {
        // Name must be a standard character name. If it is written incorrectly, an exception will be thrown to prevent the description from being found to match after going online.
        var knownNames = DefaultAutoFightConfig.CombatAvatarNames;
        var invalidNames = Profiles.Where(p => !knownNames.Contains(p.Name)).Select(p => p.Name).ToList();
        if (invalidNames.Count > 0)
        {
            throw new Exception($"There is an illegal character name in AvatarProfiles (not in the combat_avatar.json list): {string.Join('、', invalidNames)}");
        }

        // The tag must be legal, and each item must have one and only one element tag (the team section of AutoComboBuildPrompts relies on it to restore the "X element role" prefix)
        var invalidTags = Profiles.SelectMany(p => p.Tags).Where(t => !ValidTags.Contains(t)).Distinct().ToList();
        if (invalidTags.Count > 0)
        {
            throw new Exception($"Illegal tags in AvatarProfiles: {string.Join('、', invalidTags)}");
        }

        var badElementCount = Profiles.Where(p => p.Tags.Count(t => t.EndsWith("element")) != 1).Select(p => p.Name).ToList();
        if (badElementCount.Count > 0)
        {
            throw new Exception($"The following roles in AvatarProfiles have missing or more than one element tag: {string.Join('、', badElementCount)}");
        }

        // Tag pairs are also required to be composed of legal tags, and the same tag pair (regardless of order) is not allowed to be entered repeatedly.
        var invalidPairTags = TagPairs.SelectMany(p => new[] { p.TagA, p.TagB }).Where(t => !ValidTags.Contains(t)).Distinct().ToList();
        if (invalidPairTags.Count > 0)
        {
            throw new Exception($"Illegal tags in TagPairs: {string.Join('、', invalidPairTags)}");
        }

        var dupPairs = TagPairs
            .GroupBy(p => string.CompareOrdinal(p.TagA, p.TagB) <= 0 ? (p.TagA, p.TagB) : (p.TagB, p.TagA))
            .Where(g => g.Count() > 1)
            .Select(g => $"{g.Key.Item1} × {g.Key.Item2}")
            .ToList();
        if (dupPairs.Count > 0)
        {
            throw new Exception($"Duplicate tag pairs exist in TagPairs: {string.Join('、', dupPairs)}");
        }
    }

    /// <summary>
    /// Get the character file, if missing, return null
    /// When there is a description override, the composite file is returned: built-in Tags + override Description; when there is no such role built-in, Tags is empty (only the downgrade path of the name is listed)
    /// </summary>
    public static AvatarProfile? TryGet(string name, List<AvatarProfile>? descriptionOverrides = null)
    {
        var builtIn = Profiles.FirstOrDefault(p => p.Name == name);
        var overrideDesc = descriptionOverrides?.FirstOrDefault(p => p.Name == name)?.Description;
        if (overrideDesc != null)
        {
            return builtIn == null ? new AvatarProfile(name, overrideDesc, []) : builtIn with { Description = overrideDesc };
        }

        return builtIn;
    }

    /// <summary>
    /// Take the adapted description of the character: if the basic attack sentence contains a heavy hit with power (both are archers), replace this sentence with a description of the unsuitable heavy hit.
    /// </summary>
    internal static string GetAdaptedDescription(AvatarProfile profile)
    {
        var separatorIndex = profile.Description.IndexOf('；');
        if (separatorIndex < 0)
        {
            return profile.Description;
        }
        var firstSentence = profile.Description[..separatorIndex];
        if (firstSentence.Contains("basic attack") && firstSentence.Contains("Blow") && firstSentence.Contains("Accumulate power"))
        {
            return "Basic attack, general attack and drop are physical damage. The heavy attack of the archer character cannot be adapted for the time being and is prohibited from use." + profile.Description[separatorIndex..];
        }
        return profile.Description;
    }

    /// <summary>
    /// Get the cross description of two tags, the order does not matter, return null if not entered
    /// </summary>
    public static string? TryGetTagPair(string tagA, string tagB)
    {
        return TagPairs.FirstOrDefault(p => p.TagA == tagA && p.TagB == tagB || p.TagA == tagB && p.TagB == tagA)?.Description;
    }

    /// <summary>
    /// Enumerate the entered cross descriptions according to the tags of team members, and return the key and description in pairs
    /// The written form of the key (such as "fire × water") must be consistent with the literal value of the gateway list rules[].cases[].keys, and the prompt word paragraph is shared with the request envelope
    /// </summary>
    internal static List<(string Key, string Description)> GetTeamTagPairs(List<string> avatarNames)
    {
        var tags = avatarNames
            .Select(name => TryGet(name)?.Tags)
            .Where(t => t != null)
            .SelectMany(t => t!)
            .Distinct()
            .ToList();

        var pairs = new List<(string Key, string Description)>();
        for (var i = 0; i < tags.Count; i++)
        {
            for (var j = i + 1; j < tags.Count; j++)
            {
                var description = TryGetTagPair(tags[i], tags[j]);
                if (description != null)
                {
                    // Remove the "Element" suffix from element tags, and keep the remaining tags (Moon Sign/Star Wedge) as they are.
                    pairs.Add(($"{tags[i].Replace("element", "")} × {tags[j].Replace("element", "")}", description));
                }
            }
        }

        return pairs;
    }
}