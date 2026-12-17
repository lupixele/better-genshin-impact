using System;
using System.Collections.Generic;
using System.Linq;

namespace BetterGenshinImpact.GameTask.Common.Resin;

/// <summary>According to the settings, award candidates are given and progress is accumulated; pure calculation, no understanding of pictures, no operation of the game. </summary>
public sealed class ResinClaimSelector
{
    /// <summary>This setting for deep copy creation. </summary>
    private readonly ResinUsage _usage;

    /// <summary> Various support methods for copying when creating. </summary>
    private readonly ResinKindValues<ResinKindSupport> _supports;

    /// <summary>The number of successful prizes received for each type of resin. </summary>
    private readonly ResinKindValues<int> _claims = new();

    /// <summary>Consumption of various types including pre-war replenishment. </summary>
    private readonly ResinKindValues<int> _consumed = new();

    /// <summary>Create a selector based on this setting and task capabilities, and copy the settings to isolate subsequent external modifications. </summary>
    /// <param name="usage">This setting must pass the task capability verification. </param>
    /// <param name="capability">Mission Capability Statement. </param>
    public ResinClaimSelector(ResinUsage usage, ResinUsageCapability capability)
    {
        if (usage.Validate(capability) is { } problem)
            throw new ArgumentException(problem, nameof(usage));
        _usage = usage.Clone();
        _supports = capability.Kinds.Clone();
    }

    /// <summary>The total number of times the prize has been successfully claimed. </summary>
    public int ClaimCount { get; private set; }

    /// <summary>Independent snapshot of each type of remaining number of prizes; if there are no types of goals in the non-specified method, all 0s will be returned. </summary>
    public ResinKindValues<int> RemainingCounts
    {
        get
        {
            var remaining = new ResinKindValues<int>();
            if (_usage.Mode == ResinUsageMode.PerType)
            {
                foreach (var kind in ResinKinds.InOrder)
                    remaining[kind] = Math.Max(0, _usage.Counts[kind] - _claims[kind]);
            }
            return remaining;
        }
    }

    /// <summary>Whether the target has been reached; it will always be false when it is exhausted. </summary>
    public bool IsTargetReached => _usage.Mode switch
    {
        ResinUsageMode.RunCount => ClaimCount >= _usage.RunCount,
        ResinUsageMode.PerType => ResinKinds.InOrder.All(kind => _claims[kind] >= _usage.Counts[kind]),
        _ => false
    };

    /// <summary>Return to the candidates provided by the interface, with the ability to be used directly and allowed this time, arranged in a fixed order; it will be empty after reaching the standard. </summary>
    /// <param name="offered">Resin is available for the interface recognized by the task. </param>
    /// <returns> Candidate resins to try in order. </returns>
    public IReadOnlyList<ResinKind> Candidates(IReadOnlySet<ResinKind> offered)
        => IsTargetReached ? Array.Empty<ResinKind>() : ResinKinds.InOrder
            .Where(kind => offered.Contains(kind) && _supports[kind] == ResinKindSupport.Direct
                && (_usage.Mode == ResinUsageMode.PerType
                    ? _claims[kind] < _usage.Counts[kind]
                    : _usage.Allowed[kind]))
            .ToArray();

    /// <summary>Return in order the types whose abilities were added before the war and are allowed this time; when specified separately, it will be judged as if the target of this type is greater than 0. </summary>
    public IReadOnlyList<ResinKind> ReplenishKinds => ResinKinds.InOrder
        .Where(kind => _supports[kind] == ResinKindSupport.Replenish
            && (_usage.Mode == ResinUsageMode.PerType ? _usage.Counts[kind] > 0 : _usage.Allowed[kind]))
        .ToArray();

    /// <summary>Record the successful reward; the original points will be counted into the actual points, and the other types will consume one each time. </summary>
    /// <param name="kind">The resin used to receive the award. </param>
    /// <param name="originalSpent">The actual original points consumed this time; 0 for non-original points. </param>
    public void RecordClaim(ResinKind kind, int originalSpent)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(originalSpent);
        // Only directly used resin participates in claiming prizes; supplementary consumption is recorded separately by RecordConsumed.
        if (_supports[kind] != ResinKindSupport.Direct)
            throw new ArgumentException("This type of resin cannot be used directly to claim prizes.", nameof(kind));
        _claims[kind]++;
        ClaimCount++;
        _consumed[kind] += kind == ResinKind.Original ? originalSpent : 1;
    }

    /// <summary>Record the consumption that does not belong to the reward collection, such as replenishing the boss before the battle; does not increase the number of reward collections. </summary>
    /// <param name="kind">Consumption type. </param>
    /// <param name="amount">Consumption, the original amount is points, and the rest is number. </param>
    public void RecordConsumed(ResinKind kind, int amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        _consumed[kind] += amount;
    }

    /// <summary>Generate independent report snapshots; continuing to record or modify reports will not affect each other. </summary>
    /// <param name="reason">The end reason of task judgment. </param>
    /// <returns>Resin report for this run. </returns>
    public ResinUsageReport BuildReport(ResinStopReason reason) => new()
    {
        Mode = _usage.Mode,
        ClaimCount = ClaimCount,
        TargetCount = _usage.Mode switch
        {
            ResinUsageMode.RunCount => _usage.RunCount,
            ResinUsageMode.PerType => ResinKinds.InOrder.Sum(kind => _usage.Counts[kind]),
            _ => null
        },
        TargetCounts = _usage.Mode == ResinUsageMode.PerType ? _usage.Counts.Clone() : null,
        Claims = _claims.Clone(),
        Consumed = _consumed.Clone(),
        StopReason = reason
    };
}
