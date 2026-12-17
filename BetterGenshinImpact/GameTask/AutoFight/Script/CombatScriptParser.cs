using BetterGenshinImpact.GameTask.AutoFight.Config;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.AutoFight.Script;

public class CombatScriptParser
{
    public static string CurrentAvatarName = "current role";
    
    public static CombatScriptBag ReadAndParse(string path)
    {
        if (File.Exists(path))
        {
            // Defensive code: Prevent .json policy files from being incorrectly passed into old .txt parsers
            if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                Logger.LogError("The current task does not support the use of json strategy, please use txt strategy");
                throw new Exception("The current task does not support the use of json strategy, please use txt strategy");
            }

            return new CombatScriptBag(Parse(path));
        }
        else if (Directory.Exists(path))
        {
            var files = Directory.GetFiles(path, "*.txt", SearchOption.AllDirectories);
            if (files.Length == 0)
            {
                Logger.LogError("Battle script file does not exist: {Path}", path);
                throw new Exception("Battle script file does not exist");
            }

            var combatScripts = new List<CombatScript>();
            foreach (var file in files)
            {
                try
                {
                    combatScripts.Add(Parse(file));
                }
                catch (Exception e)
                {
                    Logger.LogWarning("Failed to parse battle script file: {Path} , {Msg}", file, e.Message);
                }
            }

            return new CombatScriptBag(combatScripts);
        }
        else
        {
            Logger.LogError("Battle script file does not exist: {Path}", path);
            throw new Exception("Battle script file does not exist");
        }
    }

    public static CombatScript Parse(string path)
    {
        var script = File.ReadAllText(path);
        var combatScript = ParseContext(script);
        combatScript.Path = path;
        combatScript.Name = Path.GetFileNameWithoutExtension(path);
        return combatScript;
    }

    public static CombatScript ParseContext(string context, bool validate = true, string? defaultAvatarName = null)
    {
        var lines = context.Split(["\r\n", "\r", "\n"], StringSplitOptions.RemoveEmptyEntries);
        var result = new List<string>();
        foreach (var line in lines)
        {
            var l = line.Trim()
                .Replace("（", "(")
                .Replace(")", ")")
                .Replace("，", ",");
            if (l.StartsWith("//") || l.StartsWith('#') || string.IsNullOrEmpty(l))
            {
                continue;
            }

            if (l.Contains(";"))
            {
                result.AddRange(l.Split(";", StringSplitOptions.RemoveEmptyEntries));
            }
            else
            {
                result.Add(l);
            }
        }

        return ParseLines(result, validate, defaultAvatarName);
    }

    private static CombatScript ParseLines(List<string> lines, bool validate = true, string? defaultAvatarName = null)
    {
        List<CombatCommand> combatCommands = [];
        HashSet<string> combatAvatarNames = [];
        foreach (var line in lines)
        {
            var oneLineCombatCommands = ParseLine(line, combatAvatarNames, validate, defaultAvatarName);
            combatCommands.AddRange(oneLineCombatCommands);
        }

        var names = string.Join(",", combatAvatarNames);
        // Logger.LogDebug("Combat script parsing completed, total {Cnt}commands, involving characters: {Str}", combatCommands.Count, names);

        return new CombatScript(combatAvatarNames, combatCommands);
    }

    private static List<CombatCommand> ParseLine(string line, HashSet<string> combatAvatarNames, bool validate = true, string? defaultAvatarName = null)
    {
        line = line.Trim();
        var oneLineCombatCommands = new List<CombatCommand>();
        // Separate the role and command with a space. The content before the first space is intercepted as the role name, and the content after it is the command.
        // Update 20241116. When you do not enter a character name, the current character will be used.
        // Use bracket nesting depth to find the role separator: when the depth is 0, the space is the separation between the role name and the command
        // When there is no role prefix (such as walk(s, 0.2)), all spaces are within brackets and separatorIndex remains -1
        var depth = 0;
        var separatorIndex = -1;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == '(') depth++;
            else if (line[i] == ')') depth--;
            else if (line[i] == ' ' && depth == 0)
            {
                separatorIndex = i;
                break;
            }
        }

        var character = defaultAvatarName ?? CurrentAvatarName;
        var commands = line;
        if (separatorIndex > 0)
        {
            character = line[..separatorIndex];
            character = DefaultAutoFightConfig.AvatarAliasToStandardName(character);
            commands = line[(separatorIndex + 1)..];
        }
        else
        {
            // When there is no explicit prefix, if defaultAvatarName is provided, it will be standardized; otherwise, verification will fail.
            if (defaultAvatarName != null)
            {
                character = DefaultAutoFightConfig.AvatarAliasToStandardName(defaultAvatarName);
            }
            else if (validate)
            {
                Logger.LogError("Battle script format is wrong, characters and instructions must be separated by spaces");
                throw new Exception("Battle script format is wrong, characters and instructions must be separated by spaces");
            }
        }

        oneLineCombatCommands.AddRange(ParseLineCommands(commands, character));
        combatAvatarNames.Add(character);
        return oneLineCombatCommands;
    }

    public static List<int> ParseRoundCommand(CombatCommand roundCommand) {
        // Parse the input parameters of the round command and return a list of integers representing the rounds in which subsequent instructions will be executed.
        // Supports Round(1), Round(1,3,5), Round(2-4), Round(1,3-5) and other formats
        var activatingRounds = new List<int>();
        if (roundCommand.Args == null || roundCommand.Args.Count == 0) {
            Logger.LogError("The round method must have input parameters, which represent the rounds in which subsequent instructions will be executed, for example: round(1), round(1,3-5)");
            throw new ArgumentException("The round method must have input parameters, which represent the rounds in which subsequent instructions will be executed, for example: round(1), round(1,3-5)");
        }
        foreach (var arg in roundCommand.Args) {
            if (arg.Contains('-')) {
                // scope
                var parts = arg.Split('-', StringSplitOptions.TrimEntries);
                if (parts.Length != 2) {
                    Logger.LogError("The input parameter format of round method is wrong, for example: round(1-3)");
                    throw new ArgumentException("The input parameter format of round method is wrong, for example: round(1-3)");
                }
                var start = int.Parse(parts[0]);
                var end = int.Parse(parts[1]);
                if (start > end || start <= 0) {
                    Logger.LogError("The input parameter format of the round method is wrong. The starting round must be less than or equal to the ending round and greater than 0. For example: round(1-3)");
                    throw new ArgumentException("The input parameter format of the round method is wrong. The starting round must be less than or equal to the ending round and greater than 0. For example: round(1-3)");
                }
                for (int i = start; i <= end; i++) {
                    activatingRounds.Add(i);
                }
            } else {
                // single round
                var round = int.Parse(arg);
                if (round <= 0) {
                    Logger.LogError("The input parameter format of round method is wrong, the number of rounds must be greater than 0, for example: round(1)");
                    throw new ArgumentException("The input parameter format of round method is wrong, the number of rounds must be greater than 0, for example: round(1)");
                }
                activatingRounds.Add(round);
            }
        }
        return activatingRounds;
    }

    public static List<CombatCommand> ParseLineCommands(string lineWithoutAvatar, string avatarName) {
        var parts = lineWithoutAvatar.Split("|", StringSplitOptions.RemoveEmptyEntries);
        var fullCombatCommands = new List<CombatCommand>();
        foreach (var part in parts)
        {
            var combatCommands = ParseLinePart(part, avatarName);
            if (combatCommands.Count > 0 && combatCommands[0].Method == Method.Round) {
                // When a round instruction is encountered, it is used as a round separator and is not added to the final instruction list.
                var roundCommand = combatCommands[0];
                var activatingRounds = ParseRoundCommand(roundCommand);
                combatCommands.RemoveAt(0);
                foreach (var combatCommand in combatCommands) {
                    
                    combatCommand.ActivatingRound = activatingRounds;
                }
            }
            fullCombatCommands.AddRange(combatCommands);
        }
        // foreach (var combatCommand in fullCombatCommands)
        // {
        //     Logger.LogDebug("Parse combat script command: {cmd}", combatCommand.ToString());
        // }
        return fullCombatCommands;
    }

    public static List<CombatCommand> ParseLinePart(string lineWithoutAvatar, string avatarName)
    {
        var oneLineCombatCommands = new List<CombatCommand>();
        var commandArray = lineWithoutAvatar.Split(",", StringSplitOptions.RemoveEmptyEntries);

        for (var i = 0; i < commandArray.Length; i++)
        {
            var command = commandArray[i];
            if (string.IsNullOrEmpty(command))
            {
                continue;
            }

            if (command.Contains('(') && !command.Contains(')'))
            {
                var j = i + 1;
                // The brackets are separated by commas and need to be merged
                while (j < commandArray.Length)
                {
                    command += "," + commandArray[j];
                    if (command.Count("(".Contains) > 1)
                    {
                        Logger.LogError("Battle script format error, command {Cmd} brackets cannot be paired", command);
                        throw new Exception("The battle script format is wrong and the command brackets cannot be paired.");
                    }

                    if (command.Contains(')'))
                    {
                        i = j;
                        break;
                    }

                    j++;
                }

                if (!(command.Contains('(') && command.Contains(')')))
                {
                    Logger.LogError("Battle script format error, command {Cmd} incomplete brackets", command);
                    throw new Exception("The battle script format is incorrect and the instruction brackets are incomplete.");
                }
            }

            var combatCommand = new CombatCommand(avatarName, command);
            oneLineCombatCommands.Add(combatCommand);
        }

        return oneLineCombatCommands;
    }
}