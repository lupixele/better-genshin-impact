using System.Threading;
using System.Threading.Tasks;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// Other modules that store account data by UID (such as Komahaya) access the extension point of the account directory. Implemented by these modules and registered in dependency injection,
/// The Pulonia account service is only called through this interface and does not rely on specific modules: when the account UID is modified, the data will be renamed, and when the account is deleted, it will be deleted.
/// </summary>
/// <remarks>
/// Calling sequence: Call <see cref="CheckUidChangeAsync"/> before saving the account directory, and do not save when any implementation returns a rejection reason;
/// Call <see cref="OnUidChangedAsync"/> and <see cref="OnAccountRemovedAsync"/> after the directory is successfully saved. Failure will only return as a warning and the directory will not be rolled back.
/// </remarks>
public interface IPuloniaAccountDataHandler
{
    /// <summary>The display name of the data, used for rejection reasons and warnings, such as "Komakariya Records". </summary>
    string DataName { get; }

    /// <summary>
    /// Check whether an account with an existing UID can change the UID to a new value or clear it. It is only called when the UID actually changes; it is not called when an account without UID fills in the UID.
    /// </summary>
    /// <param name="oldUid">Complete UID</param> before modification
    /// <param name="newUid">The modified complete UID; when clearing the UID, it is null</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>The reason for rejecting the modification; if it can be modified, it is null</returns>
    Task<string?> CheckUidChangeAsync(string oldUid, string? newUid, CancellationToken ct = default);

    /// <summary>
    /// After the account directory has been saved, change the data of the old UID to the name of the new UID; do nothing if the old UID has no data.
    /// </summary>
    /// <param name="oldUid">Complete UID</param> before modification
    /// <param name="newUid">Modified full UID</param>
    /// <param name="ct">Cancel token</param>
    Task OnUidChangedAsync(string oldUid, string newUid, CancellationToken ct = default);

    /// <summary>
    /// After the account directory has been saved and the account has been deleted, delete the data for the UID; do nothing if there is no data.
    /// </summary>
    /// <param name="uid">Full UID of deleted account</param>
    /// <param name="ct">Cancel token</param>
    Task OnAccountRemovedAsync(string uid, CancellationToken ct = default);

    /// <summary>
    /// Whether the UID has data; list the data that will be deleted before deleting the account.
    /// </summary>
    /// <param name="uid">Full UID</param>
    /// <param name="ct">Cancel token</param>
    Task<bool> HasDataAsync(string uid, CancellationToken ct = default);
}
