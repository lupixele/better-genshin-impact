using Newtonsoft.Json;
using System.Collections.Generic;

namespace BetterGenshinImpact.Core.Script.Repositories;

/// <summary>The script warehouse registration information that has been pulled or maintained locally is independent of the browsing channel selected by the user. </summary>
public sealed class ScriptRepositoryRegistration
{
    /// <summary>Repository ID that remains unchanged when relocated or renamed. </summary>
    [JsonProperty("id")]
    public string Id { get; init; } = string.Empty;

    /// <summary>The warehouse name displayed on the resource selection interface. </summary>
    [JsonProperty("name")]
    public string Name { get; init; } = string.Empty;

    /// <summary>The location of the local pull directory. </summary>
    [JsonProperty("directory")]
    public string Directory { get; init; } = string.Empty;

    /// <summary> Whether to display in resource selection; after removal, the stable identity will remain for old tasks to read. </summary>
    [JsonProperty("enabled")]
    public bool IsEnabled { get; init; } = true;

    /// <summary>Source type: official is the built-in official source, remote is the managed remote source, and local is the local reference. </summary>
    [JsonProperty("kind")]
    public string Kind { get; init; } = "local";

    /// <summary>The same warehouse can be configured with multiple remote ends; the third-party interface only edits the current remote end. </summary>
    [JsonProperty("remotes")]
    public IReadOnlyList<ScriptRepositoryRemote> Remotes { get; init; } = [];

    /// <summary>The remote identifier currently in use; the official channel is determined by the shared ScriptConfig. </summary>
    [JsonProperty("active_remote_id")]
    public string? ActiveRemoteId { get; init; }

    /// <summary>Pull branch; official fixed release, third parties can specify by themselves. </summary>
    [JsonProperty("branch")]
    public string Branch { get; init; } = "release";

    /// <summary>The official identity is determined by the reserved ID, and protection cannot be circumvented by changing the name. </summary>
    [JsonIgnore]
    public bool IsOfficial => Id == ScriptRepositoryStore.OfficialRepositoryId;

    /// <summary>Only hosted official and third-party remote repositories allow pulling and resetting. </summary>
    [JsonIgnore]
    public bool IsRemote => IsOfficial || Kind == "remote";
}
