using System;
using System.Collections.Generic;
using System.Linq;
using BetterGenshinImpact.GameTask.Music.Model;

namespace BetterGenshinImpact.GameTask.Music.Service;

/// <summary>
/// "One key press" in guided follow-up: All keys (chords) pressed at the same time are combined into one.
/// </summary>
public sealed record MusicGuidedPress
{
    /// <summary> Its time point in the original score (the guide mode itself does not limit the rhythm, it is only used to arrange the interface in the order of the original score) </summary>
    public TimeSpan Time { get; init; }

    /// <summary>The keys that need to be pressed this time (more than one for chords) </summary>
    public char[] Keys { get; init; } = [];

    /// <summary>Key text used for interface display, such as "A" or "A + G" </summary>
    public string Display => string.Join(" + ", Keys);
}

/// <summary>
/// Cut the performance timeline into "one-keystroke" sequences.
///
/// According to the output convention of <see cref="MusicTimelineBuilder"/>: KeyDown at the same time point is a chord.
/// The retriggered KeyUp will be advanced by 30ms, so it will not be merged by mistake if they are gathered together according to time.
/// </summary>
public static class MusicGuidedSegmentBuilder
{
    /// <summary>
    /// The time error allowed to appear in the same keystroke.
    /// Take 25ms: the notes of the same chord in MIDI often have a sequence of 0 to 20ms (track derivation, quantization error).
    /// If the error is too small, a chord will be broken into several keystrokes, and the player will have to press slowly one finger at a time, resulting in a poor playing experience;
    /// And 25ms is far smaller than any real rhythmic interval (a sixteenth note at 120BPM also has 125ms), so consecutive notes will not be mistakenly merged.
    /// </summary>
    private static readonly TimeSpan ChordTolerance = TimeSpan.FromMilliseconds(25);

    public static IReadOnlyList<MusicGuidedPress> Build(PerformanceTimeline timeline)
    {
        var presses = new List<MusicGuidedPress>();
        var currentKeys = new List<char>();
        var currentTime = TimeSpan.Zero;
        var hasCurrent = false;

        // Stable sorting (consistent with MusicTimelineBuilder.Normalize: KeyDown at the same time comes first to facilitate merging chords)
        var events = timeline.Events
            .OrderBy(x => x.Time)
            .ThenBy(x => x.Type == PerformanceEventType.KeyDown ? 0 : 1);

        foreach (var item in events)
        {
            if (item.Type != PerformanceEventType.KeyDown)
            {
                continue;
            }

            if (!hasCurrent)
            {
                hasCurrent = true;
                currentTime = item.Time;
                currentKeys = [item.Key];
                continue;
            }

            if (item.Time - currentTime <= ChordTolerance)
            {
                if (!currentKeys.Contains(item.Key))
                {
                    currentKeys.Add(item.Key);
                }

                continue;
            }

            presses.Add(new MusicGuidedPress
            {
                Time = currentTime,
                Keys = currentKeys.ToArray()
            });
            currentTime = item.Time;
            currentKeys = [item.Key];
        }

        if (hasCurrent)
        {
            presses.Add(new MusicGuidedPress
            {
                Time = currentTime,
                Keys = currentKeys.ToArray()
            });
        }

        return presses;
    }
}
