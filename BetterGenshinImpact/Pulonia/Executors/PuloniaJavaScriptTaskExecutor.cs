using System;
using System.Collections.Generic;
using System.Dynamic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Script.Repositories;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Script;
using BetterGenshinImpact.Core.Script.Project;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Pulonia.Executors;

/// <summary>
/// Execute existing JS projects in a unified cancellation context and have in-script routes, macros, and built-in tasks inherit the same token.
/// </summary>
public sealed class PuloniaJavaScriptTaskExecutor : IPuloniaTaskExecutor
{

    /// <inheritdoc />
    public IReadOnlyList<PuloniaTaskDefinition> Definitions { get; } = [new()
    {
        TaskType = "javascript",
        DisplayName = "JS Script",
        Description = "Select the JS project from the pulled script repository and configure script settings and team options.",
        RequiresGameSession = true,
        ResourceBaseDirectory = Global.ScriptPath(),
        DefaultParameters = new(PuloniaTaskCommonSettings.CreateDefaults("javascript"))
        {
            ["settings"] = new JObject()
        },
        ParameterSchema = new JObject
        {
            ["type"] = "object",
            ["properties"] = new JObject(PuloniaTaskCommonSettings.CreateSchemaProperties("javascript"))
            {
                ["settings"] = new JObject { ["type"] = "object", ["additionalProperties"] = true }
            },
            ["additionalProperties"] = false
        },
        // JS uses a map to track shared host sharing settings; script custom settings are task parameters that belong only to this task.
        SettingBindings = PuloniaSettingCatalog.CreateBindings(PuloniaSettingCatalog.HostCategories)
    }];

    /// <inheritdoc />
    public async Task<PuloniaTaskOutcome> ExecuteAsync(PuloniaTaskPreparedTask task,
        PuloniaTaskExecutionContext context, CancellationToken ct)
    {
        if (task.Resource is null && string.IsNullOrWhiteSpace(task.Path))
            return PuloniaTaskOutcome.Failure("JS Node has no fixed items.");
        // The script only uses the running environment of this node's lease record; it is stopped when the current node fails
        if (!context.TryGetRuntime(out var runtime, out var runtimeError))
            return PuloniaTaskOutcome.Failure(runtimeError);

        using var workspace = task.Resource is { } repositoryResource
            ? await ScriptRepositoryStore.Shared.AcquireWorkspaceAsync(repositoryResource, ct).ConfigureAwait(false) : null;
        using var repositoryResources = task.Resource is { } source
            ? new ScriptRepositoryResourceContext(await ScriptRepositoryStore.Shared.OpenApprovedAsync(source, ct).ConfigureAwait(false)) : null;
        var scriptRoot = workspace?.Path ?? Path.GetFullPath(Global.ScriptPath());
        var projectPath = workspace?.Path ?? Path.GetFullPath(task.Path!);
        var relativeProjectPath = Path.GetRelativePath(scriptRoot, projectPath);
        if (relativeProjectPath == ".." || relativeProjectPath.StartsWith(".." + Path.DirectorySeparatorChar,
                StringComparison.Ordinal) || Path.IsPathRooted(relativeProjectPath))
            return PuloniaTaskOutcome.Failure("The JS project must be located in the User\\JsScript directory of BetterGI.");

        var parameters = task.Parameters;
        var settings = parameters["settings"]?.ToObject<ExpandoObject>() ?? new ExpandoObject();
        var partyConfig = PuloniaTaskCommonSettings.FromParameters("javascript", parameters).PathingConfig;
        // The routes and battles called by the script use the same configuration, and the auxiliary triggers are canceled uniformly when the node exits.
        using var autoPick = partyConfig.AutoPickEnabled
            ? TaskTriggerDispatcher.Instance().AddTrigger("AutoPick", null) : null;
        using var autoEat = partyConfig.AutoEatEnabled
            ? TaskTriggerDispatcher.Instance().AddTrigger("AutoEat", null) : null;

        var project = new ScriptProject(relativeProjectPath, scriptRoot, repositoryResources);
        await project.ExecuteAsync(runtime, settings, partyConfig, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return PuloniaTaskOutcome.ExecutedUnverified("The JS project has been executed, but the old script has no evidence of structured side effects.",
            new JObject { ["resource_version"] = task.ResourceVersion });
    }
}
