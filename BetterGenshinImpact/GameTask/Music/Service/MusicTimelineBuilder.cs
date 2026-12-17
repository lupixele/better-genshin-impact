using BetterGenshinImpact.GameTask.Music.Model;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BetterGenshinImpact.GameTask.Music.Service;

public sealed class MusicTimelineBuilder(IInstrumentProfileService profileService) : IMusicTimelineBuilder
{
    public PerformanceTimeline Build(
        PerformanceScore score,
        InstrumentProfile outputProfile,
        int transpose)
    {
        return score.IsMidi
            ? BuildMidiTimeline(score, outputProfile, transpose)
            : BuildKeyTimeline(score, outputProfile, transpose);
    }

    private static PerformanceTimeline BuildMidiTimeline(
        PerformanceScore score,
        InstrumentProfile outputProfile,
        int transpose)
    {
        var enabledTracks = score.Tracks.Where(x => x.IsEnabled).Select(x => x.Index).ToHashSet();
        var selectedNotes = score.MidiNotes
            .Where(x => enabledTracks.Contains(x.TrackIndex))
            .ToList();
        var events = new List<PerformanceEvent>();
        var mappedTotal = 0;

        foreach (var track in score.Tracks)
        {
            track.MappedNoteCount = 0;
        }

        var notesByKey = new Dictionary<char, List<MidiNoteData>>();
        foreach (var note in selectedNotes)
        {
            if (!outputProfile.TryGetKey(note.NoteNumber + transpose, out var key))
            {
                continue;
            }

            mappedTotal++;
            var track = score.Tracks.FirstOrDefault(x => x.Index == note.TrackIndex);
            if (track != null)
            {
                track.MappedNoteCount++;
            }

            if (!notesByKey.TryGetValue(key, out var list))
            {
                list = [];
                notesByKey[key] = list;
            }

            list.Add(note);
        }

        // Notes on the same key are expanded according to the starting time: forced retriggering when overlapping, and release accurately falls on each note
        // Write your own end time instead of extending to the end of the overlapping chain.
        // For plucked string instruments, only the pressing edge is recognized; for sustainable instruments (french horn), the release timing is audible and must be precise.
        // Otherwise, the voices will bleed from each other and the sound will feel muddy.
        foreach (var pair in notesByKey)
        {
            var key = pair.Key;
            var ordered = pair.Value.OrderBy(x => x.Start).ToList();
            var hasHold = false;
            var holdStart = TimeSpan.Zero;
            var holdEnd = TimeSpan.Zero;
            foreach (var note in ordered)
            {
                if (hasHold)
                {
                    if (note.Start < holdEnd)
                    {
                        var retriggerUpTime = note.Start - RetriggerGap;
                        events.Add(new PerformanceEvent(
                            retriggerUpTime > holdStart ? retriggerUpTime : note.Start,
                            key,
                            PerformanceEventType.KeyUp));
                    }
                    else
                    {
                        events.Add(new PerformanceEvent(holdEnd, key, PerformanceEventType.KeyUp));
                    }
                }

                events.Add(new PerformanceEvent(note.Start, key, PerformanceEventType.KeyDown));
                holdStart = note.Start;
                holdEnd = note.End;
                hasHold = true;
            }

            if (hasHold)
            {
                events.Add(new PerformanceEvent(holdEnd, key, PerformanceEventType.KeyUp));
            }
        }

        score.MappedNoteCount = mappedTotal;
        score.RefreshPlayableRatio();
        var duration = selectedNotes.Count == 0 ? TimeSpan.Zero : selectedNotes.Max(x => x.End);
        return new PerformanceTimeline(Normalize(events), duration);
    }

    private PerformanceTimeline BuildKeyTimeline(
        PerformanceScore score,
        InstrumentProfile outputProfile,
        int transpose)
    {
        var sourceProfile = profileService.Find(score.Instrument);
        var isRawPassThrough = ReferenceEquals(sourceProfile, outputProfile) && transpose == 0;
        var events = new List<PerformanceEvent>();
        var mappedDownKeys = new HashSet<(TimeSpan Time, char Key)>();

        foreach (var item in score.SourceTimeline.Events)
        {
            char targetKey;
            if (isRawPassThrough)
            {
                targetKey = item.Key;
            }
            else if (sourceProfile.TryGetNote(item.Key, out var midiNote)
                     && outputProfile.TryGetKey(midiNote + transpose, out targetKey))
            {
                // Mapped to target instrument
            }
            else
            {
                continue;
            }

            events.Add(item with { Key = targetKey });
            if (item.Type == PerformanceEventType.KeyDown)
            {
                mappedDownKeys.Add((item.Time, item.Key));
            }
        }

        score.MappedNoteCount = mappedDownKeys.Count;
        score.RefreshPlayableRatio();
        return new PerformanceTimeline(Normalize(events), score.SourceTimeline.Duration);
    }

    private static readonly TimeSpan RetriggerGap = TimeSpan.FromMilliseconds(30);

    private static IReadOnlyList<PerformanceEvent> Normalize(IEnumerable<PerformanceEvent> source)
    {
        // Note: Stable sorting must be used in both sortings, and "release priority" secondary sorting cannot be used.
        // For "release/press" at the same moment, each producer is already in the correct order when inserting (release first);
        // If you rearrange by type, the release of the reshoot will be moved to the front of the last press of the same key.
        // Forming "release, press, press": the transport layer swallows a trigger, and the subsequent release pairing is overall shifted by one bit.
        // Press and hold is extended to the end of the overlapping chain (actually measured single key extension is tens of seconds), and the instrument can continue to feel muddy.
        var sorted = source
            .OrderBy(x => x.Time)
            .ToList();
        var activeCounts = new Dictionary<char, int>();
        var holdStarts = new Dictionary<char, TimeSpan>();
        var result = new List<PerformanceEvent>(sorted.Count);

        foreach (var item in sorted)
        {
            activeCounts.TryGetValue(item.Key, out var count);
            if (item.Type == PerformanceEventType.KeyDown)
            {
                if (count > 0 && holdStarts.TryGetValue(item.Key, out var holdStart))
                {
                    // The previous note of the same key has not been released yet (legato overlap): you must first release it and then press it.
                    // Otherwise, the key transport layer will discard this press - the repeating tone will never be sounded.
                    // The button will also be pressed until the entire overlapping chain ends (up to tens of seconds in actual measurements).
                    var retriggerUpTime = item.Time - RetriggerGap;
                    result.Add(new PerformanceEvent(
                        retriggerUpTime > holdStart ? retriggerUpTime : item.Time,
                        item.Key,
                        PerformanceEventType.KeyUp));
                }

                result.Add(item);
                holdStarts[item.Key] = item.Time;
                activeCounts[item.Key] = count + 1;
            }
            else
            {
                if (count <= 0)
                {
                    continue;
                }

                activeCounts[item.Key] = count - 1;
                if (count == 1)
                {
                    result.Add(item);
                    holdStarts.Remove(item.Key);
                }
                // count > 1: This release belongs to the hold that has been retriggered and closed before, and is swallowed directly.
            }
        }

        var previousDown = new Dictionary<char, TimeSpan>();
        var previousUpIndex = new Dictionary<char, int>();
        for (var index = 0; index < result.Count; index++)
        {
            var item = result[index];
            if (item.Type == PerformanceEventType.KeyDown)
            {
                if (previousUpIndex.TryGetValue(item.Key, out var upIndex)
                    && result[upIndex].Time == item.Time
                    && previousDown.TryGetValue(item.Key, out var downTime))
                {
                    var earlyTime = item.Time - RetriggerGap;
                    if (earlyTime > downTime)
                    {
                        result[upIndex] = result[upIndex] with { Time = earlyTime };
                    }
                }

                previousDown[item.Key] = item.Time;
            }
            else
            {
                previousUpIndex[item.Key] = index;
            }
        }

        // Note: Stable sorting must be used here and "release priority" cannot be used for secondary sorting.
        // The "release/press" at the same moment is already in the correct order during insertion (release first);
        // If you sort by type again, the release of the reshoot will be moved to the front of the last press of the same key.
        // Forming a "release, press, press", the transport layer will swallow a trigger and possibly stick the keys.
        return result
            .OrderBy(x => x.Time)
            .ToList();
    }
}
