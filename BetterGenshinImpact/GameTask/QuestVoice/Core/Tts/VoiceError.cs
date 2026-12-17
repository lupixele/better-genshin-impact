// Ported from QuestVoice 1fc59d9c; retains Genshin Impact business algorithm, see QuestVoiceSessionFactory for host adaptation.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
namespace BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;

/// <summary>VoiceErrorCode: Genshin Impact automatic dubbing business type. </summary>
public enum VoiceErrorCode
{
    Configuration, Internal, Unreachable, Timeout, WeightRejected, SynthesisRejected,
    InterruptedResponse, InvalidAudio, SaveFailed, PlaybackDevice, Cancelled, BackendUnknown
}
/// <summary>VoiceException: Genshin Impact automatic dubbing business type. </summary>
public sealed class VoiceException(VoiceErrorCode code, string message, bool backendUnknown = false,
    Exception? innerException = null) : Exception(message, innerException)
{
    /// <summary>Code: Configuration, identity or status value of the current business object. </summary>
    public VoiceErrorCode Code { get; } = code;
    /// <summary>BackendUnknown: The configuration, identity, or status value of the current business object. </summary>
    public bool BackendUnknown { get; } = backendUnknown;
}
