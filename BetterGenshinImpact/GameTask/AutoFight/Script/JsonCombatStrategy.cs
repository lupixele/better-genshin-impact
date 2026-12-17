using System.Collections.Generic;
using System.Linq;

namespace BetterGenshinImpact.GameTask.AutoFight.Script;

/// <summary>
/// JSON battle strategy — top-level model
/// </summary>
public class JsonCombatStrategy
{
    public JsonInfo Info { get; set; } = new();
    public List<JsonAction> Actions { get; set; } = [];

    /// <summary>
    /// Merge and remove duplication from the Character fields of all action nodes to obtain a list of characters involved in the strategy.
    /// </summary>
    public List<string> GetCharacterNames()
    {
        return Actions
            .Select(a => a.Character)
            .Where(c => !string.IsNullOrEmpty(c))
            .Distinct()
            .ToList();
    }
}

/// <summary>
/// policy meta information
/// </summary>
public class JsonInfo
{
    /// <summary>Policy Name</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Author</summary>
    public string Author { get; set; } = string.Empty;

    /// <summary>Custom configuration</summary>
    public Dictionary<string, object>? Config { get; set; }

    /// <summary>Pre-battle action list</summary>
    public List<string> PreActions { get; set; } = [];
}

/// <summary>
/// single action node
/// </summary>
public class JsonAction
{
    /// <summary>
    /// Action name (optional): used for log output, querying execution history by name (since/count/last-exec) and hyphen merging of conditional lexics;
    /// The same name as the built-in conditional function is not allowed, and it is not allowed to contain commas or characters that cannot be parsed as conditional identifiers (verified when parsing the policy)
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The name of the character who performed the action (if empty, use the current character) </summary>
    public string Character { get; set; } = string.Empty;

    /// <summary>Action command string (such as: keydown(VK_LBUTTON), wait(1), keyup(VK_LBUTTON)) </summary>
    public string Action { get; set; } = string.Empty;

    /// <summary>Trigger condition</summary>
    public JsonCondition Condition { get; set; } = new();

    /// <summary>Action index (for sorting and referencing) </summary>
    public int Index { get; set; }

    /// <summary>
    /// After the action is executed, ensure that the E skill enters the cooldown (released successfully) and retry at most 3 times.
    /// </summary>
    public bool EnsureCast { get; set; } = false;

    /// <summary>
    /// Extra priority entries: the same action has different priority positions under different conditions
    /// The main loop will expand these entries together with the original actions, sort them by priority and then check them in sequence.
    /// </summary>
    public List<JsonMorePriority> MorePriorities { get; set; } = [];
}

/// <summary>
/// Action trigger conditions
/// </summary>
public class JsonCondition
{
    /// <summary>Conditional expression (such as: t>5 && q-ready()) </summary>
    public string Expression { get; set; } = string.Empty;
}

/// <summary>
/// Extra priority entries: the same action has different priority positions under different conditions
/// </summary>
public class JsonMorePriority
{
    /// <summary>Conditional expression</summary>
    public string Expression { get; set; } = string.Empty;

    /// <summary>Priority value (the smaller the priority) </summary>
    public int Priority { get; set; }
}
