using BetterGenshinImpact.GameTask.Music.Model;
using BetterGenshinImpact.GameTask.Music.Service;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.MusicTests;

/// <summary>
/// mo-Tick chart (<see cref="MusicScoreFormat.MoTick"/>) analysis behavior test.
/// The expected value is taken from the calculation of the same text by the YQ_moTools reference implementation (yqrec.recording.parse_tick_text).
/// It only relies on temporary files and does not require the Assets submodule and game environment.
/// </summary>
public class MusicScoreParserMoTickTests
{
    /// <summary>
    /// Real recording file (v2, unit=frame): It should be converted into milliseconds by pressing capture, and the chords should be expanded into multiple keys at the same time.
    /// </summary>
    [Fact]
    public async Task ParseAsync_FrameUnitRecording_ConvertsFramesToMilliseconds()
    {
        var score = await ParseAsync("""
            {
              "version": 2,
              "format": "yqrec.recording",
              "score_format": "tick",
              "name": "谱面_tick_20261020_174428",
              "created_at": "2026-10-20T17:44:34+08:00",
              "instrument": { "id": "fwzs", "name": "风物之诗", "key_count": 21 },
              "capture": { "backend": "gdi", "fps": 31.49, "frames": 1005, "duration_ms": 31882.2 },
              "tick": { "unit": "frame", "text": "D14G13Q13E9F2H2V1E12A14D13R11G2WV16M18S34C3WG12M12TS14J11D2QN13C14A22F2H2EX13RN13TA14Q9F2H2QB13S14WJ26QEZ13B15S18B16AD17G16QSB14E9F2H2V1E12A13D14R9G2WV14M13S27C1WG12M13TS13J11D3QN13C13A23F1H2EX14RN13TA13Q10F2H2B1Q13S17WJ34QZ17B13S13F14AD12D14F13G" },
              "extra": { "profile": "default", "delta": 40 }
            }
            """);

        Assert.True(score.IsValid, score.Error);
        Assert.Equal(MusicScoreFormat.MoTick, score.Format);
        Assert.Equal("mo-Tick", score.FormatName);
        Assert.Equal("谱面_tick_20261020_174428", score.Name);
        Assert.Equal("风物之诗", score.Instrument);

        // 83 chords, 107 keys (no repeated counting within chords)
        Assert.Equal(107, score.NoteCount);

        var downs = Downs(score);
        AssertTime(0, downs[0]);
        Assert.Equal('D', downs[0].Key);
        AssertTime(444.573, downs[1]);
        Assert.Equal('G', downs[1].Key);
        AssertTime(857.390, downs[2]);
        AssertTime(1270.207, downs[3]);

        // Chord 13 WV: both keys pressed simultaneously
        var chord = downs.Where(x => Math.Abs(x.Time.TotalMilliseconds - 3366.049) < 1).ToList();
        Assert.Equal(2, chord.Count);
        Assert.Equal(['V', 'W'], chord.Select(x => x.Key).OrderBy(x => x).ToArray());

        // The final sound is 29659.337ms, and the minimum identifiable duration when pressing and lifting is 30ms.
        AssertTime(29659.337, downs[^1]);
        Assert.InRange(score.Duration.TotalMilliseconds - 29689.337, -1, 1);
    }

    /// <summary>
    /// Millisecond units for v3/v4: Sustain only determines the lift moment, not advancing the starting point of the next chord.
    /// </summary>
    [Fact]
    public async Task ParseAsync_MillisecondUnit_SustainDoesNotDelayNextChord()
    {
        var score = await ParseAsync("""
            {
              "type": "mo_tick",
              "name": "延音示例",
              "tick": { "unit": "ms", "text": "A[800]1000DF" }
            }
            """);

        Assert.True(score.IsValid, score.Error);
        var downs = Downs(score);
        Assert.Equal(3, downs.Count);
        AssertTime(0, downs[0]);
        Assert.Equal('A', downs[0].Key);
        AssertTime(1000, downs[1]);
        AssertTime(1000, downs[2]);
        Assert.Equal(['D', 'F'], downs.Skip(1).Select(x => x.Key).OrderBy(x => x).ToArray());

        // A is pressed and held for 800ms; D/F has no sustain, and it will remain for 30ms after pressing and lifting.
        var ups = score.SourceTimeline.Events
            .Where(x => x.Type == PerformanceEventType.KeyUp)
            .OrderBy(x => x.Time)
            .ToList();
        AssertTime(800, ups[0]);
        Assert.Equal('A', ups[0].Key);
        AssertTime(1030, ups[1]);
        AssertTime(1030, ups[2]);
    }

    /// <summary>
    /// Syntax Bounds: Align the measured parsing table of YQ_moTools rules document §5.
    /// </summary>
    [Theory]
    [MemberData(nameof(SyntaxCases))]
    public async Task ParseAsync_SyntaxEdgeCases_MatchReferenceImplementation(
        string text,
        double[] expectedDownTimes)
    {
        var score = await ParseAsync($$"""
            {
              "type": "motick",
              "tick": { "unit": "ms", "text": "{{text}}" }
            }
            """);

        Assert.True(score.IsValid, score.Error);
        var actual = Downs(score).Select(x => x.Time.TotalMilliseconds).ToArray();
        Assert.Equal(expectedDownTimes.Length, actual.Length);
        for (var i = 0; i < expectedDownTimes.Length; i++)
        {
            Assert.InRange(actual[i] - expectedDownTimes[i], -0.01, 0.01);
        }
    }

    /// <summary>
    /// Syntax Boundary Use Case Table: Text → Desired Press Time (milliseconds).
    /// </summary>
    public static TheoryData<string, double[]> SyntaxCases => new()
    {
        // Basic form: the number is the interval relative to the previous chord
        { "A1000F", [0, 1000] },
        // The first number is the leading silence, and multiple keys within the chord are simultaneously inscribed.
        { "1000AB200C", [1000, 1000, 1200] },
        // Case insensitive
        { "a100f", [0, 100] },
        // De-emphasis on repeated keys within a chord
        { "AA100F", [0, 100] },
        // Miscellaneous characters are ignored and 800 becomes a space (. not a tenor)
        { "A.800F", [0, 800] },
        // Non-numbers in brackets: the tenor is recorded as 0, but the entire paragraph is eaten
        { "A[abc]F", [0, 0] },
        // A chord only recognizes the first square bracket, and the second 900 becomes the interval
        { "A[800][900]F", [0, 900] },
        // Unclosed square brackets: are not treated as sustains and do not swallow up the following content.
        { "A[800", [0] },
        // Blanks retain sustain hooks, leading and trailing blanks are allowed within square brackets
        { "A [ 800 ]F", [0, 0] },
        // Pipes and spaces are just for readability: AB is a chord, C is a chord, DE is a chord
        { "AB|C 200 DE", [0, 0, 0, 200, 200] }
    };

    /// <summary>
    /// Missing tick nodes should give a readable parsing error rather than breaking the entire directory scan.
    /// </summary>
    [Fact]
    public async Task ParseAsync_MissingTick_ReturnsInvalidScore()
    {
        var score = await ParseAsync("""
            { "version": 4, "format": "yqrec.recording", "score_format": "tick", "name": "坏谱面" }
            """);

        Assert.False(score.IsValid);
        Assert.Contains("tick", score.Error);
    }

    /// <summary>
    /// When the frame unit lacks capture conversion data, an error should be reported instead of silently playing a messed up timeline in milliseconds.
    /// </summary>
    [Fact]
    public async Task ParseAsync_FrameUnitWithoutCapture_ReturnsInvalidScore()
    {
        var score = await ParseAsync("""
            { "type": "motick", "tick": { "unit": "frame", "text": "A1F" } }
            """);

        Assert.False(score.IsValid);
        Assert.Contains("frame", score.Error);
    }

    /// <summary>
    /// v1 compatible writing method: when tick is directly a string, it is parsed in milliseconds.
    /// </summary>
    [Fact]
    public async Task ParseAsync_TickAsPlainString_IsTreatedAsMilliseconds()
    {
        var score = await ParseAsync("""
            { "format": "yqrec.recording", "tick": "A100F" }
            """);

        Assert.True(score.IsValid, score.Error);
        Assert.Equal(MusicScoreFormat.MoTick, score.Format);
        Assert.Equal([0d, 100], Downs(score).Select(x => x.Time.TotalMilliseconds).ToArray());
    }

    /// <summary>
    /// Regression protection: YuanQin JSON without type is still parsed by AutoYuanQin and is not affected by structure sniffing.
    /// </summary>
    [Fact]
    public async Task ParseAsync_YuanQinWithoutType_StillParsesAsYuanQin()
    {
        var score = await ParseAsync("""
            { "name": "原琴", "bpm": 120, "notes": "Q[4]E[4]" }
            """);

        Assert.True(score.IsValid, score.Error);
        Assert.Equal(MusicScoreFormat.YuanQin, score.Format);
        Assert.Equal(2, score.NoteCount);
    }

    /// <summary>
    /// Adding new key-value pairs (any level, any type) unrelated to performance should not affect the parsing results.
    /// </summary>
    [Fact]
    public async Task ParseAsync_UnrelatedKeys_AreIgnored()
    {
        var score = await ParseAsync("""
            {
              "version": 4,
              "format": "yqrec.recording",
              "score_format": "tick",
              "name": "带扩展字段的谱面",
              "author": "YQ_moTools",
              "tags": ["风物之诗", "练习"],
              "notes": "这一层没有语义，不应被当作 AutoYuanQin 的 notes",
              "export": { "tool": "yqrec", "build": 123, "plugins": [{ "id": "x", "enabled": true }] },
              "ui": { "theme": "dark", "zoom": 1.5 },
              "instrument": { "id": "fwzs", "name": "风物之诗", "key_count": 21, "color": "#ffffff", "vendor": { "v": 2 } },
              "capture": { "backend": "gdi", "fps": 60, "frames": 10, "duration_ms": 150, "gpu": "n/a", "notes": "ignored" },
              "tick": {
                "unit": "ms",
                "text": "A[800]1000DF",
                "sustain": true,
                "manual_edits": [{ "at": 120, "by": "ray" }],
                "future_field": null
              },
              "checksum": "deadbeef"
            }
            """);

        Assert.True(score.IsValid, score.Error);
        Assert.Equal(MusicScoreFormat.MoTick, score.Format);
        Assert.Equal("mo-Tick", score.FormatName);
        Assert.Equal("带扩展字段的谱面", score.Name);
        Assert.Equal("风物之诗", score.Instrument);

        // Exactly the same as the baseline without extension fields
        var downs = Downs(score);
        Assert.Equal([0d, 1000, 1000], downs.Select(x => x.Time.TotalMilliseconds).ToArray());
        var aUp = score.SourceTimeline.Events.Single(x => x.Key == 'A' && x.Type == PerformanceEventType.KeyUp);
        AssertTime(800, aUp);
    }

    /// <summary>
    /// If future versions add a type field to mo-Tick charts (even if it is an unknown value), it will still be identified based on the structure tag and will not be considered unsupported.
    /// </summary>
    [Theory]
    [InlineData("tick")]
    [InlineData("tick_v5")]
    [InlineData("yqrec.recording")]
    public async Task ParseAsync_UnknownTypeWithMoTickMarkers_StillParsesAsMoTick(string type)
    {
        var score = await ParseAsync($$"""
            {
              "type": "{{type}}",
              "format": "yqrec.recording",
              "score_format": "tick",
              "tick": { "unit": "ms", "text": "A100F" }
            }
            """);

        Assert.True(score.IsValid, score.Error);
        Assert.Equal(MusicScoreFormat.MoTick, score.Format);
        Assert.Equal([0d, 100], Downs(score).Select(x => x.Time.TotalMilliseconds).ToArray());
    }

    /// <summary>
    /// An error must be reported for unknown time units: otherwise, beats written by frame/beat will be treated as milliseconds of silent playback and a confusing timeline.
    /// </summary>
    [Fact]
    public async Task ParseAsync_UnknownTickUnit_ReturnsInvalidScore()
    {
        var score = await ParseAsync("""
            { "type": "motick", "tick": { "unit": "beat", "text": "A1F" } }
            """);

        Assert.False(score.IsValid);
        Assert.Contains("时间单位", score.Error);
    }

    /// <summary>
    /// When rootFolder is empty and parsing fails, only invalid beats should be returned and no exceptions can be thrown (otherwise the caller will crash directly).
    /// </summary>
    [Fact]
    public async Task ParseAsync_InvalidSheetWithEmptyRootFolder_ReturnsInvalidScore()
    {
        var folder = Path.Combine(Path.GetTempPath(), "bgi-music-tests");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"mo-tick-broken-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(path, """{ "type": "motick" }""");
        try
        {
            var parser = new MusicScoreParser();
            var score = await parser.ParseAsync(path, string.Empty, CancellationToken.None);
            Assert.False(score.IsValid);
            Assert.Contains("tick", score.Error);
            Assert.False(string.IsNullOrWhiteSpace(score.RelativePath));
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// Very long numbers cannot bypass the upper limit check because long overflow wraps into a decimal value:
    /// 18446744073709556616 = 2^64 + 5000, which is exactly 5000ms after wrapping, and was once silently accepted.
    /// </summary>
    [Theory]
    [InlineData("18446744073709556616A", "间隔")]
    [InlineData("99999999999A", "间隔")]
    [InlineData("86400001A", "间隔")]
    [InlineData("A[86400001]F", "延音")]
    [InlineData("A[18446744073709556616]F", "延音")]
    public async Task ParseAsync_OverflowingNumbers_AreRejected(string text, string errorKeyword)
    {
        var score = await ParseAsync($$"""
            { "type": "motick", "tick": { "unit": "ms", "text": "{{text}}" } }
            """);

        Assert.False(score.IsValid);
        Assert.Contains(errorKeyword, score.Error);
    }

    /// <summary>
    /// The upper limit value itself is legal: it can be passed in exactly 24 hours without being accidentally killed.
    /// </summary>
    [Fact]
    public async Task ParseAsync_GapAtUpperBound_IsAccepted()
    {
        var score = await ParseAsync("""
            { "type": "motick", "tick": { "unit": "ms", "text": "86400000A" } }
            """);

        Assert.True(score.IsValid, score.Error);
        AssertTime(86400000, Assert.Single(Downs(score)));
    }

    /// <summary>
    /// Get the pressed events sorted by time.
    /// </summary>
    /// <param name="score">Analysis result</param>
    /// <returns>Press event list</returns>
    private static List<PerformanceEvent> Downs(PerformanceScore score)
    {
        return score.SourceTimeline.Events
            .Where(x => x.Type == PerformanceEventType.KeyDown)
            .OrderBy(x => x.Time)
            .ThenBy(x => x.Key)
            .ToList();
    }

    /// <summary>
    /// Assert press time (milliseconds, tolerance 0.01ms).
    /// </summary>
    /// <param name="expectedMilliseconds">Expected milliseconds </param>
    /// <param name="evt">Actual event</param>
    private static void AssertTime(double expectedMilliseconds, PerformanceEvent evt)
    {
        Assert.InRange(evt.Time.TotalMilliseconds - expectedMilliseconds, -0.01, 0.01);
    }

    /// <summary>
    /// Call the parser after writing the JSON text to a temporary file.
    /// </summary>
    /// <param name="json">Music score JSON text</param>
    /// <returns>Analysis result</returns>
    private static async Task<PerformanceScore> ParseAsync(string json)
    {
        var folder = Path.Combine(Path.GetTempPath(), "bgi-music-tests");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"mo-tick-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(path, json);
        try
        {
            var parser = new MusicScoreParser();
            Assert.True(parser.CanParse(path));
            return await parser.ParseAsync(path, folder, CancellationToken.None);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
