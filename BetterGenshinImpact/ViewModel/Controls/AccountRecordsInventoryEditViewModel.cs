using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using BetterGenshinImpact.Service.AccountRecords;
using BetterGenshinImpact.Service.AccountRecords.Model;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterGenshinImpact.ViewModel.Controls;

/// <summary>Quantity editing and supplementary dictionary maintenance, in-place renaming of legal names is not allowed. </summary>
public partial class AccountRecordsInventoryEditViewModel : ObservableObject
{
    /// <summary>Save the entry. </summary>
    private readonly InventoryStore _store;
    /// <summary>Built-in directory. </summary>
    private readonly InventoryCatalog _catalog;
    /// <summary>The superimposed directory. </summary>
    private readonly IReadOnlyDictionary<string, string> _definitions;
    /// <summary>The UID is fixed when editing starts, and the writing target cannot be changed by account switching. </summary>
    private readonly string _uid;
    /// <summary>Original line to be revised. </summary>
    private readonly AccountRecordsInventoryRow? _original;
    /// <summary>The user clearly reported the original reporting error and it is not selected by default. </summary>
    [ObservableProperty] private bool _markScanIncorrect;
    /// <summary>Feedback is allowed when only traceable verification records are available. </summary>
    public bool CanMarkScanIncorrect => _original?.LastScanAttemptId != null;
    /// <summary>Request the view to be closed after successful saving. </summary>
    public event Action? Saved;
    /// <summary>The name field can only be edited for new or unknown names. </summary>
    public bool CanEditName { get; }
    /// <summary>The existing built-in categories cannot be overwritten, and missing categories can be added. </summary>
    public bool CanEditCategory => !_catalog.Items.TryGetValue(Name.Trim(), out var category) || string.IsNullOrEmpty(category);
    /// <summary>The option to confirm the supplement only appears when the name is unknown. </summary>
    public bool NeedsDefinition => !_definitions.ContainsKey(Name.Trim());
    /// <summary>Standard name. </summary>
    [ObservableProperty] private string _name = "";
    /// <summary>Visible categories. </summary>
    [ObservableProperty] private string _category = "";
    /// <summary>The quantity entered by the user, verified before saving. </summary>
    [ObservableProperty] private string _quantityText = "";
    /// <summary>Explicitly authorize adding unknown names to individual user directories. </summary>
    [ObservableProperty] private bool _addToDictionary;
    /// <summary>Validation or storage error. </summary>
    [ObservableProperty] private string _message = "";

    /// <summary>Edit when there is already expiration information and is not controlled by the supplementary dictionary. </summary>
    public bool ShowExpirationEditor { get; }
    /// <summary>The expiration batches manually confirmed this time can be added or deleted; the quantity without expiry indicated will still be retained by the total number. </summary>
    public ObservableCollection<AccountRecordsExpirationEditRow> ExpirationRows { get; } = [];

    /// <summary>A new empty batch is added, requiring users to fill in the actual expiration time without guessing the time. </summary>
    [RelayCommand]
    private void AddExpiration()
    {
        if (ExpirationRows.Count >= 100) { Message = "The maximum number of expired batches is 100 items."; return; }
        ExpirationRows.Add(new AccountRecordsExpirationEditRow());
    }

    /// <summary>Remove batches that no longer exist in this confirmation. </summary>
    [RelayCommand]
    private void RemoveExpiration(AccountRecordsExpirationEditRow? row)
    {
        if (row != null) ExpirationRows.Remove(row);
    }

    /// <summary>Initialize edit data from the current row. </summary>
    public AccountRecordsInventoryEditViewModel(InventoryStore store, InventoryCatalog catalog, string uid,
        AccountRecordsInventoryRow? row, IReadOnlyDictionary<string, string> definitions)
    {
        _store = store; _catalog = catalog; _uid = uid; _original = row; _definitions = definitions;
        CanEditName = row == null || !definitions.ContainsKey(row.Name);
        Name = row?.Name ?? "";
        var quantity = row?.Quantity ?? (row?.Error?.Code == "ReadFailed" ? null : row?.Error?.Incoming.Quantity);
        QuantityText = quantity?.ToString(CultureInfo.InvariantCulture) ?? "";
        // Priority will be given to using the currently displayed estimated batches, and users are still required to check based on the actual situation of the game.
        var batches = row?.Expirations ?? row?.Recent.FirstOrDefault()?.Expirations ??
            (row?.Event?.State == "Pending" ? row.Event.Expirations : null);
        ShowExpirationEditor = batches != null;
        foreach (var batch in batches ?? [])
            ExpirationRows.Add(new AccountRecordsExpirationEditRow
            {
                QuantityText = batch.Quantity.ToString(CultureInfo.InvariantCulture),
                ExpiresAtText = batch.Time.ToLocalTime().ToString("O", CultureInfo.InvariantCulture)
            });
        RefreshCategory();
    }

    /// <summary> Synchronize read-only classification and supplementary options after name change. </summary>
    partial void OnNameChanged(string value)
    {
        RefreshCategory();
        OnPropertyChanged(nameof(CanEditCategory)); OnPropertyChanged(nameof(NeedsDefinition));
        AddToDictionary = false;
    }

    /// <summary>Priority is given to categories in the dictionary. </summary>
    private void RefreshCategory() => Category = _definitions.TryGetValue(Name.Trim(), out var category) ? category : "";

    /// <summary>Submit the current inventory after verification, and at the same time end the backlog items under the unknown name of this revision. </summary>
    [RelayCommand]
    private async Task Save()
    {
        Message = "";
        var name = Name.Trim();
        if (name.Length is 0 or > 128) { Message = "Item name cannot be empty and cannot exceed 128 characters."; return; }
        if (!long.TryParse(QuantityText, NumberStyles.None, CultureInfo.InvariantCulture, out var quantity) || quantity < 0)
        { Message = "The current actual inventory quantity must be a non-negative integer without separators and must not exceed 9223372036854775807."; return; }
        if (NeedsDefinition && (!AddToDictionary || string.IsNullOrWhiteSpace(Category)))
        { Message = "The item name is not included, and the classification has not been filled in or confirmed to be added to the supplementary dictionary."; return; }
        List<InventoryExpiration>? batches = ShowExpirationEditor ? [] : null;
        foreach (var row in ExpirationRows)
        {
            if (!long.TryParse(row.QuantityText, NumberStyles.None, CultureInfo.InvariantCulture, out var count) || count <= 0)
            { Message = "The quantity of each expired batch must be a positive integer."; return; }
            batches!.Add(new InventoryExpiration { Quantity = count, ExpiresAt = row.ExpiresAtText.Trim() });
        }
        // Reuse service layer validation before any dictionary writes to avoid partially saved classifications when expired input is invalid.
        var expirationError = InventoryStore.ValidateExpirations(batches, quantity);
        if (expirationError != null) { Message = expirationError; return; }
        try
        {
            await AccountRecordsInteractionGate.Instance.ExecuteManualAsync(async () =>
            {
                if (CanEditCategory && !string.IsNullOrWhiteSpace(Category)) await _store.DefineAsync(name, Category);
                await _store.SetLocalQuantityAsync(_uid, name, quantity,
                    MarkScanIncorrect && CanMarkScanIncorrect ? _original!.LastScanAttemptId : null,
                    _original != null && _original.Name != name ? _original.Name : null, batches);
            });
            Saved?.Invoke();
        }
        catch (Exception ex) { Message = AccountRecordsErrorMessages.Describe(ex); }
    }
}
