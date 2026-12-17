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
/// <summary>ReferenceAudioSelector: Genshin Impact’s automatic dubbing business type. </summary>
public sealed class ReferenceAudioSelector
{
    /// <summary>Choose dialogue layout based on evidence of color, dividers, and glyph geometry. </summary>
    public ReferenceSelection Select(VoiceBinding voice, string? emotion)
    {
        if (voice.References.Count == 0)
            throw new VoiceException(VoiceErrorCode.Configuration, "There is no reference audio for the vocal line.");
        var fallback = voice.References[0];
        if (string.IsNullOrWhiteSpace(emotion)) return new(fallback, ReferenceFallback.None);
        var match = voice.References.FirstOrDefault(audio => string.Equals(audio.Emotion, emotion, StringComparison.OrdinalIgnoreCase));
        if (match is not null) return new(match, ReferenceFallback.None);
        return new(fallback, voice.References.Any(audio => !string.IsNullOrWhiteSpace(audio.Emotion))
            ? ReferenceFallback.EmotionNotAvailable : ReferenceFallback.CharacterHasNoEmotionTags);
    }
}
