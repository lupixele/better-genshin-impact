using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Pulonia.Models;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Pulonia.Executors;

/// <summary>
/// In-process C# task handling delegate, explicitly receiving context, parameters, and cancellation token.
/// </summary>
public delegate Task<PuloniaTaskOutcome> PuloniaCSharpTaskHandler(
    PuloniaTaskExecutionContext context, JObject parameters, CancellationToken ct);

/// <summary>
/// Preserves explicitly registered in-process C# operations to avoid reflection assemblies and overloading by string.
/// </summary>
/// <remarks>
/// Prerequisite: All registrations are completed before the registry is handed over to the executor and the query is started (production only registers built-in samples in the constructor, and testing registers before establishing the service),
/// After that there are only concurrent reads, so no locks are taken. If dynamic registration is required during runtime in the future, synchronization will need to be reintroduced.
/// </remarks>
public sealed class PuloniaCSharpTaskRegistry
{
    /// <summary>
    /// Action table; write only before starting use, read only after that.
    /// </summary>
    private readonly Dictionary<string, PuloniaCSharpTaskHandler> _handlers = new(StringComparer.Ordinal);

    /// <summary>
    /// Create a registry and add a sample acceptance calculation that does not touch game resources.
    /// </summary>
    public PuloniaCSharpTaskRegistry()
    {
        Register("sample.sum", ExecuteSampleSumAsync);
    }

    /// <summary>
    /// Register a stable operation name; duplicate names fail explicitly, preventing silent replacement of an in-use capability. Can only be called before the registry starts being queried.
    /// </summary>
    public void Register(string operation, PuloniaCSharpTaskHandler handler)
    {
        if (string.IsNullOrWhiteSpace(operation))
            throw new ArgumentException("C# operation name cannot be empty.", nameof(operation));
        ArgumentNullException.ThrowIfNull(handler);
        if (!_handlers.TryAdd(operation, handler))
            throw new InvalidOperationException($"C# operation {operation} registered.");
    }

    /// <summary>
    /// Find the fixed processing delegate for the specified operation; after registration is completed, it is read-only and can be called concurrently.
    /// </summary>
    internal bool TryGet(string operation, out PuloniaCSharpTaskHandler? handler)
        => _handlers.TryGetValue(operation, out handler);

    /// <summary>
    /// Sums a set of numbers; optional delay for acceptance cancellation and snapshot isolation without launching the game or screenshotter.
    /// </summary>
    private static async Task<PuloniaTaskOutcome> ExecuteSampleSumAsync(
        PuloniaTaskExecutionContext context, JObject parameters, CancellationToken ct)
    {
        var delayMilliseconds = parameters.Value<int?>("delay_milliseconds") ?? 0;
        if (delayMilliseconds is < 0 or > 600000)
            return PuloniaTaskOutcome.Failure("delay_milliseconds must be between 0-600000.");
        if (delayMilliseconds > 0)
            await Task.Delay(delayMilliseconds, ct).ConfigureAwait(false);

        var values = parameters["values"] as JArray ?? new JArray();
        decimal sum;
        try
        {
            sum = values.Values<decimal>().Sum();
        }
        catch (Exception ex) when (ex is FormatException or OverflowException or InvalidCastException)
        {
            return PuloniaTaskOutcome.Failure("values ​​must all be summable finite numbers:" + ex.Message);
        }

        return PuloniaTaskOutcome.Success($"The calculation is completed and the total is {sum}.", new JObject
        {
            ["sum"] = sum,
            ["value_count"] = values.Count,
            ["run_id"] = context.RunId
        });
    }
}
