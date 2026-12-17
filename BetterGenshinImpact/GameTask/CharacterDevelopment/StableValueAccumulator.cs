using System;
using System.Collections.Generic;

namespace BetterGenshinImpact.GameTask.CharacterDevelopment;

/// <summary>
/// Continuous consistent value accumulator. Used to suppress single OCR jitter. Only when the same parsing result appears continuously for a specified number of times is it considered stable.
/// </summary>
/// <typeparam name="T">Structured result type involved in consistency comparison. </typeparam>
/// <param name="requiredCount">The number of consecutive times required to determine stability. </param>
internal sealed class StableValueAccumulator<T>(int requiredCount)
{
    private readonly int _requiredCount = requiredCount > 0
        ? requiredCount
        : throw new ArgumentOutOfRangeException(nameof(requiredCount));
    private readonly IEqualityComparer<T> _comparer = EqualityComparer<T>.Default;
    private T? _lastValue;
    private bool _hasValue;

    /// <summary>
    /// The number of consecutive occurrences of the current value.
    /// </summary>
    public int ConsecutiveCount { get; private set; }

    /// <summary>
    /// The maximum number of consecutive times reached in this round of sampling, used to generate failure diagnostic information.
    /// </summary>
    public int MaxConsecutiveCount { get; private set; }

    /// <summary>
    /// Add a valid sample value and return whether the current value has reached the stability requirement.
    /// </summary>
    public bool Add(T value)
    {
        if (_hasValue && _comparer.Equals(_lastValue!, value))
        {
            ConsecutiveCount++;
        }
        else
        {
            _lastValue = value;
            _hasValue = true;
            ConsecutiveCount = 1;
        }

        MaxConsecutiveCount = Math.Max(MaxConsecutiveCount, ConsecutiveCount);
        return ConsecutiveCount >= _requiredCount;
    }

    /// <summary>
    /// Clear the current sequence. Must be called when OCR is empty or parsing fails to avoid accumulation across invalid frames.
    /// </summary>
    public void Reset()
    {
        _lastValue = default;
        _hasValue = false;
        ConsecutiveCount = 0;
    }
}
