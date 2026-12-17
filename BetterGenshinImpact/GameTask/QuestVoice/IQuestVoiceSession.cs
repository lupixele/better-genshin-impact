using System;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Continuous;

namespace BetterGenshinImpact.GameTask.QuestVoice;

/// <summary>OCR, compositing and playback resources owned by One Round Dubbing; no game input required. </summary>
public interface IQuestVoiceSession : IAsyncDisposable
{
    /// Real event identified by <summary> frame. </summary>
    event Action<ContinuousFrameEvent>? FrameEvent;
    /// <summary>Real events of dubbing coordination. </summary>
    event Action<ContinuousVoiceEvent>? VoiceEvent;
    /// <summary>Start the single round pipeline. </summary>
    Task StartAsync(CancellationToken token);
    /// <summary>Receive the copied encoded frame. </summary>
    Task ObserveAsync(long sequence, TimeSpan at, ReadOnlyMemory<byte> bytes, CancellationToken token, bool dialogueExitConfirmed = false);
    /// <summary>Cancels pending work and drains issued backend requests. </summary>
    Task StopAsync();
    /// <summary>Close the local connection when the application exits. Normal stop does not close the backend. </summary>
    void AbortBackend();
}

/// <summary>A new round of resources is created at each startup, and the external configuration is re-read at this time. </summary>
public interface IQuestVoiceSessionFactory
{
    /// <summary>Verify the configuration and create resources. If it fails, background tasks must not be left behind. </summary>
    Task<IQuestVoiceSession> CreateAsync(CancellationToken token);
}
