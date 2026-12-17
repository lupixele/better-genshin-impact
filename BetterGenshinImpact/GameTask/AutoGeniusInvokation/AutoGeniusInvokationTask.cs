using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Model;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.GameTask.AutoGeniusInvokation;

/// <summary>
/// Auto Genius Invokation TCG
/// </summary>
/// <param name="runtime">The operating environment used for this operation</param>
/// <param name="config">Configure root </param>
[SoloTaskInfo(TaskId, "Auto Genius Invokation TCG", Group = "mini games", Order = 510, Scopes = SoloTaskScopes.Standalone,
    WaitForMainUi = false)]
public class AutoGeniusInvokationTask(GameRuntime runtime, AllConfig config)
    : ISoloTask<GeniusInvokationTaskParam, NoData>
{
    /// <summary>
    /// Stable task ID
    /// </summary>
    public const string TaskId = "auto_genius_invokation";

    /// <summary>
    /// Run the automatic Seven Summons. The battle is over and the strategy instructions are executed and the return is successful; there is no switchable character and the return is failure; an exception is thrown when canceling.
    /// </summary>
    /// <param name="param">Strategy parameters for this run</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>Task Result</returns>
    public Task<SoloTaskResult<NoData>> RunAsync(GeniusInvokationTaskParam param, CancellationToken ct)
    {
        // When no strategy is selected, the parameters returned directly are invalid and the game will not be entered.
        if (string.IsNullOrWhiteSpace(param.StrategyContent))
        {
            return Task.FromResult<SoloTaskResult<NoData>>(
                SoloTaskResult.Failed(SoloTaskReasons.InvalidParameter, "Please choose the Seven Saints summoning strategy first."));
        }

        // Create a new game control object each time it runs, and only operate the current running environment.
        var control = new GeniusInvokationControl(runtime, config);

        // Read policy information; the policy text cannot be parsed due to a parameter problem, and a failure result is returned.
        Duel duel;
        try
        {
            duel = ScriptParser.Parse(runtime, config, control, param.StrategyContent);
        }
        catch (System.Exception e)
        {
            TaskControl.Logger.LogDebug(e, "Failed to analyze Seven Saints summoning strategy");
            return Task.FromResult<SoloTaskResult<NoData>>(
                SoloTaskResult.Failed(SoloTaskReasons.InvalidParameter, $"Seven Saints summoning strategy analysis failed: {e.Message}"));
        }

        // The game is executed synchronously; cancellation and other exceptions are thrown directly upward and handled by the caller
        duel.Run(ct);

        // The result of an early end within the game (the game ends, the instructions are executed, and there are no switchable characters) is recorded by Duel.
        return Task.FromResult<SoloTaskResult<NoData>>(duel.EndResult ?? SoloTaskResult.Unverified("The automatic summoning of the Seven Saints ends"));
    }
}
