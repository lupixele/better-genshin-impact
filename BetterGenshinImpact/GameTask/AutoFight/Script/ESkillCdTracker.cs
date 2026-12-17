using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.AutoFight.Config;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.GameTask.AutoFight.Script;

/// <summary>
/// E cooldown tracker that persists across combat.
/// It is not responsible for identification itself - only provides two basic operations:
///   <list type="bullet">
///     <item><description><see cref="Record"/>: Record the incoming CD value (pure storage, only record if >0) </description></item>
///     <item><description><see cref="ApplyFallback"/>: Make secret settings according to the character’s preset configuration </description></item>
///   </list>
/// It is up to the caller (Avatar) to decide when to call the bottom line.
/// You can query the E skill status of any character through <see cref="IsReady"/> / <see cref="GetRemainingCd"/>.
/// Track simple strategy nodes even across multiple battles and maps.
/// </summary>
public static class ESkillCdTracker
{
    /// <summary>Special handling category</summary>
    public enum FallbackType
    {
        /// <summary>No special processing, use existing logic </summary>
        None = 0,
        /// <summary>When OCR cannot read the CD, set it directly to the complete CD</summary>
        SetFull = 1,
        /// <summary>When OCR cannot read CD and the remaining CD is greater than 0, take min(remaining CD, complete CD)</summary>
        MinRemaining = 2
    }

    /// <summary>Character Name → FallbackType Mapping (hardcoded list) </summary>
    public static readonly Dictionary<string, FallbackType> CdFallbackMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Linea"] = FallbackType.SetFull,
        ["Mavica"] = FallbackType.MinRemaining,
        ["Falga"] = FallbackType.MinRemaining,
    };

    /// <summary>Character name → E skill ready timestamp (UTC) </summary>
    private static readonly ConcurrentDictionary<string, DateTime> EReadyAt = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>E key detection anti-shake: if triggered multiple times in a short period of time, only the last one will take effect</summary>
    private static CancellationTokenSource? _debounceCts;
    private static readonly object _debounceLock = new();

    private static readonly ILogger Logger = App.GetLogger<ConditionEvaluator>(); // ESkillCdTracker is a static class and cannot be used as a generic parameter

    /// <summary>
    /// Anti-shake triggers E skill CD detection.
    /// Multiple calls within a short period of time will only take effect for the last time. After a delay of 200ms, execute <paramref name="ocrFunc"/> and record/reveal the details.
    /// </summary>
    /// <param name="ocrFunc">Execute OCR function and return CD seconds (&gt;0 is a valid value) </param>
    /// <param name="characterName">Character name</param>
    /// <param name="ct">External cancellation token</param>
    public static void TriggerECheck(Func<double> ocrFunc, string characterName, CancellationToken ct)
    {
        CancellationTokenSource? oldCts;
        CancellationTokenSource newCts;
        lock (_debounceLock)
        {
            oldCts = _debounceCts;
            _debounceCts = newCts = new CancellationTokenSource();
        }

        // Only cancel the old CTS (wake up the old Task), Dispose is handled by the finally of the old Task itself
        try { oldCts?.Cancel(); } catch (ObjectDisposedException) { }

        var capturedCts = newCts;
        var debounceToken = capturedCts.Token;

        Task.Run(() =>
        {
            try
            {
                ct.ThrowIfCancellationRequested();

                // Wait for the 200ms anti-shake window and exit early when there is a new trigger or external cancellation.
                if (debounceToken.WaitHandle.WaitOne(200)) return;

                ct.ThrowIfCancellationRequested();
                debounceToken.ThrowIfCancellationRequested();

                var cd = ocrFunc();

                ct.ThrowIfCancellationRequested();
                debounceToken.ThrowIfCancellationRequested();

                var recordedCd = Record(characterName, cd);
                if (recordedCd <= 0)
                {
                    recordedCd = ApplyFallback(characterName);
                }

                if (recordedCd > 0)
                {
                    Logger.LogInformation("{Name} Elemental combat skills, cd: {Cooldown} seconds",
                        characterName, Math.Round(recordedCd, 2));
                }
                else
                {
                    Logger.LogWarning("{Name} The combat skills CD has not been updated", characterName);
                }
            }
            catch (OperationCanceledException) { }
            finally
            {
                capturedCts.Dispose();
            }
        }, CancellationToken.None);
    }

    /// <summary>
    /// Log the incoming CD value. > 0, otherwise ignored.
    /// </summary>
    /// <param name="characterName">Character name</param>
    /// <param name="cdSeconds">Cooldown seconds</param>
    /// <returns>The actual recorded value (<= 0 means not recorded) </returns>
    public static double Record(string characterName, double cdSeconds)
    {
        if (string.IsNullOrEmpty(characterName) || cdSeconds <= 0) return 0;
        EReadyAt[characterName] = DateTime.UtcNow.AddSeconds(cdSeconds);
        return cdSeconds;
    }

    /// <summary>
    /// Set up the CD according to <see cref="CdFallbackMap"/>.
    /// Returns the actual recorded CD value, and returns 0 when there is no bottom line or the bottom line fails.
    /// </summary>
    internal static double ApplyFallback(string characterName, bool log = true)
    {
        if (!CdFallbackMap.TryGetValue(characterName, out var fallbackType)) return 0;

        if (!DefaultAutoFightConfig.CombatAvatarMap.TryGetValue(characterName, out var cfg)) return 0;

        var cfgCd = cfg.SkillCd > 0 ? cfg.SkillCd : cfg.SkillHoldCd;
        if (cfgCd <= 0) return 0;

        if (fallbackType == FallbackType.SetFull)
        {
            Record(characterName, cfgCd);
            if (log)
                Logger.LogInformation("{Name} Click elemental combat skills, cd: {Cd} seconds (secure setting)", characterName, Math.Round(cfgCd, 2));
            return cfgCd;
        }
        else if (fallbackType == FallbackType.MinRemaining)
        {
            var remaining = GetRemainingCd(characterName);
            var actual = remaining > 0 ? Math.Min(remaining, cfgCd) : cfgCd;
            EReadyAt[characterName] = DateTime.UtcNow.AddSeconds(actual);
            if (log)
                Logger.LogInformation("{Name} Click elemental combat skills, cd: {Cd} seconds (secure setting)", characterName, Math.Round(actual, 2));
            return actual;
        }

        return 0;
    }

    /// <summary>
    /// Get the remaining cooldown seconds of the specified character's E skill.
    /// Returns 0 (ready) when there are no records (either never released or expired).
    /// </summary>
    public static double GetRemainingCd(string characterName)
    {
        if (string.IsNullOrEmpty(characterName)) return 0;
        if (EReadyAt.TryGetValue(characterName, out var readyAt))
        {
            var remaining = (readyAt - DateTime.UtcNow).TotalSeconds;
            return remaining > 0 ? remaining : 0;
        }

        return 0;
    }

    /// <summary>
    /// Determine whether the specified character's E skill is ready.
    /// </summary>
    public static bool IsReady(string characterName)
    {
        return GetRemainingCd(characterName) <= 0;
    }

    /// <summary>
    /// Clear E cooldown records for all characters (for debugging or reset).
    /// </summary>
    public static void Clear()
    {
        EReadyAt.Clear();
    }
}
