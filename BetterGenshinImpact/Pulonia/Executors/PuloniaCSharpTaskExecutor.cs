using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Pulonia.Models;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Pulonia.Executors;

/// <summary>
/// Invoking an in-process C# task executor for an explicitly registered delegate.
/// </summary>
public sealed class PuloniaCSharpTaskExecutor : IPuloniaTaskExecutor
{
    /// <summary>
    /// A lookup entry for registered C# operations.
    /// </summary>
    private readonly PuloniaCSharpTaskRegistry _registry;

    /// <inheritdoc />
    public IReadOnlyList<PuloniaTaskDefinition> Definitions { get; } = [new()
    {
        TaskType = "csharp",
        DisplayName = "In-process C#",
        Description = "Calls explicitly registered in-process C# operations, without guessing via reflection.",
        DefaultParameters = new JObject
        {
            ["operation"] = "sample.sum",
            ["values"] = new JArray(1, 2, 3),
            ["delay_milliseconds"] = 0
        },
        ParameterSchema = new JObject
        {
            ["type"] = "object",
            ["properties"] = new JObject
            {
                ["operation"] = new JObject { ["type"] = "string" },
                ["values"] = new JObject
                {
                    ["type"] = "array",
                    ["items"] = new JObject { ["type"] = "number" }
                },
                ["delay_milliseconds"] = new JObject { ["type"] = "integer" }
            },
            ["required"] = new JArray("operation"),
            ["additionalProperties"] = true
        }
    }];

    /// <summary>
    /// Build executors using explicit manipulation of the registry.
    /// </summary>
    public PuloniaCSharpTaskExecutor(PuloniaCSharpTaskRegistry registry)
    {
        _registry = registry;
    }

    /// <inheritdoc />
    public Task<PuloniaTaskOutcome> ExecuteAsync(PuloniaTaskPreparedTask task,
        PuloniaTaskExecutionContext context, CancellationToken ct)
    {
        var parameters = task.Parameters;
        var operation = parameters.Value<string>("operation");
        if (string.IsNullOrWhiteSpace(operation))
            return Task.FromResult(PuloniaTaskOutcome.Failure("No in-process C# operations specified."));
        if (!_registry.TryGet(operation, out var handler) || handler is null)
            return Task.FromResult(PuloniaTaskOutcome.Failure($"In-process C# operation {operation} not registered."));
        return handler(context, parameters, ct);
    }
}
