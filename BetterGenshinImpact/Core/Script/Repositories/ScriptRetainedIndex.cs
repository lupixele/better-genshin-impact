using System.Collections.Generic;
using Newtonsoft.Json;

namespace BetterGenshinImpact.Core.Script.Repositories;

/// <summary>
/// A single warehouse has retained the archived index, corresponding to <c>Snapshots\&lt;Warehouse ID&gt;\retained.json</c>.
/// Archive block files are named only with short IDs; content identity and source revisions are only saved in this index and are not entered in the path.
/// </summary>
internal sealed class ScriptRetainedIndex
{
    /// Mapping of <summary>archive block ID (<c>blk_</c> + 16 bits) to content identity; ranges of the same identity reuse the same block across revisions. </summary>
    [JsonProperty("blocks")]
    public Dictionary<string, string> Blocks { get; init; } = [];

    /// Mapping of <summary>source revision to “scope path → archive block ID”; scope path such as <c>repo/pathing/local specialties</c>. </summary>
    [JsonProperty("revisions")]
    public Dictionary<string, Dictionary<string, string>> Revisions { get; init; } = [];
}
