using Newtonsoft.Json;

namespace BetterGenshinImpact.Core.Script.Repositories;

/// <summary>The remote or mirror address of the same logical warehouse. Switching the address does not change the warehouse identity. </summary>
public sealed class ScriptRepositoryRemote
{
    /// <summary>The stable identifier of the remote end, used to select the current update address. </summary>
    [JsonProperty("id")]
    public string Id { get; init; } = string.Empty;

    /// <summary>The channel name displayed on the interface. </summary>
    [JsonProperty("name")]
    public string Name { get; init; } = string.Empty;

    /// <summary>Git remote address, does not contain separately stored authentication token. </summary>
    [JsonProperty("url")]
    public string Url { get; init; } = string.Empty;
}
