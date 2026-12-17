using System.Collections.Generic;
using Newtonsoft.Json;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>Global account directory <c>User/Pulonia/accounts.json</c>, with at least one account. </summary>
public sealed class PuloniaGenshinAccountSettings
{
    /// <summary>
    /// Currently supported account directory format versions. Version 2 deletes the default accounts <c>default</c> and <c>multi_account_enabled</c>, and adds the server time zone to the account;
    /// The old format will not be converted during the development period and will be incompatible when reading; old files need to be deleted and rebuilt.
    /// </summary>
    public const int CurrentSchemaVersion = 2;
    /// <summary>The account directory format version is missing or different and reading is refused. </summary>
    [JsonProperty("schema_version", Required = Required.Always)]
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    /// <summary>Durable revision number used to refuse overwriting of old edited copies. </summary>
    public long Revision { get; set; }
    /// <summary>Account directory, the order of the list is the order of interface display; there is at least one account. </summary>
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<PuloniaGenshinAccountProfile> Accounts { get; set; } = [];

    /// <summary>
    /// Create the account directory for first use: only "My Account".
    /// </summary>
    /// <param name="serverTimeZone">My Account server time zone</param>
    /// <returns>New catalog with revision number 0</returns>
    public static PuloniaGenshinAccountSettings CreateInitial(PuloniaTaskServerTimeZone serverTimeZone)
        => new() { Accounts = [PuloniaGenshinAccountProfile.CreateMyAccount(serverTimeZone)] };
}
