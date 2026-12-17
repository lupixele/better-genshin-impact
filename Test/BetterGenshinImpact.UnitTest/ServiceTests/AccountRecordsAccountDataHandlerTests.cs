using System.Globalization;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.Service.AccountRecords;
using BetterGenshinImpact.Service.AccountRecords.Model;

namespace BetterGenshinImpact.UnitTest.ServiceTests;

/// <summary>
/// Kogaya accesses the Pulonia account directory: Use real inventory storage and account service verification in the temporary directory. The data directory is renamed when the UID is modified.
/// If the new UID already has a record or the UID is cleared, it will be rejected. When the account is deleted, the Kogaya record will also be deleted. Share the access control with other manual operation tests and execute them serially.
/// </summary>
[Collection("AccountRecordsManualOperations")]
public sealed class AccountRecordsAccountDataHandlerTests : IDisposable
{
    /// <summary>Independent data root for each test. </summary>
    private readonly string _root = Path.Combine(Path.GetTempPath(), "BetterGI.AccountRecordsHandlerTests", Guid.NewGuid().ToString("N"));

    /// <summary>Komakariya Inventory Storage. </summary>
    private readonly InventoryStore _store;

    /// <summary>Pulonia Storage, save account directory. </summary>
    private readonly PuloniaTaskStore _puloniaStore;

    /// <summary>Accessed Komagaya’s account service. </summary>
    private readonly PuloniaAccountService _accounts;

    /// <summary>The tested Komaugaya extension point implementation. </summary>
    private readonly AccountRecordsAccountDataHandler _handler;

    /// <summary>Establish test dictionaries, inventory storage and account services without relying on resource packages or user directories. </summary>
    public AccountRecordsAccountDataHandlerTests()
    {
        Directory.CreateDirectory(_root);
        var csv = Path.Combine(_root, "items.csv");
        File.WriteAllText(csv, "item_name,material_type\n摩拉,货币\n");
        _store = new InventoryStore(new InventoryCatalog(csv), Path.Combine(_root, "records"));
        _handler = new AccountRecordsAccountDataHandler(_store);
        _puloniaStore = new PuloniaTaskStore(Path.Combine(_root, "pulonia"));
        _accounts = new PuloniaAccountService(_puloniaStore, new PuloniaInstanceKeyProvider(PuloniaInstanceKey.Primary), [_handler]);
    }

    /// <summary>After modifying the UID, the Koga House record will be renamed. Press the new UID to read out the original inventory; if the new UID already has a record, it will be rejected and the directory will remain unchanged. </summary>
    [Fact]
    public async Task UidChangeRenamesRecordsAndRejectsExistingTarget()
    {
        var settings = await AddAccountsAsync(("乙", "100000002"), ("丙", "100000003"));
        await ReportAsync("100000002", 8);
        await ReportAsync("100000003", 9);

        // 1. B is changed to an unrecorded UID: the directory is renamed and the inventory is retained.
        settings.Accounts[1].Uid = "100000004";
        settings = (await _accounts.SaveAccountsAsync(settings, new Dictionary<string, (string, string)>())).Settings;
        Assert.False(await _store.HasUidDataAsync("100000002"));
        Assert.Equal(8, (await _store.LoadAsync("100000004")).Inventory.Items["摩拉"][0].Quantity);

        // 2. In the same save, C is changed to a new UID, and B is changed to C's original UID: the UID still has a record of Komagaya, so it is rejected (chain name change is not processed), and the directory and data remain unchanged.
        settings.Accounts[2].Uid = "100000005";
        settings.Accounts[1].Uid = "100000003";
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _accounts.SaveAccountsAsync(settings, new Dictionary<string, (string, string)>()));
        Assert.Contains("已有狛荷屋记录", error.Message);
        var saved = await _accounts.LoadAccountsAsync();
        Assert.Equal(["100000004", "100000003"], saved.Accounts.Skip(1).Select(account => account.Uid));
        Assert.Equal(8, (await _store.LoadAsync("100000004")).Inventory.Items["摩拉"][0].Quantity);
        Assert.Equal(9, (await _store.LoadAsync("100000003")).Inventory.Items["摩拉"][0].Quantity);
    }

    /// <summary>Accounts with Kogaya records cannot clear UID; it is allowed when there is no record. </summary>
    [Fact]
    public async Task ClearingUidIsRejectedOnlyWithRecords()
    {
        await ReportAsync("100000002", 8);
        Assert.Contains("不能清空 UID", await _handler.CheckUidChangeAsync("100000002", null));
        Assert.Null(await _handler.CheckUidChangeAsync("100000006", null));
        Assert.Null(await _handler.CheckUidChangeAsync("100000002", "100000007"));
    }

    /// <summary>After deleting an account, its Komagaya records will also be deleted, and the records of other accounts will be retained. </summary>
    [Fact]
    public async Task RemovingAccountDeletesItsRecords()
    {
        var settings = await AddAccountsAsync(("乙", "100000002"), ("丙", "100000003"));
        await ReportAsync("100000002", 8);
        await ReportAsync("100000003", 9);

        settings.Accounts.RemoveAt(1);
        var result = await _accounts.SaveAccountsAsync(settings, new Dictionary<string, (string, string)>());

        Assert.Null(result.DataWarning);
        Assert.False(await _store.HasUidDataAsync("100000002"));
        Assert.True(await _store.HasUidDataAsync("100000003"));
        Assert.Equal(["100000003"], await _store.ListUidsAsync());
    }

    /// <summary>Add the account with UID at the end of the account directory and save it. </summary>
    private async Task<PuloniaGenshinAccountSettings> AddAccountsAsync(params (string Name, string Uid)[] accounts)
    {
        var settings = await _accounts.LoadAccountsAsync();
        foreach (var (name, uid) in accounts)
            settings.Accounts.Add(new PuloniaGenshinAccountProfile { Name = name, Uid = uid });
        return (await _accounts.SaveAccountsAsync(settings, new Dictionary<string, (string, string)>())).Settings;
    }

    /// <summary>Report a mora inventory for UID and establish its Komahara data directory. </summary>
    private Task ReportAsync(string uid, long quantity) => _store.ReportAsync(uid,
        new AccountRecordSource { Reference = "scan", DisplayName = "scan" },
        [new InventoryReport { Name = "摩拉", Quantity = quantity, RecordedAt = DateTimeOffset.UtcNow.AddHours(-1).ToString("O", CultureInfo.InvariantCulture) }]);

    /// <summary>Release the directory where this test is stored and clean it up. </summary>
    public void Dispose()
    {
        _puloniaStore.Dispose();
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }
}
