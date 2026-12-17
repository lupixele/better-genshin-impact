using Newtonsoft.Json;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// Instance settings <c>User/Pulonia/instances/&lt;Instance directory name&gt;/settings.json</c>: The only Pulonia settings saved per instance.
/// It only describes "which account the game of this instance is currently logged into" and does not enter plans and snapshots.
/// </summary>
public sealed class PuloniaInstanceSettings
{
    /// <summary>Currently supported instance setting format version. </summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>Format version, missing or different, refuses to read. </summary>
    [JsonProperty("schema_version", Required = Required.Always)]
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>
    /// The current account ID of the instance; <c>null</c> means "undetermined" (for example, the switch fails midway), and the operation following the current account will enter pending processing.
    /// Fields must be written out; missing fields are considered format errors.
    /// </summary>
    [JsonProperty("current_account_id", Required = Required.AllowNull)]
    public string? CurrentAccountId { get; set; }
}

/// <summary>
/// One item when listing instance settings: the instance directory name and its settings.
/// </summary>
/// <param name="DirectoryName">Instance directory name, such as <c>primary</c>, <c>webview-small a</c></param>
/// <param name="Settings">Read instance settings </param>
public sealed record PuloniaInstanceSettingsEntry(string DirectoryName, PuloniaInstanceSettings Settings);
