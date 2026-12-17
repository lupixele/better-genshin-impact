using System.Collections.Generic;
using BetterGenshinImpact.Pulonia.Models;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// The source levels of the top-level fields of valid parameters, arranged in order of effectiveness: later levels overwrite the previous top-level fields with the same name.
/// </summary>
public enum PuloniaParameterLayer
{
    /// <summary>Default parameters for capability description. </summary>
    Default,

    /// <summary> is written by shared settings by binding (see the setting source for detailed sources within top-level parameters). </summary>
    Settings,

    /// <summary>The task parameters of the node itself. </summary>
    Node,

    /// <summary>This run provides call coverage by node address. </summary>
    Call
}

/// <summary>
/// The source type of shared setting values.
/// </summary>
public enum PuloniaSettingSourceKind
{
    /// <summary>Set directory defaults. </summary>
    Default,

    /// <summary>The setting plan for a certain node. </summary>
    Profile,

    /// <summary>The shared settings of a node itself. </summary>
    Node
}

/// <summary>
/// Sets one level in the chain: the node and its loaded scheme. Node <see cref="PuloniaTask.ProfileId"/> is not empty and the solution is null, indicating that the solution is missing.
/// </summary>
/// <param name="Node"> Provides the node for the setup (node ​​in the edit tree or prepare tree). </param>
/// <param name="Location">Node location text: The running preparation is the node address, and the interface preview can be empty. </param>
/// <param name="Profile">The scheme that the node is attached to; it is null when it is not attached or is missing. </param>
public sealed record PuloniaSettingLevel(PuloniaTask Node, string Location, PuloniaSettingsProfile? Profile);

/// <summary>
/// The ultimate source of individual shared settings items.
/// </summary>
/// <param name="Kind">Source type. </param>
/// <param name="Level"> Provides the settings chain level for this value; default is null. </param>
public readonly record struct PuloniaSettingSource(PuloniaSettingSourceKind Kind, PuloniaSettingLevel? Level = null);

/// <summary>
/// All valid values ​​and sources of shared settings parsed out by a settings chain.
/// </summary>
public sealed class PuloniaSettingsResolution
{
    /// <summary>The valid value of each setting item in the directory is exclusive to the caller. </summary>
    public IReadOnlyDictionary<string, JToken> Values { get; }

    /// <summary>The source of each setting item. </summary>
    public IReadOnlyDictionary<string, PuloniaSettingSource> Sources { get; }

    /// <summary>The plan is down but the level of the plan is missing; an error should be reported when running the preparation, and the interface preview should prompt. </summary>
    public IReadOnlyList<PuloniaSettingLevel> MissingProfiles { get; }

    /// <summary> creates parsed results; created only by <see cref="PuloniaParameterResolver"/>. </summary>
    internal PuloniaSettingsResolution(IReadOnlyDictionary<string, JToken> values,
        IReadOnlyDictionary<string, PuloniaSettingSource> sources, IReadOnlyList<PuloniaSettingLevel> missingProfiles)
    {
        Values = values;
        Sources = sources;
        MissingProfiles = missingProfiles;
    }
}

/// <summary>
/// The result of a valid parameter parsing: parameter copy, top-level source, shared setting details, and conflicts that require error reporting for run preparation.
/// </summary>
public sealed class PuloniaParameterResolution
{
    /// <summary>
    /// The combined effective parameters are exclusive to the caller and can be modified or saved directly.
    /// </summary>
    public JObject Parameters { get; }

    /// <summary>
    /// The source level from which each top-level parameter was last assigned a value.
    /// </summary>
    public IReadOnlyDictionary<string, PuloniaParameterLayer> Sources { get; }

    /// <summary>
    /// The parsing result of the setting chain includes setting items that are not used by this ability.
    /// </summary>
    public PuloniaSettingsResolution Settings { get; }

    /// <summary>
    /// The setting item ID used for binding this ability.
    /// </summary>
    public IReadOnlyList<string> BoundSettingKeys { get; }

    /// <summary>
    /// In the task parameters, an attempt is made to directly write fields of top-level parameters that are overridden by shared settings; these fields are not involved in parsing, and an error should be reported in run preparation.
    /// </summary>
    public IReadOnlyList<string> ConflictingParameters { get; }

    /// <summary>
    /// In the call coverage, an attempt is made to directly write the fields of the top-level parameters covered by the shared settings; these fields are not involved in parsing, and the run preparation should report an error.
    /// </summary>
    public IReadOnlyList<string> ConflictingCallParameters { get; }

    /// <summary>
    /// Setting items in the leaf's own shared settings that are not used by this capability; run preparation should report an error.
    /// </summary>
    public IReadOnlyList<string> UnusedLeafSettings { get; }

    /// <summary>
    /// Build parsed results; created by <see cref="PuloniaParameterResolver"/> only.
    /// </summary>
    internal PuloniaParameterResolution(JObject parameters, IReadOnlyDictionary<string, PuloniaParameterLayer> sources,
        PuloniaSettingsResolution settings, IReadOnlyList<string> boundSettingKeys, IReadOnlyList<string> conflictingParameters,
        IReadOnlyList<string> conflictingCallParameters, IReadOnlyList<string> unusedLeafSettings)
    {
        Parameters = parameters;
        Sources = sources;
        Settings = settings;
        BoundSettingKeys = boundSettingKeys;
        ConflictingParameters = conflictingParameters;
        ConflictingCallParameters = conflictingCallParameters;
        UnusedLeafSettings = unusedLeafSettings;
    }
}
