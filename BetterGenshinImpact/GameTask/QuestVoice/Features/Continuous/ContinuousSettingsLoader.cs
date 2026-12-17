// Ported from QuestVoice 1fc59d9c; retains Genshin Impact business algorithm, see QuestVoiceSessionFactory for host adaptation.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Configuration;
using System.Text.Json;
namespace BetterGenshinImpact.GameTask.QuestVoice.Features.Continuous;
/// <summary>ContinuousSettingsLoader: Genshin Impact’s automatic dubbing business type. </summary>
public sealed class ContinuousSettingsLoader
{
    /// <summary>Verify the boundaries, references and parameter relationships of the configuration. </summary>
    public static void Validate(ContinuousSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.StableMilliseconds is < 1 or > 60000 || settings.MinimumStableFrames is < 2 or > 1000
            || settings.MaximumObservationGapMilliseconds <= settings.StableMilliseconds
            || settings.MaximumObservationGapMilliseconds > 300000
            || settings.LeaveDialogueMilliseconds is < 1 or > 300000
            || settings.LeaveDialogueMilliseconds > settings.MaximumObservationGapMilliseconds
            || settings.RecheckMilliseconds < settings.StableMilliseconds || settings.RecheckMilliseconds > 300000
            || settings.SignatureColumns is < 8 or > 1024 || settings.SignatureRows is < 4 or > 128
            || settings.SignatureColumns * settings.SignatureRows > 65536
            || !double.IsFinite(settings.SignatureDifferenceThreshold)
            || settings.SignatureDifferenceThreshold is <= 0 or > 1)
            throw new ArgumentException("Invalid continuous timing or signature bounds/relationships.", nameof(settings));
    }
}
