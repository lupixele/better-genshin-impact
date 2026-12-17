// Ported from QuestVoice 1fc59d9c; retains Genshin Impact business algorithm, see QuestVoiceSessionFactory for host adaptation.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
namespace BetterGenshinImpact.GameTask.QuestVoice.Core.Configuration;

/// <summary>ContinuousSettings: Genshin Impact automatic dubbing business type. </summary>
public sealed record ContinuousSettings(int StableMilliseconds, int MinimumStableFrames,
    int MaximumObservationGapMilliseconds, int LeaveDialogueMilliseconds, int RecheckMilliseconds,
    int SignatureColumns, int SignatureRows, double SignatureDifferenceThreshold);
