using System;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.AutoPathing.Model;
using Microsoft.Extensions.Logging;
using static BetterGenshinImpact.GameTask.Common.TaskControl;
using BetterGenshinImpact.GameTask.AutoFight.Model;
using BetterGenshinImpact.GameTask.AutoFight.Script;
using System.Linq;
using System.Collections.Generic;
using BetterGenshinImpact.GameTask.AutoFight.Config;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Runtime;

namespace BetterGenshinImpact.GameTask.AutoPathing.Handler;

    /// <summary>
/// Use Manyo or Kotodan to absorb pickup items through combat skills. Prioritize Manyo. If there is no Manyo, use Kotodan.
/// </summary>
/// <param name="runtime">The operating environment used for this operation</param>
/// <param name="config">Configure root </param>
public class PickUpCollectHandler(GameRuntime runtime, AllConfig config) : IActionHandler
{
    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime = runtime;

    /// <summary>
    /// Configure root
    /// </summary>
    private readonly AllConfig _config = config;

    /// <summary>
    /// When adding a new command, start with the role name (required), define the action after "-" (required, used for pre-parsing, cannot write the role name alone), and define the parameters after the space (required)
    /// 1. "action": "pick_up_collect", "action_params": If empty or not filled in, search for the first character found in CharacterNames in the team. If found, the first related character command found in PickUpActions will be executed.
    /// 2. "action": "pick_up_collect", "action_params": "Qin", fill in only the character name (or alias), and the first related character command found by PickUpActions will be executed.
    /// 3. "action": "pick_up_collect", "action_params": "Qin-Short E", fill in the specific role and action, and directly find PickUpActions to find the command to execute.
    /// </summary>
    public static readonly string[] PickUpActions =
    [
        "Maplehara Manyo-long E attack(0.08),keydown(E),wait(0.8),keyup(E),attack(0.5)",
        "Maplehara Manyo-Short E attack(0.08),keydown(E),wait(0.47),keyup(E),attack(0.5)",
        "Piano-Short E wait(0.1),keydown(E),wait(0.4),moveby(1000,0),wait(0.2),moveby(1000,0),wait(0.2),mo veby(1000,0),wait(0.2),moveby(1000,-3500),wait(1.8),keyup(E),wait(0.3),click(middle)",
        "Qin-long E wait(0.1),click(middle),keydown(E),click(middle),wait(0.4),moveby(500,0),wait(0.1),moveby(500,0),wait(0.1)," +
        "moveby(500,0),wait(0.1),moveby(500,0),wait(0.1),moveby(500,0),wait(0.1),moveby(500,0),wait(0.1),moveby(500,0),wait(0.1)," +
        "moveby(500,0),wait(0.1),moveby(500,0),wait(0.1),moveby(500,0),wait(0.1),moveby(500,0),wait(0.1),moveby(500,0),wait(0.1)," +
        "moveby(500,0),wait(0.1),moveby(500,0),wait(0.1),moveby(500,0),wait(0.1),moveby(500,0),wait(0.1),moveby(500,0),wait(0.1)," +
        "moveby(500,0),wait(0.1),moveby(500,0),wait(0.1),moveby(500,0),wait(0.1),moveby(500,0),wait(0.1),moveby(500,0),wait(0.1)," +
        "moveby(500,0),wait(0.1),moveby(500,0),wait(0.1),moveby(500,0),wait(0.1),moveby(500,0),wait(0.1),moveby(500,0),wait(0.1)," +
        "moveby(500,0),wait(0.1),moveby(500,0),wait(0.1),moveby(500,0),wait(0.1),moveby(500,0),wait(0.1),moveby(500,0),wait(0.1)," +
        "moveby(500,0),wait(0.1),moveby(500,0),wait(0.1),moveby(500,0),wait(0.1),moveby(500,0),wait(0.1),moveby(500,0),wait(0.1)," +
        "moveby(500,0),wait(0.1),moveby(500,0),wait(0.1),moveby(500,0),moveby(1000,3500),wait(1.8),keyup(E),wait(0.3),click(middle),wait(0.3)",
    ];
    
    // Preparse all character names
    private static readonly HashSet<string> CharacterNames = new HashSet<string>(
        PickUpActions
            .Select(action => action.Split(' ')[0]) 
            .Select(GetBaseCharacterName)            
            .Distinct()
    );
    
    public async Task RunAsync(CancellationToken ct, WaypointForTrack? waypointForTrack = null, object? config = null)
    {
        Logger.LogInformation("Simple Strategy: Perform {Nhd} action","aggregate material");

        var combatScenes = await RunnerContext.Instance.GetCombatScenes(_runtime, _config, ct);
        if (combatScenes == null)
        {
            Logger.LogError("Team identification was not initialized successfully!");
            return;
        }

        Avatar? picker = null;
        var commandsList = new List<string>();
        
        if (waypointForTrack != null)
        {
            if (!string.IsNullOrEmpty(waypointForTrack.ActionParams))
            {
                var commands = waypointForTrack.ActionParams.Split(',');
                
                foreach (var command in commands)
                {
   
                    try
                    {
                        var alias = DefaultAutoFightConfig.AvatarAliasToStandardName(command);
                        commandsList.Add(!string.IsNullOrEmpty(alias) ? alias : command);
                    }
                    catch (Exception e)
                    {
                        commandsList.Add(command);
                        Console.WriteLine(e);
                    }
                }
            }
            else
            {
                // 1. ActionParams does not fill in the parameters. Try to select. If found, the first related command found for the role will be executed later.
                foreach (var characterName in CharacterNames)
                {
                    var pickerNull = combatScenes.SelectAvatar(characterName);
                    if (pickerNull is null)
                    {
                        continue;
                    }
                    commandsList.Add(characterName);
                    break;
                }
            }
        }

        foreach (var commands in commandsList)
        {
            if (CharacterNames.Contains(commands))
            {
                picker = combatScenes.SelectAvatar(commands);
            }
            else
            {
                var characterName = GetCharacterName(commands);
                picker = combatScenes.SelectAvatar(characterName);
            }

            if (picker is not null)
            {
                picker.TrySwitch();
                await picker.WaitSkillCd(ct);
            }
            else
            {
                continue;
            }
            
            PickUpMaterial(combatScenes,commands); // Start executing action
        }
    }
    
    /// <summary>
    /// Perform the gather material action
    /// <param name="combatScenes"></param>
    /// <param name="pickerName"></param>
    /// </summary>
   private void PickUpMaterial(CombatScenes combatScenes, string? pickerName = null)
    {
        try
        {
            var foundAvatar = false;
            string[] actionsToUse;
            var characterName = string.Empty;
            
            if (pickerName != null)
            {
                actionsToUse = PickUpActions.Where(action => 
                    action.StartsWith(pickerName + " ", StringComparison.OrdinalIgnoreCase)).ToArray();
                
                if (actionsToUse.Length == 0)
                {
                    if (CharacterNames.Contains(pickerName)) //2. If only the role name is filled in, use the basic role name to filter and execute the first command related to pickerName.
                    {
                        var actions = PickUpActions.FirstOrDefault(action => action.StartsWith(pickerName, StringComparison.OrdinalIgnoreCase));
                        actionsToUse = actions == null ? new string[0] : new string[] {actions};
                        
                        // Replace the characters before the first space with pickerName
                        if (actionsToUse.Length > 0 && actionsToUse[0].Contains(' '))
                        {
                            string action = actionsToUse[0];
                            int firstSpaceIndex = action.IndexOf(' ');
                            actionsToUse[0] = pickerName + action.Substring(firstSpaceIndex);
                        }
                    }
                    else
                    {
                        Logger.LogError($"The action corresponding to character {pickerName} was not found");
                        return; 
                    }
                }
                else
                {
                    // Extract role name
                    characterName = GetCharacterName(pickerName);

                    // 3. If you fill in the specific command, use the specific command to filter and replace the role in the command with the role name.
                    actionsToUse = actionsToUse
                        .Select(action => action.Replace(pickerName + " ", characterName + " ", StringComparison.OrdinalIgnoreCase))
                        .ToArray(); 
                }
            }
            else
            {
                Logger.LogError("ActionParams not found");
                return;
            }

            foreach (var pickUpActionStr in actionsToUse)
            {
                var pickUpAction = CombatScriptParser.ParseContext(pickUpActionStr);
                foreach (var command in pickUpAction.CombatCommands)
                {
                    var avatar = combatScenes.SelectAvatar(command.Name);
                    if (avatar != null)
                    {
                        command.Execute(combatScenes);
                        foundAvatar = true;
                    }
                }
                if (foundAvatar)
                {
                    var selectedAvatar = combatScenes.SelectAvatar(characterName);
                    if (selectedAvatar is not null)
                    { 
                        _runtime.Sleep(200);//Wait for CD to display
                        selectedAvatar.AfterUseSkill();
                    }
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            // Handle exceptions
            Console.WriteLine($"PickUpCollectHandler exception: {ex.Message}");
        }
    }
    
    // Directly matches pre-parsed role names
    private static string GetCharacterName(string pickerName)
    {
        foreach (var name in CharacterNames)
        {
            if (pickerName.StartsWith(name))
                return name;
        }
        
        return pickerName;
    }
    
    /// <summary>
    /// Extract base character name from full action name
    /// </summary>
    private static string GetBaseCharacterName(string fullActionName)
    {
        // Find the position of the first "-" sign
        var dashIndex = fullActionName.IndexOf('-');

        // If there is a "-" sign, the part before the "-" sign is returned.
        return dashIndex > 0 ? fullActionName.Substring(0, dashIndex) : string.Empty;
    }

}
