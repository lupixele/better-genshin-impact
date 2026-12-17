using System;

namespace BetterGenshinImpact.GameTask.SkillCd;

/// <summary>
/// Skill CD display data for a single slot
/// </summary>
/// <param name="Remaining">Remaining seconds; NaN means unknown </param>
/// <param name="Total">The total duration of this round of cooling, less than or equal to 0 means the total duration is unknown</param>
public readonly record struct SkillCdSlot(double Remaining, double Total)
{
    /// <summary>
    /// Is it unknown (CD not recognized)
    /// </summary>
    public bool IsUnknown => double.IsNaN(Remaining);

    /// <summary>
    /// Cooled ratio: 0 means just released, 1 means ready; 0 when unknown or unknown total duration
    /// </summary>
    public double Progress => IsUnknown || Total <= 0 ? 0 : Math.Clamp(1 - Remaining / Total, 0, 1);
}

/// <summary>
/// Skill CD progress tracking: CD data only contains the remaining seconds. The total cooling time of each slot in this round is recorded here for the conversion ratio of the progress bar.
/// Each display source (cooldown trigger, automatic combo) holds one instance and is only used on its refresh thread
/// </summary>
public sealed class SkillCdProgressTracker
{
    /// <summary>
    /// When the remaining time exceeds this value (seconds) compared to the last time, it is deemed that the combat skill has been re-released and a new round of cooling begins.
    /// </summary>
    private const double RecastThresholdSeconds = 0.5;

    /// <summary>
    /// The total cooling time of each slot in this round, 0 means it is not currently cooling.
    /// </summary>
    private readonly double[] _totals = new double[SkillCdOverlayLayout.SlotCount];

    /// <summary>
    /// The remaining seconds for each slot
    /// </summary>
    private readonly double[] _lastRemaining = new double[SkillCdOverlayLayout.SlotCount];

    /// <summary>
    /// Update the total duration of each slot according to the latest remaining CD and generate display data
    /// </summary>
    /// <param name="slotCds">The remaining seconds of fixed 4 slots: null does not display; NaN means unknown; the rest are the remaining seconds, less than or equal to 0 means ready</param>
    /// <param name="knownTotal"> Query the known cooling time of the character by slot (custom rules, manual configuration or default configuration), and only call it at the beginning of a new round of cooling </param>
    public SkillCdSlot?[] Track(double?[] slotCds, Func<int, double?>? knownTotal = null)
    {
        var slots = new SkillCdSlot?[SkillCdOverlayLayout.SlotCount];
        for (var i = 0; i < slots.Length && i < slotCds.Length; i++)
        {
            var cd = slotCds[i];

            // 1. Not displayed, unknown or ready: end this round of cooling
            if (cd == null || double.IsNaN(cd.Value) || cd.Value <= 0)
            {
                _totals[i] = 0;
                _lastRemaining[i] = 0;
                slots[i] = cd == null ? null : new SkillCdSlot(double.IsNaN(cd.Value) ? double.NaN : 0, 0);
                continue;
            }

            // 2. Cooling down: If there is no cooling before or the remaining time has significantly increased, it will be regarded as a new round of cooling.
            // The cooldown prompt is only recognized after killing people. The first time you see it is often not the complete cooldown, so the known cooldown time of the character is given priority.
            var remaining = cd.Value;
            if (_totals[i] <= 0 || remaining > _lastRemaining[i] + RecastThresholdSeconds)
            {
                var known = knownTotal?.Invoke(i);
                _totals[i] = known is { } value && double.IsFinite(value) ? Math.Max(remaining, value) : remaining;
            }
            else if (remaining > _totals[i])
            {
                // If the remaining time after identification correction exceeds the total recorded time, the identification value shall prevail.
                _totals[i] = remaining;
            }

            _lastRemaining[i] = remaining;
            slots[i] = new SkillCdSlot(remaining, _totals[i]);
        }

        return slots;
    }

    /// <summary>
    /// Clear the cooling records of all slots
    /// </summary>
    public void Reset()
    {
        Array.Clear(_totals);
        Array.Clear(_lastRemaining);
    }
}
