using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Pulonia.Services;

namespace BetterGenshinImpact.Service.AccountRecords;

/// <summary>
/// Kogaya is connected to the Pulonia account directory: when the account UID is modified <c>User/AccountRecords/&lt;uid&gt;</c>, the name is changed accordingly. When the account is deleted, the Kogaya record is also deleted.
/// Kogaya relies on Pulonia's extension point interface, and Pulonia does not rely on Kogaya.
/// </summary>
/// <remarks>
/// 改名与删除经 <see cref="AccountRecordsInteractionGate"/> 与页面人工操作串行；账户页保存不在门禁内调用，不会重入死锁。
/// </remarks>
public sealed class AccountRecordsAccountDataHandler : IPuloniaAccountDataHandler
{
    /// <summary>Komakariya inventory storage provides checking, renaming and deletion of data directories. </summary>
    private readonly InventoryStore _store;

    /// <summary>Inject inventory storage shared with Komakariya page. </summary>
    /// <param name="store">Komakariya Inventory Storage</param>
    public AccountRecordsAccountDataHandler(InventoryStore store) => _store = store;

    /// <inheritdoc />
    public string DataName => "Komagaya Records";

    /// <inheritdoc />
    /// <remarks>
    /// When the new UID already has data, it will be rejected (including two accounts exchanging UIDs), and the two records will not be merged; when the UID is cleared, the old data has nowhere to put, and it will also be rejected.
    /// Manual modification is locked while the task is running, and data that needs to be renamed is also rejected.
    /// </remarks>
    public async Task<string?> CheckUidChangeAsync(string oldUid, string? newUid, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        // 1. The new UID already has a record of Kogaya: changing the name will conflict with it.
        if (newUid is not null && await _store.HasUidDataAsync(newUid))
            return $"UID {newUid} already has a record of Koga House and cannot be changed to this UID.";
        // 2. When the old UID has no data, the modification will not affect Komaharaya
        if (!await _store.HasUidDataAsync(oldUid))
            return null;
        if (newUid is null)
            return "This account has a record of Koga House. The UID cannot be cleared and can be changed to another UID.";
        // 3. The new UID cannot be used as the data directory of Kogaya (the first bit is 0), and the record cannot be renamed accordingly.
        if (!InventoryStore.IsValidUid(newUid))
            return $"The first digit of UID {newUid} is 0. Komaharaya does not support this UID. The account’s Komaharaya record cannot be renamed accordingly.";
        // 4. You cannot manually modify the data of Koga House during the task running.
        return AccountRecordsInteractionGate.Instance.IsLocked ? AccountRecordsInteractionGate.LockedMessage : null;
    }

    /// <inheritdoc />
    public async Task OnUidChangedAsync(string oldUid, string newUid, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!await _store.HasUidDataAsync(oldUid))
            return;
        await AccountRecordsInteractionGate.Instance.ExecuteManualAsync(() => _store.RenameUidAsync(oldUid, newUid));
    }

    /// <inheritdoc />
    public async Task OnAccountRemovedAsync(string uid, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!await _store.HasUidDataAsync(uid))
            return;
        // Same as "Delete UID and all data": the entire data directory (inventory, events, snapshots) is deleted as well
        await AccountRecordsInteractionGate.Instance.ExecuteManualAsync(() => _store.ClearAsync(uid, true, true));
    }

    /// <inheritdoc />
    public async Task<bool> HasDataAsync(string uid, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return await _store.HasUidDataAsync(uid);
    }
}
