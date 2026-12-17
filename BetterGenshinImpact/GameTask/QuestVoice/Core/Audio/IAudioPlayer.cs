// Ported from QuestVoice 1fc59d9c; retains Genshin Impact business algorithm, see QuestVoiceSessionFactory for host adaptation.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
namespace BetterGenshinImpact.GameTask.QuestVoice.Core.Audio;

/// <summary>IAudioPlayer: Genshin Impact’s automatic dubbing business type. </summary>
public interface IAudioPlayer
{
    /// <summary>Play the full WAV in a worker thread using the default shared output, which can be canceled and waits for actual completion. </summary>
    Task PlayAsync(byte[] wav, CancellationToken cancellationToken);
    /// <summary>Requests the current output device to stop. </summary>
    void Stop();
}
