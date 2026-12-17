using System;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Audio;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Configuration;

namespace BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;

/// <summary>Optional streaming capability; Ready only hands over the playback reference, and the return task still has HTTP until EOF. </summary>
public interface IStreamingTtsEngine : ITtsEngine
{
    /// <summary>The mixed sound line is judged according to this request; the existing single-engine implementation maintains the original behavior. </summary>
    bool CanStream(TtsRequest request) => true;
    /// <summary>Notified when the effective PCM water level is ready. Cancellation does not close the sent request; complete verification results are returned. </summary>
    Task<TtsResult> SynthesizeStreamingAsync(AppSettings settings, TtsRequest request,
        Action<StreamingPcmAudio> ready, IProgress<TtsPhase>? progress, CancellationToken cancellationToken);
}
