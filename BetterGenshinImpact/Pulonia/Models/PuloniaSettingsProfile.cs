using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// A named collection of shared settings that can be hung on any node and reused across plans; does not contain task structure, order, or references.
/// </summary>
public sealed class PuloniaSettingsProfile
{
    /// <summary>
    /// The stable solution ID is also the file name profiles/&lt;id&gt;.json.
    /// </summary>
    [JsonProperty("id", Required = Required.Always)]
    public string Id { get; set; } = PuloniaId.NewProfileId();

    /// <summary>
    /// Scheme display name.
    /// </summary>
    [JsonProperty("name", Required = Required.Always)]
    public string Name { get; set; } = "new plan";

    /// <summary>
    /// Solution description filled in by the user.
    /// </summary>
    [JsonProperty("description")]
    public string? Description { get; set; }

    /// <summary>
    /// Content revision number, incremented after successful saving, used to avoid overwriting by old edits.
    /// </summary>
    [JsonProperty("revision")]
    public long Revision { get; set; }

    /// <summary>
    /// A sparse collection of setting item IDs to values; setting items that do not appear continue to be inherited along the settings chain.
    /// </summary>
    [JsonProperty("settings", Required = Required.DisallowNull)]
    public JObject Settings { get; set; } = new();
}
