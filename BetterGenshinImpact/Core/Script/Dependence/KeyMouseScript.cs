using BetterGenshinImpact.Core.Recorder;
using BetterGenshinImpact.GameTask.Runtime;
using System.Threading;
using System.Threading.Tasks;

namespace BetterGenshinImpact.Core.Script.Dependence;

/// <summary>
/// Expose the keyboard and mouse macro execution capabilities to JS, and fix the running environment and cancellation token of this script.
/// </summary>
/// <param name="runtime">The running environment used for running this script, and the keyboard and mouse macros are replayed on it</param>
/// <param name="rootPath">Script working directory</param>
/// <param name="ct">Cancellation token for the current script execution</param>
public class KeyMouseScript(GameRuntime runtime, string rootPath, CancellationToken ct)
{
    public async Task Run(string json)
    {
        // Register this round of JS host operations; after the script stops, you must wait for the business method to actually exit before releasing the game ownership.
        using var scriptOperation = ScriptHostOperations.Enter();
        await KeyMouseMacroPlayer.PlayMacro(runtime, json, ct, false);
        ct.ThrowIfCancellationRequested();
    }

    public async Task RunFile(string path)
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        var json = await new LimitedFile(rootPath).ReadText(path);
        await Run(json);
    }
}
