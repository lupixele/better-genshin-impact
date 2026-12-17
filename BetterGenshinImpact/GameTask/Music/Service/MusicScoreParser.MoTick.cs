using BetterGenshinImpact.GameTask.Music.Model;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Text;

namespace BetterGenshinImpact.GameTask.Music.Service;

/// <summary>
/// Analysis implementation of mo-Tick chart (<see cref="MusicScoreFormat.MoTick"/>).
/// The music chart comes from the YQ_moTools recording and export. The syntax of the tick text is
/// "Chord letter string + relative millisecond interval + optional [sustain milliseconds]":
/// <code>
/// A1000F // Press A for 0ms; press F for 1000ms
/// A[800]1000DF // 0ms press A and hold to 800ms; at 1000ms press D+F
/// </code>
/// The number is always the interval between "the pressing of the previous chord → the pressing of this chord", [ms] does not advance the time axis.
/// Whitespace and other characters (., | + - /, etc.) are silently ignored according to the rules.
/// </summary>
public sealed partial class MusicScoreParser
{
    /// <summary>
    /// YQ_moTools The format flag of the recorded file, used to identify mo-Tick beats when there is no type field.
    /// </summary>
    private const string MoTickFileFormat = "yqrec.recording";

    /// <summary>
    /// Internal flag representing mo-Tick in format dispatch.
    /// </summary>
    private const string MoTickTypeName = "motick";

    /// <summary>
    /// The maximum number of milliseconds allowed for a single interval (24 hours), used to intercept obviously erroneous time numbers.
    /// </summary>
    private const long MaxGapMilliseconds = 24 * 60 * 60 * 1000;

    /// <summary>
    /// Expand the mo-Tick chart into an absolute timeline.
    /// </summary>
    /// <param name="json">The entire chart is JSON, tick.unit and capture determine the time base</param>
    /// <returns>Key event timeline sorted by time</returns>
    private static PerformanceTimeline ParseMoTickTimeline(JObject json)
    {
        var tickNode = json["tick"] ?? throw new FormatException("mo-Tick beatmap is missing tick field");
        string text;
        double unitScale;
        if (tickNode is JObject tickObject)
        {
            text = GetString(tickObject, "text", string.Empty);
            unitScale = ResolveTickUnitScale(json, tickObject);
        }
        else
        {
            // v1 compatible writing method: tick is directly text, processed in milliseconds
            text = tickNode.ToString();
            unitScale = 1d;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            throw new FormatException("The tick.text of mo-Tick chart is empty");
        }

        var events = new List<PerformanceEvent>();
        var end = TimeSpan.Zero;
        var onset = 0d;
        foreach (var note in ParseMoTickText(text))
        {
            // The interval is "the pressing of the previous chord → the pressing of this chord", and the sustain does not participate in the advancement.
            onset += note.GapMilliseconds * unitScale;
            // When [ms] is not written, it is regarded as pressing and lifting, and there is still a minimum duration that can be recognized by the game.
            var duration = Math.Max(note.SustainMilliseconds * unitScale, LowestLatencyMilliseconds);
            AddNote(events, TimeSpan.FromMilliseconds(onset), TimeSpan.FromMilliseconds(duration), note.Keys);
            if (onset + duration > end.TotalMilliseconds)
            {
                end = TimeSpan.FromMilliseconds(onset + duration);
            }
        }

        if (events.Count == 0)
        {
            throw new FormatException("The mo-Tick chart does not resolve any notes.");
        }

        return new PerformanceTimeline(ApplyRepeatedKeyGap(events), end);
    }

    /// <summary>
    /// Structure sniffing: YQ_moTools recording files do not have a type field.
    /// Identified by format tag, or score_format="tick" and presence of tick node.
    /// Other key-value pairs unrelated to performance are not involved in the judgment.
    /// </summary>
    /// <param name="json">The entire chart JSON</param>
    /// <returns>Whether it is a mo-Tick chart</returns>
    private static bool IsMoTickJson(JObject json)
    {
        var fileFormat = GetString(json, "format", string.Empty).Trim();
        if (string.Equals(fileFormat, MoTickFileFormat, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var scoreFormat = GetString(json, "score_format", string.Empty).Trim();
        return string.Equals(scoreFormat, "tick", StringComparison.OrdinalIgnoreCase) && json["tick"] != null;
    }

    /// <summary>
    /// Parsing tick.unit: milliseconds starting from v3; the "frame" of old v2 files needs to be converted into milliseconds based on the collection duration.
    /// Unknown units will always report an error to avoid playing the silent beats written by frame/beat as milliseconds.
    /// </summary>
    /// <param name="json">The entire chart JSON, used to read capture</param>
    /// <param name="tick">tick node </param>
    /// <returns>The chart value multiplied by this coefficient is milliseconds</returns>
    private static double ResolveTickUnitScale(JObject json, JObject tick)
    {
        var unit = GetString(tick, "unit", "ms").Trim().ToLowerInvariant();
        if (unit is "ms" or "millisecond" or "milliseconds")
        {
            return 1d;
        }

        if (unit is not ("frame" or "frames"))
        {
            throw new FormatException($"Unsupported mo-Tick time unit:{unit}（仅支持 ms / frame）");
        }

        var capture = json["capture"] as JObject;
        var duration = capture == null ? 0 : GetDouble(capture, "duration_ms", 0);
        var frames = capture == null ? 0 : GetDouble(capture, "frames", 0);
        if (frames <= 1 || duration <= 0)
        {
            throw new FormatException(
                "mo-Tick 谱面声明 tick.unit=\"frame\"，但 capture.duration_ms / capture.frames 不可用，无法换算毫秒");
        }

        // Recording tool timeline: frame 0 at 0ms, frames-1 at duration_ms
        return duration / (frames - 1);
    }

    /// <summary>
    /// Split tick text into chord sequences.
    /// Rules: Consecutive letters are a chord; numbers add up to the interval of the next chord;
    /// The [number] immediately following the chord is the holding time of the chord; leaving it blank leaves the sustain in the hook-up state.
    /// Other characters are silently discarded and interrupt the sustain hook.
    /// </summary>
    /// <param name="text">tick text</param>
    /// <returns>Chords in text order</returns>
    private static List<MoTickNote> ParseMoTickText(string text)
    {
        var notes = new List<MoTickNote>();
        var chord = new StringBuilder();
        long pendingGap = 0;
        var canSustain = false;
        var index = 0;

        void AddChord()
        {
            // pendingGap is limited to MaxGapMilliseconds during accumulation. There is no need to determine the upper limit here.
            notes.Add(new MoTickNote(chord.ToString(), pendingGap, 0));
            chord.Clear();
            pendingGap = 0;
        }

        while (index < text.Length)
        {
            var current = text[index];

            // White space only affects readability, does not create time, and does not interrupt sustain hooks.
            if (char.IsWhiteSpace(current))
            {
                index++;
                if (chord.Length > 0)
                {
                    AddChord();
                    canSustain = true;
                }

                continue;
            }

            // The number is the relative interval to the next chord
            if (char.IsAsciiDigit(current))
            {
                if (chord.Length > 0)
                {
                    AddChord();
                }

                canSustain = false;
                // The upper limit is determined immediately after each accumulation: ensuring that pendingGap never exceeds MaxGapMilliseconds.
                // The next round of "multiplying by 10 and adding ones" will not overflow long. If you leave the upper limit check until the end (AddChord),
                // Very long numbers will first overflow and wrap into decimal values ​​or even negative numbers, thus silently bypassing the check.
                pendingGap = pendingGap * 10 + (current - '0');
                if (pendingGap > MaxGapMilliseconds)
                {
                    throw new FormatException($"The interval between mo-Tick charts is too large: {pendingGap}ms");
                }

                index++;
                continue;
            }

            // Consecutive letters are the same chord
            if (char.IsAsciiLetter(current))
            {
                chord.Append(char.ToUpperInvariant(current));
                index++;
                continue;
            }

            // Other characters end the current chord first
            if (chord.Length > 0)
            {
                AddChord();
                canSustain = true;
            }

            if (current == '[' && canSustain)
            {
                var bracketEnd = text.IndexOf(']', index + 1);
                if (bracketEnd < 0)
                {
                    // Unclosed: It is not treated as a sustain, nor does it swallow up the following content.
                    canSustain = false;
                    index++;
                    continue;
                }

                var content = text[(index + 1)..bracketEnd];
                if (TryReadDigits(content, out var sustain) && notes.Count > 0)
                {
                    notes[^1] = notes[^1] with { SustainMilliseconds = sustain };
                }

                // A chord can have at most one sustain, and the second square bracket is treated as a miscellaneous character.
                canSustain = false;
                index = bracketEnd + 1;
                continue;
            }

            canSustain = false;
            index++;
        }

        if (chord.Length > 0)
        {
            AddChord();
        }

        return notes;
    }

    /// <summary>
    /// Read the sustain value in square brackets. Only pure numbers are accepted (leaving and trailing blanks are allowed), and the rest are considered invalid.
    /// When the upper limit is exceeded during the accumulation process, an error will be reported immediately to avoid overflowing and wrapping around long numbers to bypass the upper limit check.
    /// </summary>
    /// <param name="content">Text within square brackets</param>
    /// <param name="value">Analysis result</param>
    /// Is <returns> a legal value </returns>
    /// <exception cref="FormatException">The value exceeds the maximum allowed sustain </exception>
    private static bool TryReadDigits(string content, out long value)
    {
        value = 0;
        var trimmed = content.Trim();
        if (trimmed.Length == 0)
        {
            return false;
        }

        foreach (var c in trimmed)
        {
            if (!char.IsAsciiDigit(c))
            {
                value = 0;
                return false;
            }

            // The same as the interval: the upper limit is determined while accumulating. The value will not exceed MaxGapMilliseconds*10+9 and will not overflow.
            value = value * 10 + (c - '0');
            if (value > MaxGapMilliseconds)
            {
                throw new FormatException($"The sustain of the mo-Tick chart is too large: {value}ms");
            }
        }

        return true;
    }

    /// <summary>
    /// mo-Tick A chord in the text: key pressed, interval relative to the previous chord, and how long it was held.
    /// </summary>
    /// <param name="Keys">The key letters within the chord (may be repeated and will be removed when expanded) </param>
    /// <param name="GapMilliseconds">The interval relative to the starting point of the previous chord (milliseconds or frames, converted by tick.unit) </param>
    /// <param name="SustainMilliseconds">Press and hold duration (milliseconds or frames), 0 means press and lift </param>
    private sealed record MoTickNote(string Keys, long GapMilliseconds, long SustainMilliseconds);
}
