// Ported from QuestVoice 1fc59d9c; retains Genshin Impact business algorithm, see QuestVoiceSessionFactory for host adaptation.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;
namespace BetterGenshinImpact.GameTask.QuestVoice.Features.Tts;
/// <summary>AudioArtifactStore: Genshin Impact’s automatic dubbing business type. </summary>
public sealed class AudioArtifactStore : IAudioArtifactStore
{
    /// <summary>Write the complete audio to a temporary file first, and then atomically move it to the current round directory. </summary>
    public async Task<string> SaveAsync(string directory, byte[] wav, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = Path.Combine(directory, $"voice-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.wav");
        var temporary = path + ".partial";
        try
        {
            await Task.Run(() => Directory.CreateDirectory(directory), cancellationToken).ConfigureAwait(false);
            await File.WriteAllBytesAsync(temporary, wav, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Run(() => File.Move(temporary, path), cancellationToken).ConfigureAwait(false);
            return path;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new VoiceException(VoiceErrorCode.SaveFailed, $"Unable to save audio: {path}; {exception.Message}", false, exception);
        }
        finally
        {
            await Task.Run(() => { if (File.Exists(temporary)) File.Delete(temporary); }).ConfigureAwait(false);
        }
    }
}
