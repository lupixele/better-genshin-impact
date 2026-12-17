using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Script.Repositories;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.AutoPathing;
using BetterGenshinImpact.GameTask.AutoPathing.Model;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.ViewModel.Pages;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Pulonia.Executors;

/// <summary>
/// Execute Pulonia route resources using existing map tracking capabilities and return the true completion status of the route.
/// </summary>
public sealed class PuloniaPathingTaskExecutor : IPuloniaTaskExecutor
{
    /// <summary>
    /// Injected configuration root, passed to route executor.
    /// </summary>
    private readonly AllConfig _config;

    /// <summary>
    /// Build the executor using the configuration root.
    /// </summary>
    /// <param name="config">Injected configuration root </param>
    public PuloniaPathingTaskExecutor(AllConfig config)
    {
        _config = config;
    }

    /// <inheritdoc />
    public IReadOnlyList<PuloniaTaskDefinition> Definitions { get; } = [new()
    {
        TaskType = "pathing",
        DisplayName = "Map Tracking",
        Description = "Select a route from the pulled script repository and configure your party, auto-pickup, and auto-battle options.",
        RequiresGameSession = true,
        ResourceBaseDirectory = MapPathingViewModel.PathJsonPath,
        DefaultParameters = PuloniaTaskCommonSettings.CreateDefaults("pathing"),
        ParameterSchema = new JObject
        {
            ["type"] = "object",
            ["properties"] = CreateParameterProperties(),
            ["additionalProperties"] = false
        },
        // Map tracking uses all-host shared settings and route CDs; these parameters can only be modified through the shared settings.
        SettingBindings = PuloniaSettingCatalog.CreateBindings(
            [.. PuloniaSettingCatalog.HostCategories, PuloniaSettingCatalog.RouteCategory])
    }];

    /// <summary>Add the route CD to the map tracking schema; the schema itself is only defined by PuloniaRouteCooldown.CreateSchema. </summary>
    private static JObject CreateParameterProperties()
    {
        var properties = PuloniaTaskCommonSettings.CreateSchemaProperties("pathing");
        properties[PuloniaRouteCooldown.ParameterName] = PuloniaRouteCooldown.CreateSchema();
        return properties;
    }

    /// <inheritdoc />
    public async Task<PuloniaTaskOutcome> ExecuteAsync(PuloniaTaskPreparedTask task,
        PuloniaTaskExecutionContext context, CancellationToken ct)
    {
        if (task.Resource is null && string.IsNullOrWhiteSpace(task.Path))
            return PuloniaTaskOutcome.Failure("Map tracking nodes have no fixed resources.");
        // The route only uses the running environment of this node's lease record; it is stopped when the current node fails
        if (!context.TryGetRuntime(out var runtime, out var runtimeError))
            return PuloniaTaskOutcome.Failure(runtimeError);
        var pathingTask = task.Resource is { } resource
            ? await ReadRepositoryRouteAsync(resource, ct).ConfigureAwait(false)
            : PathingTask.BuildFromFilePath(task.Path!);
        if (pathingTask is null)
            return PuloniaTaskOutcome.Failure("The route version is higher than the current BetterGI and execution has been refused.");

        var parameters = task.Parameters;
        var partyConfig = PuloniaTaskCommonSettings.FromParameters("pathing", parameters).PathingConfig;
        // The trigger lease belongs only to the current node and will also be revoked in case of exception or cancellation.
        using var autoPick = partyConfig.AutoPickEnabled
            ? TaskTriggerDispatcher.Instance().AddTrigger("AutoPick", null) : null;
        using var autoEat = partyConfig.AutoEatEnabled
            ? TaskTriggerDispatcher.Instance().AddTrigger("AutoEat", null) : null;

        var executor = new PathExecutor(runtime, _config, ct) { PartyConfig = partyConfig };
        var result = await executor.Pathing(pathingTask).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return CreateOutcome(result, task.ResourceVersion);
    }

    /// <summary>
    /// Read the warehouse route text from the retained archive without landing the cached file.
    /// The logical path takes the corresponding location under User\AutoPathing and is only used for file names, logs and identifying collected objects by directory.
    /// </summary>
    private static async Task<PathingTask?> ReadRepositoryRouteAsync(ScriptResourceReference resource, CancellationToken ct)
    {
        string json;
        using (var snapshot = await ScriptRepositoryStore.Shared.OpenApprovedAsync(resource, ct).ConfigureAwait(false))
            json = snapshot.ReadText("repo/" + resource.RelativePath);
        const string pathingPrefix = "pathing/";
        var relative = resource.RelativePath.StartsWith(pathingPrefix, StringComparison.OrdinalIgnoreCase)
            ? resource.RelativePath[pathingPrefix.Length..] : resource.RelativePath;
        var logicalPath = Path.Combine(MapPathingViewModel.PathJsonPath, relative.Replace('/', Path.DirectorySeparatorChar));
        return PathingTask.BuildFromJson(json, logicalPath);
    }

    /// <summary>Convert this route result object into task result; only read IsSuccess for the success status, and other fields will be completely saved with the result. </summary>
    internal static PuloniaTaskOutcome CreateOutcome(PathingResult result, string? resourceVersion)
    {
        var data = JObject.FromObject(result);
        data["resource_version"] = resourceVersion;
        return result.IsSuccess
            ? PuloniaTaskOutcome.Success("The complete execution of the map tracking file is successful, and the collection is estimated to be completed based on the successful execution of the entire file.", data)
            : PuloniaTaskOutcome.Failure(result.ErrorMessage ?? "The map tracking route was not fully executed.", data);
    }
}
