using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using BetterGenshinImpact.Pulonia.Services;
using Newtonsoft.Json;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// Commit an immutable, serializable snapshot that is fixed at runtime.
/// </summary>
public sealed class PuloniaTaskSnapshot
{
    /// <summary>
    /// Portal plan ID.
    /// </summary>
    [JsonProperty("plan_id")]
    public string PlanId { get; }

    /// <summary>
    /// Entry plan content revision number.
    /// </summary>
    [JsonProperty("revision")]
    public long Revision { get; }

    /// <summary>
    /// Prepare completion time, in UTC.
    /// </summary>
    [JsonProperty("prepared_at")]
    public DateTimeOffset PreparedAt { get; }

    /// <summary>
    /// The account ID specified by the plan, fixed when preparing; empty when following the current account (the running account is determined at the beginning of the run and written to the running record).
    /// It does not mean that the game UID has been verified.
    /// </summary>
    [JsonProperty("account_id")]
    public string? AccountId { get; }

    /// <summary> Prepare fixed account information JSON when planning to specify an account; empty when following the current account. </summary>
    [JsonProperty("genshin_account_json")]
    public string? GenshinAccountJson { get; }

    /// <summary>
    /// Fixed read-only execution tree.
    /// </summary>
    [JsonProperty("root_task")]
    public PuloniaTaskPreparedTask RootTask { get; }

    /// <summary>
    /// The original JSON of the entry and reference plan, including revisions and account bindings.
    /// </summary>
    [JsonProperty("plan_json_by_id")]
    public IReadOnlyDictionary<string, string> PlanJsonById { get; }

    /// <summary>
    /// Preset JSON fixed for legacy snapshots; presets have been replaced by settings schemes and are always empty for new snapshots, reserved only for reading old history.
    /// </summary>
    [JsonProperty("preset_json_by_id")]
    public IReadOnlyDictionary<string, string> PresetJsonById { get; }

    /// <summary>
    /// JSON of the actual setup scheme used, including revisions; modifying the scheme does not affect pinned snapshots.
    /// </summary>
    [JsonProperty("profile_json_by_id")]
    public IReadOnlyDictionary<string, string> ProfileJsonById { get; }

    /// <summary>Do not write out when no scheme is used. Old snapshots are read in and then written out to maintain word-for-word consistency. </summary>
    public bool ShouldSerializeProfileJsonById() => ProfileJsonById.Count > 0;

    /// <summary>
    /// Copy the source record and create a read-only snapshot.
    /// </summary>
    /// <param name="plan">Entrance Plan Copy</param>
    /// <param name="account">The account information specified by the plan; when following the current account, it is empty</param>
    /// <param name="root"> Prepared root node </param>
    /// <param name="plans">The original JSON of the entry and reference plan</param>
    /// <param name="profiles">The setting scheme used this time JSON</param>
    internal PuloniaTaskSnapshot(PuloniaTaskPlan plan, PuloniaGenshinAccountProfile? account, PuloniaTaskPreparedTask root,
        Dictionary<string, string> plans, Dictionary<string, string> profiles)
    {
        PlanId = plan.Id;
        Revision = plan.Revision;
        PreparedAt = DateTimeOffset.UtcNow;
        AccountId = account?.Id;
        // Fixed account data in a stand-alone immutable JSON, without exposing model objects that can be edited.
        GenshinAccountJson = account is null ? null : PuloniaTaskJson.Write(account);
        RootTask = root;
        PlanJsonById = new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(plans));
        PresetJsonById = new ReadOnlyDictionary<string, string>(new Dictionary<string, string>());
        ProfileJsonById = new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(profiles));
    }

    /// <summary>
    /// Restore immutable objects from a persistent running snapshot; old snapshots are considered empty if they have no schema field.
    /// </summary>
    [JsonConstructor]
    internal PuloniaTaskSnapshot(string planId, long revision, DateTimeOffset preparedAt, string? accountId,
        PuloniaTaskPreparedTask rootTask, IDictionary<string, string> planJsonById,
        IDictionary<string, string>? presetJsonById, string? genshinAccountJson = null,
        IDictionary<string, string>? profileJsonById = null)
    {
        PlanId = planId;
        Revision = revision;
        PreparedAt = preparedAt;
        AccountId = accountId;
        GenshinAccountJson = genshinAccountJson;
        RootTask = rootTask;
        PlanJsonById = new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(planJsonById));
        PresetJsonById = new ReadOnlyDictionary<string, string>(presetJsonById is null
            ? new Dictionary<string, string>()
            : new Dictionary<string, string>(presetJsonById));
        ProfileJsonById = new ReadOnlyDictionary<string, string>(profileJsonById is null
            ? new Dictionary<string, string>()
            : new Dictionary<string, string>(profileJsonById));
    }

    /// <summary>
    /// Output running snapshots for persistence and continuation.
    /// </summary>
    public string ToJson() => PuloniaTaskJson.Write(this);
}
