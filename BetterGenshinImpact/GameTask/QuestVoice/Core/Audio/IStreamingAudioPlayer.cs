using System.Threading;
using System.Threading.Tasks;

namespace BetterGenshinImpact.GameTask.QuestVoice.Core.Audio;

/// <summary> Play incremental PCM over the lifetime of an existing single device, without creating output for each slice. </summary>
public interface IStreamingAudioPlayer : IAudioPlayer
{
    /// <summary>Play to normal EOF; cancel to stop local output immediately and do not have HTTP cancellation rights. </summary>
    Task PlayStreamingAsync(StreamingPcmAudio source, CancellationToken cancellationToken);
}
