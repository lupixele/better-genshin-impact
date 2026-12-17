using BetterGenshinImpact.GameTask.AutoCombo.ComboBuild;
using BetterGenshinImpact.GameTask.AutoFight.Model;
using CsTrees;
using CsTrees.Blackboard;
using System;

namespace BetterGenshinImpact.GameTask.AutoCombo;

/// <summary>
/// Products of a build session: Hold Combo Behavior Tree Builder, Bottom Attack Behavior Tree Builder, Blackboard, Team Members at Build and Build Metadata
/// The team member list is injected into the Catalog with the builder (the node target role is parsed by name during construction),
/// The consumer takes over the team members through CombatScenes.FromAvatars (verifies that the current team in the game is consistent and resets the member status),
/// Then build a tree of new node instances through BindAndBuild
/// </summary>
public sealed record ComboTreeSession
{
    /// <summary> Combo behavior tree builder, repeated Build will produce a new node instance each time </summary>
    public required AutoComboBuildBuilder Builder { get; init; }

    /// <summary>The blackboard bound during tree creation currently has no runtime status, and the scope is reserved for future shared state between nodes</summary>
    public required Blackboard Blackboard { get; init; }

    /// <summary>
    /// A thorough attack behavior tree builder
    /// </summary>
    public required AutoComboBuildFallbackBuilder FallbackBuilder { get; init; }

    /// <summary>The team member instance identified during tree creation. Avatar status modifications during tree creation (such as ManualSkillCd) are carried with the instance to runtime</summary>
    public required Avatar[] Avatars { get; init; }

    /// <summary>Creation completion time</summary>
    public DateTimeOffset BuiltAt { get; init; }

    /// <summary>
    /// Build a new behavior tree: clear the blackboard (reset the key value status of the last run) → reset the last battle status of team members → Build (generate a new node instance each time, and the status within the node is naturally reset with the instance)
    /// Team consistency check and member status reset have been completed by CombatScenes.FromAvatars on takeover
    /// </summary>
    public (Behaviour ComboTree, Behaviour FallbackTree) BindAndBuild()
    {
        Blackboard.Clear();
        foreach (var avatar in Avatars)
        {
            avatar.ResetSkillCdRecord();
        }

        var comboTree = Builder.Build();
        var fallbackTree = FallbackBuilder.Build();
        return (comboTree, fallbackTree);
    }
}
