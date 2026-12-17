using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.AutoFight.Model;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Service;
using Microsoft.Extensions.Logging;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.AutoFight.Script;

public static class CombatScriptExecutor
{
    /// <summary>
    /// Configure root. Static methods that have no creator can pass configuration and temporarily read the configuration root (see section 5 of task-context-removal.md)
    /// </summary>
    private static AllConfig Config => ConfigService.Config!;

    /// <summary>
    /// Execute a simple combat strategy script.
    /// </summary>
    /// <param name="runtime">Screenshot to identify the running environment used by the team (when combatScenes is not passed in) </param>
    /// <param name="combatScript">Resolved policy</param>
    /// <param name="ct">Cancel token</param>
    /// <param name="logger">Log</param>
    /// <param name="combatScenes">
    /// Optional. If passed, the ready-made CombatScenes will be used (the life cycle is managed by the caller);
    /// If not uploaded, the life cycle will be automatically created and managed internally through screenshots.
    /// </param>
    public static async Task ExecuteAsync(
        GameRuntime runtime,
        CombatScript combatScript,
        CancellationToken ct,
        ILogger logger,
        CombatScenes? combatScenes = null)
    {
        var ownsScenes = false;
        try
        {
            if (combatScenes == null)
            {
                using var capture = runtime.CaptureToRectArea();
                combatScenes = new CombatScenes(runtime, Config);
                ownsScenes = true;
                combatScenes.InitializeTeam(capture);
                if (!combatScenes.CheckTeamInitialized())
                {
                    logger.LogError("Team identification was not initialized successfully!");
                    return;
                }
            }

            // Avatar.Ct is only set when CombatScenes are created internally, and is managed by the caller when passed in externally
            if (ownsScenes)
            {
                combatScenes.BeforeTask(ct);
            }

            // Verify in advance whether the roles required by the policy exist
            // If there are commands without prefixes in the script (such as a(0.5)), AvatarNames will contain the "current role" placeholder after parsing.
            // Skipping team verification at this time is by design: unprefixed commands use the character currently on the screen and do not require a specific character to be in the team.
            if (!combatScript.AvatarNames.Contains(CombatScriptParser.CurrentAvatarName))
            {
                bool hasAvatar = combatScenes.GetAvatars().Any(avatar => combatScript.AvatarNames.Contains(avatar.Name));
                if (!hasAvatar)
                {
                    logger.LogError("The role requested by the simple strategy script does not exist! The team needs to have one or more of the following characters: {AvatarNames}", string.Join(", ", combatScript.AvatarNames));
                    return;
                }
            }

            try
            {
                // Universal combat strategy
                for (var i = 0; i < combatScript.CombatCommands.Count; i++)
                {
                    var command = combatScript.CombatCommands[i];
                    var lastCommand = i == 0 ? command : combatScript.CombatCommands[i - 1];
                    ct.ThrowIfCancellationRequested();
                    command.Execute(combatScenes, lastCommand);
                }
            }
            catch (RetryException e)
            {
                logger.LogWarning("A retry exception occurred when executing the simple strategy script. Reason: {Msg}, retrying...", e.Message);
                throw;
            }
            catch (Exception e)
            {
                logger.LogError(e, "An error occurred while executing the simple strategy script!");
            }
        }
        finally
        {
            if (ownsScenes)
            {
                SafeDispose(combatScenes!, logger);
            }
        }
    }

    /// <summary>
    /// Safely release CombatScenes, exceptions are only logged and not thrown.
    /// Avoid releasing exceptions from overwriting the original exception in the try block.
    /// </summary>
    private static void SafeDispose(CombatScenes combatScenes, ILogger logger)
    {
        try
        {
            combatScenes.Dispose();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "An exception occurred when releasing combat scene resources");
        }
    }
}
