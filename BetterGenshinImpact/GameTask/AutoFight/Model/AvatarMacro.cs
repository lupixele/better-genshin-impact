using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.AutoFight.Script;
using BetterGenshinImpact.Service;
using System.Collections.Generic;

namespace BetterGenshinImpact.GameTask.AutoFight.Model;

public class AvatarMacro
{
    /// <summary>
    /// Configure root. This class is obtained by deserializing avatar_macro.json. No creator can pass the configuration and temporarily read the configuration root (see task-context-removal.md Section 5)
    /// </summary>
    private static AllConfig Config => ConfigService.Config!;

    public string Name { get; set; } = string.Empty;
    public string ScriptContent1 { get; set; } = string.Empty;
    public string ScriptContent2 { get; set; } = string.Empty;
    public string ScriptContent3 { get; set; } = string.Empty;
    public string ScriptContent4 { get; set; } = string.Empty;
    public string ScriptContent5 { get; set; } = string.Empty;

    /// <summary>
    /// The combat macro number currently used by the character (1-5), if it is 0, the default macro 1 is used
    /// </summary>
    public int MacroPriority { get; set; } = 0;

    public string GetScriptContent(int index)
    {
        return index switch
        {
            1 => ScriptContent1,
            2 => ScriptContent2,
            3 => ScriptContent3,
            4 => ScriptContent4,
            5 => ScriptContent5,
            _ => string.Empty
        };
    }

    /// <summary>
    /// Verify macro priority is valid
    /// </summary>
    /// <returns>Returns true if the priority is valid, otherwise returns false</returns>
    public bool IsValidMacroPriority()
    {
        return MacroPriority >= 0 && MacroPriority <= 5;
    }

    public string GetScriptContent()
    {
        // Verify the validity of macro priority
        if (!IsValidMacroPriority())
        {
            MacroPriority = 0; // reset to default
        }

        // If the role sets its own macro priority, use the role's; otherwise use the global configuration
        var priority = MacroPriority > 0 ? MacroPriority :
                      Config.MacroConfig.CombatMacroPriority;

        // Make sure the final priority is within the valid range
        if (priority < 1 || priority > 5)
        {
            priority = 1; // Macro 1 is used by default
        }

        return GetScriptContent(priority);
    }

    public List<CombatCommand>? LoadCommands()
    {
        var content = GetScriptContent();
        if (string.IsNullOrWhiteSpace(content))
        {
            return null;
        }
        return CombatScriptParser.ParseLineCommands(content, Name);
    }
}
