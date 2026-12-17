using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using BetterGenshinImpact.Pulonia.Models;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// The completion record of an account is a read-only index established by route identity for multiple queries in operation determination, interface and operation preview;
/// Constructed from a completed record that has been read, and reconstructed after file changes.
/// </summary>
public sealed class PuloniaRouteCompletionIndex
{
    /// <summary>Route Identity → Latest completion record. </summary>
    private readonly Dictionary<string, PuloniaRouteCompletion> _byRoute = new(StringComparer.Ordinal);

    /// <summary> There is no index for any record. </summary>
    public static PuloniaRouteCompletionIndex Empty { get; } = new([]);

    /// <summary>Create index; if there are multiple routes of the same route, the one with the latest completion time will be retained (originally there is only one route for each route in the file). </summary>
    /// <param name="completions">Completion record of an account. </param>
    public PuloniaRouteCompletionIndex(IEnumerable<PuloniaRouteCompletion> completions)
    {
        foreach (var completion in completions)
        {
            if (!_byRoute.TryGetValue(completion.Route, out var current) || current.CompletedAt < completion.CompletedAt)
                _byRoute[completion.Route] = completion;
        }
        Completions = new ReadOnlyCollection<PuloniaRouteCompletion>(_byRoute.Values.ToArray());
    }

    /// <summary>All completion records (one for each route), read-only. </summary>
    public IReadOnlyList<PuloniaRouteCompletion> Completions { get; }

    /// <summary>Find a completion record of the route; empty if there is none. </summary>
    /// <param name="route">Route Identity. </param>
    public PuloniaRouteCompletion? Find(string route) => _byRoute.GetValueOrDefault(route);

    /// <summary>
    /// Enumerates the records whose route identities begin with the specified prefix for directory references to be counted when the directory is not expanded.
    /// </summary>
    /// The route identity prefix corresponding to the <param name="routePrefix"> directory ends with <c>/</c>. </param>
    /// <param name="recursive"> Whether to include files in subdirectories. </param>
    public IEnumerable<PuloniaRouteCompletion> EnumerateUnder(string routePrefix, bool recursive)
    {
        foreach (var (route, completion) in _byRoute)
        {
            if (!route.StartsWith(routePrefix, StringComparison.Ordinal))
                continue;
            if (!recursive && route.IndexOf('/', routePrefix.Length) >= 0)
                continue;
            yield return completion;
        }
    }
}
