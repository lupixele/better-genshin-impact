using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Microsoft.Extensions.Logging;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.AutoFight.Script;

/// <summary>
/// JSON combat strategy parser
/// </summary>
public static class JsonCombatStrategyParser
{
    /// <summary>
    /// Parse JSON battle strategy from file
    /// </summary>
    /// <param name="path">Policy file path</param>
    /// <returns>Based combat strategy</returns>
    /// <exception cref="FileNotFoundException">File does not exist</exception>
    /// <exception cref="InvalidOperationException">Parse failure or format error</exception>
    public static JsonCombatStrategy ParseFile(string path)
    {
        if (!File.Exists(path))
        {
            Logger.LogError("JSON battle strategy file does not exist: {Path}", path);
            throw new FileNotFoundException("JSON battle strategy file does not exist", path);
        }

        var json = File.ReadAllText(path);
        return Parse(json);
    }

    /// <summary>
    /// Parse battle strategy from JSON string
    /// </summary>
    /// <param name="json">JSON string</param>
    /// <returns>Based combat strategy</returns>
    /// <exception cref="InvalidOperationException">Parse failure or format error</exception>
    public static JsonCombatStrategy Parse(string json)
    {
        JsonCombatStrategy? strategy;
        try
        {
            strategy = JsonConvert.DeserializeObject<JsonCombatStrategy>(json);
        }
        catch (JsonException ex)
        {
            Logger.LogError("JSON battle strategy parsing failed: {Msg}", ex.Message);
            throw new InvalidOperationException($"JSON battle strategy format error: {ex.Message}", ex);
        }

        if (strategy == null)
        {
            Logger.LogError("JSON battle strategy deserialization result is empty");
            throw new InvalidOperationException("JSON battle strategy deserialization failed");
        }

        if (strategy.Info == null)
        {
            Logger.LogError("JSON combat strategy missing Info node");
            throw new InvalidOperationException("JSON combat strategy missing Info node");
        }

        if (strategy.Actions == null || strategy.Actions.Count == 0)
        {
            Logger.LogError("JSON combat strategy is missing Actions node or the action is empty");
            throw new InvalidOperationException("No actions defined in JSON combat strategy");
        }

        // Verify the legality of the action (the name must be able to be parsed as a conditional identifier; index is allowed to be repeated)
        ValidateActions(strategy.Actions);

        Logger.LogInformation("JSON combat strategy loading completed: {Name}, total {Count} actions",
            strategy.Info.Name, strategy.Actions.Count);

        return strategy;
    }

    /// <summary>
    /// Verify the validity of the action name.
    /// The action name must be resolvable as a single identifier in a conditional expression (reuse <see cref="ConditionEvaluator.IsValidActionName"/>:
    /// It cannot be a Boolean literal true/false, a pure number, it cannot contain spaces, commas, operators, etc., and it cannot have the same name as a built-in conditional function).
    /// Allow different actions to use the same index (when querying by index such as since/count etc., the most recently executed event record will be taken).
    /// </summary>
    private static void ValidateActions(List<JsonAction> actions)
    {
        var actionNames = actions.Where(a => !string.IsNullOrEmpty(a.Name)).Select(a => a.Name).ToList();
        foreach (var action in actions)
        {
            if (!string.IsNullOrEmpty(action.Name) && !ConditionEvaluator.IsValidActionName(action.Name, actionNames))
            {
                Logger.LogError("The action name in JSON combat strategy cannot be parsed as a conditional identifier (it cannot be a Boolean literal, a pure number, it cannot contain spaces, commas, operators, etc., and it cannot have the same name as a built-in conditional function): {Name}", action.Name);
                throw new InvalidOperationException($"Action name in JSON combat strategy cannot be parsed as a conditional identifier: {action.Name}");
            }
        }
    }
}
