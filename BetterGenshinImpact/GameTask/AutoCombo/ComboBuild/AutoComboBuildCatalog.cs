using BetterGenshinImpact.GameTask.AutoFight.Model;
using CsTrees;
using CsTrees.Blackboard;
using CsTrees.FluentBuilder;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;

namespace BetterGenshinImpact.GameTask.AutoCombo.ComboBuild;

/// <summary>
/// Automatic combo behavior catalog
/// The factory method will be converted into an LLM tool call method by the CsTrees.MEAI source generator.
/// Therefore, the method signature and [Description] are the action vocabulary visible to LLM and should be modified with caution.
/// </summary>
public class AutoComboBuildCatalog(Avatar[] avatars) : IBehaviourCatalog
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

    [Description("Use elemental combat skill E: If the target character is not present, switch to that character first and then release the combat skill. Note: This action does not check the cooling status, and calling it during cooling is an invalid key. ReturnSuccess")]
    public UseSkill UseSkill(
        string name,
        [Description("Character name")] string avatarName,
        [Description("Whether to long press")] bool hold)
        => new(name, GetAvatarByName(avatarName), hold);

    [Description("检查并使用元素战技E：先检测目标角色E是否就绪，冷却中返回Failure；就绪则释放并返回Success。优先用本动作代替单步IsSkillReady+UseSkill组合，未就绪时不会假成功堵死优先级")]
    public UseSkillIfReady UseSkillIfReady(
        string name,
        [Description("Character name")] string avatarName,
        [Description("Whether to long press")] bool hold,
        Blackboard blackboard)
        => new(name, GetAvatarByName(avatarName), hold, blackboard);

    [Description("Use Elemental Burst Q: If the target character is not present, switch to that character first and then release Burst. Note: When the energy is insufficient or cooling, it will be silently skipped internally but still return to Success and do nothing. ReturnSuccess")]
    public UseBurst UseBurst(
        string name,
        [Description("Character name")] string avatarName)
        => new(name, GetAvatarByName(avatarName));

    [Description("Query whether the E skill is ready: Success is returned when ready, Failure is returned during cooling.")]
    public IsSkillReady IsSkillReady(
        string name,
        [Description("Character name")] string avatarName,
        Blackboard blackboard)
        => new(name, GetAvatarByName(avatarName), blackboard);

    [Description("To check whether Q Burst is ready: the on-field character detects the central icon, the off-field character detects the right team bar icon, if ready it returns Success, if not ready it returns Failure. Don't cut anyone")]
    public IsBurstReady IsBurstReady(
        string name,
        [Description("Character name")] string avatarName)
        => new(name, GetAvatarByName(avatarName));

    [Description("检查并使用元素爆发Q：先检测目标角色Q是否就绪，未就绪返回Failure（不切人、不按键）；就绪则切换到该角色并释放，返回Success。优先用本动作代替单步IsBurstReady+UseBurst组合，未就绪时不会假成功堵死优先级")]
    public UseBurstIfReady UseBurstIfReady(
        string name,
        [Description("Character name")] string avatarName)
        => new(name, GetAvatarByName(avatarName));

    [Description("Basic attack: Press the left button continuously for 1 second to attack. Basic actions. ReturnSuccess")]
    public Attack Attack(
        string name,
        [Description("Character name; if not present, the character will be switched to that character first")] string avatarName)
        => new(name, GetAvatarByName(avatarName), 1);

    [Description("Heavy attack: Press and hold the left button for 1 second to charge up the attack. Basic actions. ReturnSuccess")]
    public Charge Charge(
        string name,
        [Description("Character name; if not present, the character will be switched to that character first")] string avatarName)
        => new(name, GetAvatarByName(avatarName), 1);

    [Description("Walk in the specified direction for the specified number of seconds. Basic actions. ReturnSuccess")]
    public Walk Walk(
        string name,
        [Description("Character name; if not present, the character will be switched to that character first")] string avatarName,
        [Description("行走方向，只能是w(前)/a(左)/s(后)/d(右)之一")] string direction,
        [Description("Number of seconds to continue walking")] double seconds)
        => new(name, GetAvatarByName(avatarName), direction, seconds);

    [Description("Sprint for the specified number of seconds. Basic actions. ReturnSuccess")]
    public Dash Dash(
        string name,
        [Description("Character name; if not present, the character will be switched to that character first")] string avatarName,
        [Description("Number of seconds to continue sprinting")] double seconds)
        => new(name, GetAvatarByName(avatarName), seconds);

    [Description("Jump once. Basic actions. ReturnSuccess")]
    public Jump Jump(
        string name,
        [Description("Character name; if not present, the character will be switched to that character first")] string avatarName)
        => new(name, GetAvatarByName(avatarName));
    [Description("First check the elemental combat skill E of the character, return Failure during cooling, release when ready, and then open a scope that cycles the action sequence according to the duration. After opening, you need to add action sub-nodes in it in sequence. The sequence will be executed in a loop for the specified number of seconds. Failure of the sub-node will be skipped, and Success will be returned when the time is up.")]
    public UseSkillIfReadyThenDoActionsByDuration UseSkillIfReadyThenDoActionsByDuration(
        [Description("The node name should be accompanied by the site seconds.")] string name,
        [Description("Character name")] string avatarName,
        [Description("Whether to long press the combat skill")] bool hold,
        [Description("Station seconds")] double seconds,
        IEnumerable<Behaviour> children,
        Blackboard blackboard)
        => new(name, GetAvatarByName(avatarName), hold, seconds, children, blackboard);

    [Description("First check the elemental combat skill E of the character, return Failure when cooling, and release when ready. Then open a scope that cycles the action sequence by number of times. After opening, you need to add action sub-nodes in it in sequence. The sequence will be executed cyclically for the specified number of rounds. Failure of the sub-node will be skipped, and Success will be returned after the number of rounds is completed.")]
    public UseSkillIfReadyThenDoActionsByCount UseSkillIfReadyThenDoActionsByCount(
        [Description("The node name should be accompanied by the station round number.")] string name,
        [Description("Character name")] string avatarName,
        [Description("Whether to long press the combat skill")] bool hold,
        [Description("Number of rounds of loop execution")] int times,
        IEnumerable<Behaviour> children,
        Blackboard blackboard)
        => new(name, GetAvatarByName(avatarName), hold, times, children, blackboard);

    [Description("First check the element of the character to explode Q. If it is not ready, it will return Failure. If it is ready, it will be released. Then open a scope that loops the action sequence according to the duration. After opening, you need to add action sub-nodes in it in sequence. The sequence will be executed in a loop for the specified number of seconds. If the sub-node fails, it will be skipped. When the time is up, Success will be returned.")]
    public UseBurstIfReadyThenDoActionsByDuration UseBurstIfReadyThenDoActionsByDuration(
        [Description("The node name should be accompanied by the site seconds.")] string name,
        [Description("Character name")] string avatarName,
        [Description("Station seconds")] double seconds,
        IEnumerable<Behaviour> children,
        Blackboard blackboard)
        => new(name, GetAvatarByName(avatarName), seconds, children, blackboard);

    [Description("First check the element of the character to explode Q. If it is not ready, it will return Failure. If it is ready, it will be released. Then open a scope that loops the action sequence by number of times. After opening, you need to add action sub-nodes in it in sequence. The sequence will be executed cyclically for the specified number of rounds. Failure of the sub-node will be skipped. Success will be returned after the number of rounds is completed.")]
    public UseBurstIfReadyThenDoActionsByCount UseBurstIfReadyThenDoActionsByCount(
        [Description("The node name should be accompanied by the station round number.")] string name,
        [Description("Character name")] string avatarName,
        [Description("Number of rounds of loop execution")] int times,
        IEnumerable<Behaviour> children,
        Blackboard blackboard)
        => new(name, GetAvatarByName(avatarName), times, children, blackboard);
}
