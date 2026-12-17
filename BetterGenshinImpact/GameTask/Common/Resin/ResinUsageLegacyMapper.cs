namespace BetterGenshinImpact.GameTask.Common.Resin;

/// <summary>Purely computational mapping between old entry fields and unified resin settings, no configuration reading or logging. </summary>
public static class ResinUsageLegacyMapper
{
    /// <summary> Convert the old fields of the Secret Realm; the total number of 20, 40 and regardless of the level is the number of times to receive the original prize. </summary>
    /// <param name="specifyResinUse">Whether to specify the resin times separately. </param>
    /// <param name="original">The original number of times regardless of gear level. </param>
    /// <param name="condensed">Concentration times. </param>
    /// <param name="transient">The number of moments. </param>
    /// <param name="fragile">Number of vulnerable times. </param>
    /// <param name="original20">20 original points. </param>
    /// <param name="original40">40 original points. </param>
    /// <param name="warning">The warning returned when mixing gears is recorded by the caller on demand. </param>
    /// <returns>Unified resin settings. </returns>
    public static ResinUsage FromDomain(bool specifyResinUse, int original, int condensed, int transient,
        int fragile, int original20, int original40, out string? warning)
    {
        var usage = FromStygian(specifyResinUse, original, condensed, transient, fragile);
        usage.Counts.Original = original + original20 + original40;
        warning = null;

        // A single old gear can be expressed as a new strategy; when mixed, the quota of each gear cannot be retained, only the total number of times is retained.
        if (specifyResinUse && (original20 != 0 || original40 != 0))
        {
            if (original != 0 || (original20 != 0 && original40 != 0))
                warning = "The old secret realm settings used a mixture of original resin levels, the number of times of receiving rewards has been merged and the default level has been used.";
            else
                usage.OriginalTier = original40 != 0 ? OriginalResinTier.Prefer40 : OriginalResinTier.Only20;
        }
        return usage;
    }

    /// <summary>Convert the old fields of Netherworld; use the default enrichment and original depletion rules when turning off separate designation. </summary>
    /// <param name="specifyResinUse">Whether to specify the resin times separately. </param>
    /// <param name="original">Original times. </param>
    /// <param name="condensed">Concentration times. </param>
    /// <param name="transient">The number of moments. </param>
    /// <param name="fragile">Number of vulnerable times. </param>
    /// <returns>Unify the resin settings; the number of hiding times is still retained for use when switching back to mode. </returns>
    public static ResinUsage FromStygian(bool specifyResinUse, int original, int condensed, int transient, int fragile) => new()
    {
        Mode = specifyResinUse ? ResinUsageMode.PerType : ResinUsageMode.Exhaust,
        Counts = new() { Original = original, Condensed = condensed, Transient = transient, Fragile = fragile }
    };

    /// <summary> Converts the old field of the leader; depletion mode also retains two supplementary switches. </summary>
    /// <param name="specifyRunCount">Whether to specify the number of times to claim the prize. </param>
    /// <param name="runCount">The target number of successful rewards. </param>
    /// <param name="useTransient">Whether to use Moment Supplement. </param>
    /// <param name="useFragile"> Whether to use fragile supplements. </param>
    /// <returns>Unified resin settings. </returns>
    public static ResinUsage FromBoss(bool specifyRunCount, int runCount, bool useTransient, bool useFragile) => new()
    {
        Mode = specifyRunCount ? ResinUsageMode.RunCount : ResinUsageMode.Exhaust,
        RunCount = runCount,
        Allowed = new() { Original = true, Transient = useTransient, Fragile = useFragile }
    };

    /// <summary>Convert the Leyline Flower old field; running out and taking the smallest value is equivalent to the specified number of times and ending early when the resin is insufficient. </summary>
    /// <param name="isResinExhaustionMode"> Whether to exhaust mode. </param>
    /// <param name="openModeCountMin">Whether it is a smaller value than the number of manual operations. </param>
    /// <param name="count">Number of manual prize claims. </param>
    /// <param name="useTransient">Whether to use Xu Mo. </param>
    /// <param name="useFragile"> Whether to use fragile. </param>
    /// <returns>Unified resin settings. </returns>
    public static ResinUsage FromLeyLine(bool isResinExhaustionMode, bool openModeCountMin, int count,
        bool useTransient, bool useFragile) => new()
    {
        Mode = isResinExhaustionMode && !openModeCountMin ? ResinUsageMode.Exhaust : ResinUsageMode.RunCount,
        RunCount = count,
        Allowed = new() { Condensed = true, Original = true, Transient = useTransient, Fragile = useFragile }
    };

    /// <summary>Unify the old synthesis retention amount; anything less than or equal to 0 means synthesizing according to the default amount. </summary>
    /// <param name="value">Old retained amount. </param>
    /// <returns>Non-negative retention. </returns>
    public static int NormalizeMinResinToKeep(int value) => value <= 0 ? 0 : value;

    /// <summary>Project the old switch of secret realm and ghost realm; RunCount is a new method. The old Boolean can only be projected to false and cannot be restored back and forth. </summary>
    /// <param name="usage">Uniform settings. </param>
    /// <returns> Whether to specify each resin separately. </returns>
    public static bool ToSpecifyResinUse(ResinUsage usage) => usage.Mode == ResinUsageMode.PerType;

    /// <summary> Projection leader old switch; only RunCount is true, cannot express PerType with old boolean. </summary>
    /// <param name="usage">Uniform settings. </param>
    /// <returns>Whether to specify the total number of times to receive prizes. </returns>
    public static bool ToBossSpecifyRunCount(ResinUsage usage) => usage.Mode == ResinUsageMode.RunCount;

    /// <summary>Projection Leyline Flower depletion switch; if you specify the new method respectively, the projection will lose its various targets. </summary>
    /// <param name="usage">Uniform settings. </param>
    /// <returns> Whether to refresh until exhausted. </returns>
    public static bool ToLeyLineIsResinExhaustionMode(ResinUsage usage) => usage.Mode == ResinUsageMode.Exhaust;

    /// <summary>The projected Leyline Flower's minimum value switch is false; the old "exhaust and minimum value" has been normalized and the original switch combination cannot be restored. </summary>
    /// <param name="usage">Uniform settings. </param>
    /// <returns>The normalized old entry no longer enables taking the smallest value. </returns>
    public static bool ToLeyLineOpenModeCountMin(ResinUsage usage) => false;
}
