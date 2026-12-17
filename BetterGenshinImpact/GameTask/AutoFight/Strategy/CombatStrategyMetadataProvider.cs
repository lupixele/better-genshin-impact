using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.AutoFight.Script;

namespace BetterGenshinImpact.GameTask.AutoFight.Strategy;

/// <summary>Background loading list subtitles; cached by path and modification time, maximum 200 in a single batch, parallelism 2. </summary>
public static class CombatStrategyMetadataProvider
{
    /// <summary>In-process metadata cache, overwriting old entries when time changes. </summary>
    private static readonly ConcurrentDictionary<string, (DateTime Time, CombatStrategyMetadata Metadata)> _cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The trigger area reuses the loaded digest and does not access the disk additionally due to hovering. </summary>
    internal static string GetCachedSummary(string? path)
        => path != null && _cache.TryGetValue(path, out var cached) ? cached.Metadata.Summary : "";

    /// <summary>Read the file information of the current batch; damaged files are returned as metadata errors and do not affect other entries. </summary>
    public static async Task<IReadOnlyDictionary<string, CombatStrategyMetadata>> GetAsync(
        IReadOnlyList<CombatStrategyNode> files, CancellationToken ct)
    {
        var result = new ConcurrentDictionary<string, CombatStrategyMetadata>(StringComparer.OrdinalIgnoreCase);
        await Parallel.ForEachAsync(files.Where(f => !f.IsFolder && f.Strategy != null).Take(200),
            new ParallelOptions { MaxDegreeOfParallelism = 2, CancellationToken = ct }, (file, token) =>
            {
                token.ThrowIfCancellationRequested();
                var path = file.Strategy!.Path;
                if (_cache.TryGetValue(path, out var cached) && cached.Time == file.LastWriteTimeUtc)
                {
                    result[path] = cached.Metadata;
                    return ValueTask.CompletedTask;
                }
                CombatStrategyMetadata metadata;
                try
                {
                    metadata = Read(file, token);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    metadata = new("Parsing failed:" + ex.Message, ex.Message);
                }
                _cache[path] = (file.LastWriteTimeUtc, metadata);
                result[path] = metadata;
                return ValueTask.CompletedTask;
            });
        return result;
    }

    /// <summary>Extract roles and authors through existing parsers, and use streaming JSON token reading for keyboard and mouse recording. </summary>
    private static CombatStrategyMetadata Read(CombatStrategyNode file, CancellationToken ct)
    {
        var strategy = file.Strategy!;
        if (strategy.Kind == CombatStrategyKind.Txt)
            return new(string.Join(" · ", CombatScriptParser.Parse(strategy.Path).AvatarNames), null);
        if (strategy.Kind == CombatStrategyKind.Json)
        {
            var json = JsonCombatStrategyParser.ParseFile(strategy.Path);
            var parts = json.GetCharacterNames();
            if (!string.IsNullOrWhiteSpace(json.Info.Author)) parts.Insert(0, "author" + json.Info.Author);
            return new(string.Join(" · ", parts), null);
        }
        var info = new FileInfo(strategy.Path);
        if (info.Length > 5 * 1024 * 1024) return new($"file size{info.Length / 1024d / 1024:F1} MB", null);
        // The event object is not built; the file has been limited to 5 MB, and a Utf8JsonReader is used to scan sequentially after bytes are read.
        var bytes = File.ReadAllBytes(strategy.Path);
        ReadOnlySpan<byte> content = bytes;
        if (content.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) content = content[3..];
        var reader = new Utf8JsonReader(content, new JsonReaderOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        var count = 0;
        var time = 0d;
        var eventsDepth = -1;
        while (reader.Read())
        {
            ct.ThrowIfCancellationRequested();
            if (reader.TokenType == JsonTokenType.PropertyName && reader.CurrentDepth == 1 && reader.ValueTextEquals("macroEvents"))
            {
                if (!reader.Read() || reader.TokenType != JsonTokenType.StartArray) throw new InvalidDataException("macroEvents must be an array");
                eventsDepth = reader.CurrentDepth;
            }
            else if (eventsDepth >= 0)
            {
                if (reader.TokenType == JsonTokenType.EndArray && reader.CurrentDepth == eventsDepth) eventsDepth = -2;
                else if (reader.TokenType == JsonTokenType.StartObject && reader.CurrentDepth == eventsDepth + 1) count++;
                else if (reader.TokenType == JsonTokenType.PropertyName && reader.CurrentDepth == eventsDepth + 2 && reader.ValueTextEquals("time"))
                {
                    reader.Read();
                    time = reader.GetDouble();
                }
            }
        }
        if (eventsDepth != -2) throw new InvalidDataException("Recording file is missing macroEvents");
        var duration = TimeSpan.FromMilliseconds(Math.Max(0, time));
        return new($"Duration {(int)duration.TotalMinutes}:{duration.Seconds:00} · {count} events", null);
    }
}

/// <summary>Policy’s list subtitle and parsing error. </summary>
/// <param name="Summary">Involves characters, authors or recording duration. </param>
/// <param name="Error"> Reason for parsing failure, null if successful. </param>
public sealed record CombatStrategyMetadata(string Summary, string? Error);
