using System.Collections.Generic;
using System.Linq;
using System;
using BetterGenshinImpact.GameTask.AutoFight.Strategy;

namespace BetterGenshinImpact.GameTask.AutoFight.Factory;

/// <summary>
/// Combat Strategy Factory Provider
/// Factory selection based on resolved policy type, independent of file extension or registration order
/// </summary>
public static class CombatTaskFactoryProvider
{
    /// <summary> Fixed registered combat mission factory; type sets must not overlap each other. </summary>
    private static readonly IReadOnlyList<ICombatTaskFactory> _factories =
    [
        // All fixed registrations are implemented, and a single type only matches one factory.
        new ComboCombatTaskFactory(),
        new JsonCombatTaskFactory(),
        new TxtCombatTaskFactory(),
        new KeyMouseCombatTaskFactory(),
    ];

    /// <summary>
    /// Get the corresponding factory based on a single policy type
    /// </summary>
    /// <param name="kind">Resolved single strategy type</param>
    /// <returns>Matched Combat Mission Factory</returns>
    /// <exception cref="InvalidOperationException">Unsupported file type</exception>
    public static ICombatTaskFactory GetFactory(CombatStrategyKind kind)
    {
        if (kind == CombatStrategyKind.None || ((int)kind & ((int)kind - 1)) != 0)
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "A single combat strategy type must be specified");
        var factory = _factories.SingleOrDefault(f => (f.Kinds & kind) != 0);
        if (factory == null)
        {
            throw new InvalidOperationException($"Unsupported combat strategy type: {kind}");
        }
        return factory;
    }
}
