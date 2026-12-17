using System;
using System.Linq;
using BetterGenshinImpact.Helpers;
using Newtonsoft.Json;

namespace BetterGenshinImpact.Core.Script.Repositories;

/// <summary>Stable positioning and confirmed source versions of warehouse resources; does not include local cache paths. </summary>
public sealed class ScriptResourceReference
{
    /// <summary>The stable ID registered by the warehouse. </summary>
    [JsonProperty("repository_id", Required = Required.Always)]
    public string RepositoryId { get; init; } = string.Empty;

    /// <summary>The resource path relative to the warehouse repo/ content directory. </summary>
    [JsonProperty("relative_path", Required = Required.Always)]
    public string RelativePath { get; init; } = string.Empty;

    /// <summary>Git submission or file source version of resource location, content retention must be completed before confirming the save task. </summary>
    [JsonProperty("approved_revision", Required = Required.Always)]
    public string ApprovedRevision { get; init; } = string.Empty;

    /// <summary>Does not contain the version parameter scope key to prevent resources with the same name from sharing parameters across warehouses. </summary>
    [JsonIgnore]
    public string ScopeKey => RepositoryId + "/" + RelativePath;

    /// <summary>Establish independent positioning for sub-resources of the same version. </summary>
    public ScriptResourceReference WithPath(string path) => new()
    {
        RepositoryId = RepositoryId, RelativePath = ScriptRepositorySnapshot.NormalizePath(path),
        ApprovedRevision = ApprovedRevision
    };

    /// <summary> Establishes a position for the explicitly adopted new version, leaving the original object unchanged. </summary>
    public ScriptResourceReference WithRevision(string revision) => new()
    {
        RepositoryId = RepositoryId, RelativePath = RelativePath, ApprovedRevision = revision
    };

    /// <summary>
    /// Check the warehouse ID format: the official warehouse is fixed as <c>official</c>, and other warehouses are <c>rep_</c> + 16-digit short ID.
    /// The ID will be used directly as the directory name, so the format must be strictly limited.
    /// </summary>
    public static bool IsValidRepositoryId(string? repositoryId)
        => repositoryId == ScriptRepositoryStore.OfficialRepositoryId || ShortId.IsMatch(repositoryId, "rep");

    /// <summary>Reject path escapes, invalid identities, and unsupported version formats. </summary>
    public void Validate()
    {
        if (!IsValidRepositoryId(RepositoryId)
            || ApprovedRevision.Length is not (40 or 64)
            || !ApprovedRevision.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f')
            || string.IsNullOrWhiteSpace(RelativePath))
            throw new ArgumentException("The warehouse resource identity or pinned version is invalid.");
        if (ScriptRepositorySnapshot.NormalizePath(RelativePath) != RelativePath)
            throw new ArgumentException("Warehouse resource paths must use normalized relative paths.");
    }
}
