using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace BetterGenshinImpact.GameTask.Common.Resin;

/// <summary>A set of values ​​stored according to resin type, supporting structural equality comparison of nested values. </summary>
/// <typeparam name="T">The value type corresponding to each type of resin. </typeparam>
public sealed record ResinKindValues<T>
{
    /// <summary>The value corresponding to the concentrated resin. </summary>
    public T Condensed { get; set; } = default!;

    /// <summary>The value corresponding to the original resin. </summary>
    public T Original { get; set; } = default!;

    /// <summary>The value corresponding to the instant resin. </summary>
    public T Transient { get; set; } = default!;

    /// <summary>Value corresponding to fragile resin. </summary>
    public T Fragile { get; set; } = default!;

    /// <summary>Read and write by resin type; the indexer does not participate in JSON serialization. </summary>
    [JsonIgnore]
    public T this[ResinKind kind]
    {
        get => kind switch
        {
            ResinKind.Condensed => Condensed,
            ResinKind.Original => Original,
            ResinKind.Transient => Transient,
            ResinKind.Fragile => Fragile,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        set
        {
            switch (kind)
            {
                case ResinKind.Condensed: Condensed = value; break;
                case ResinKind.Original: Original = value; break;
                case ResinKind.Transient: Transient = value; break;
                case ResinKind.Fragile: Fragile = value; break;
                default: throw new ArgumentOutOfRangeException(nameof(kind));
            }
        }
    }
}

/// <summary>The resin usage sequence shared by all tasks. </summary>
public static class ResinKinds
{
    /// <summary>Condensed, original, momentary, fragile read-only sequence list. </summary>
    public static IReadOnlyList<ResinKind> InOrder { get; } = Array.AsReadOnly(new[]
    {
        ResinKind.Condensed, ResinKind.Original, ResinKind.Transient, ResinKind.Fragile
    });
}
