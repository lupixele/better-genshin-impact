using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recorder;
using BetterGenshinImpact.Core.Script.Repositories;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Pulonia.Executors;

/// <summary>
/// Execute Pulonia keyboard and mouse macro resources using an existing recording playback player.
/// </summary>
public sealed class PuloniaKeyMouseTaskExecutor : IPuloniaTaskExecutor
{

    /// <inheritdoc />
    public IReadOnlyList<PuloniaTaskDefinition> Definitions { get; } = [new()
    {
        TaskType = "keymouse",
        DisplayName = "Recording Playback",
        Description = "Select the local keyboard and mouse recording file and configure whether to press record delay playback.",
        RequiresGameSession = true,
        ResourceBaseDirectory = Global.Absolute(@"User\KeyMouseScript"),
        DefaultParameters = new JObject { ["with_delay"] = false },
        ParameterSchema = new JObject
        {
            ["type"] = "object",
            ["properties"] = new JObject
            {
                ["with_delay"] = new JObject { ["type"] = "boolean" }
            },
            ["additionalProperties"] = false
        },
        // The playback method is inherited through the shared settings, and the recording directory reference can also be set uniformly.
        SettingBindings = PuloniaSettingCatalog.CreateBindings(PuloniaSettingCatalog.KeyMouseCategory)
    }];

    /// <inheritdoc />
    public async Task<PuloniaTaskOutcome> ExecuteAsync(PuloniaTaskPreparedTask task,
        PuloniaTaskExecutionContext context, CancellationToken ct)
    {
        if (task.Resource is null && string.IsNullOrWhiteSpace(task.Path))
            return PuloniaTaskOutcome.Failure("There are no fixed resources for recording and playback nodes.");
        // Replay only uses the running environment of this node's lease record; it is stopped when the current node fails
        if (!context.TryGetRuntime(out var runtime, out var runtimeError))
            return PuloniaTaskOutcome.Failure(runtimeError);
        string json;
        if (task.Resource is { } resource)
        {
            // Warehouse recording reads the text from the retained archive and does not cache files.
            using var snapshot = await ScriptRepositoryStore.Shared.OpenApprovedAsync(resource, ct).ConfigureAwait(false);
            json = snapshot.ReadText("repo/" + resource.RelativePath);
        }
        else
        {
            json = await File.ReadAllTextAsync(task.Path!, ct).ConfigureAwait(false);
        }
        await KeyMouseMacroPlayer.PlayMacro(runtime, json, ct, task.Parameters.Value<bool>("with_delay")).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return PuloniaTaskOutcome.ExecutedUnverified("The keyboard and mouse macros are fully played back, but the recording file has no evidence of structured side effects.",
            new JObject { ["resource_version"] = task.ResourceVersion });
    }
}
