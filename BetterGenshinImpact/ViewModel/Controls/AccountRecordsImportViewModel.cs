using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using BetterGenshinImpact.Service.AccountRecords;
using Microsoft.Win32;
using Newtonsoft.Json.Linq;
using System.Windows;
using BetterGenshinImpact.View.Windows;

namespace BetterGenshinImpact.ViewModel.Controls;

/// <summary>
/// Unified import portal: select the file, confirm the target account and dictionary supplement, and then partially merge the inventory.
/// When the target UID is not in the Pulonia account directory, the page will ask and create an account first. If canceled, it will not be imported.
/// </summary>
public partial class AccountRecordsImportViewModel : ObservableObject
{
    /// <summary>No exception Request to close the window after the import is completed. </summary>
    public event Action? CloseRequested;
    /// <summary>The number of entries accepted for this import. </summary>
    [ObservableProperty] private int _acceptedCount;
    /// <summary>The number of abnormal entries imported this time. </summary>
    [ObservableProperty] private int _rejectedCount;
    /// <summary>The number of duplicate entries that were ignored. </summary>
    [ObservableProperty] private int _duplicateCount;
    /// <summary>An existing unhandled exception in the duplicate. </summary>
    [ObservableProperty] private int _duplicateErrorCount;
    /// <summary>A summary provided to the main page after closing without exception. </summary>
    public string? CompletionSummary { get; private set; }
    /// <summary>Display processing prompts only when the import result contains exceptions. </summary>
    [ObservableProperty] private bool _hasImportErrors;
    /// <summary>Inventory persistence entrance. </summary>
    private readonly InventoryStore _store;
    /// <summary>Confirm that the target UID is in the account directory, and ask and create a new account if it is not there; return false to indicate that the user cancels the import. </summary>
    private readonly Func<string, Task<bool>> _ensureAccountAsync;
    /// <summary>Preview the passed file snapshot to avoid that the file has been replaced during import. </summary>
    private JObject? _package;
    /// <summary>Add dictionary preview lines in the file. </summary>
    public ObservableCollection<string> Definitions { get; } = [];
    /// <summary>User-editable target UID; defaults to the UID in the file. </summary>
    [ObservableProperty] private string _targetUid = "";
    /// <summary>Summary of the current file. </summary>
    [ObservableProperty] private string _summary = "Please select the AccountRecords JSON file. Current inventory for a single account is currently supported.";
    /// <summary>Import feedback or read error. </summary>
    [ObservableProperty] private string _message = "";
    /// <summary>Whether it is allowed to supplement local dictionary vacancies with categories in the file. </summary>
    [ObservableProperty] private bool _includeDefinitions;
    /// <summary>Lock the interface during the import process to prevent changes to the target account and files. </summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanInteract))] private bool _isBusy;
    /// <summary>The file has been read, allowing the user to confirm the import. </summary>
    [ObservableProperty] private bool _hasPackage;
    /// <summary>Input is disabled while the operation is in progress. </summary>
    public bool CanInteract => !IsBusy;
    /// <summary>The account that finally entered the import and write stage; its saved content also needs to be refreshed when some batches fail. </summary>
    public string? ImportedUid { get; private set; }

    /// <summary>The same inventory service is provided by the page, as well as a method to confirm the target account before importing. </summary>
    /// <param name="store">Inventory Service</param>
    /// <param name="ensureAccountAsync">Confirm that the target UID is in the account directory, and ask and create a new account if it is not there; return false to cancel the import</param>
    public AccountRecordsImportViewModel(InventoryStore store, Func<string, Task<bool>> ensureAccountAsync)
    {
        _store = store;
        _ensureAccountAsync = ensureAccountAsync;
    }

    /// <summary>Read and preview, clear old packages on failure to avoid misleading imports. </summary>
    [RelayCommand]
    private async Task ChooseFile()
    {
        var dialog = new OpenFileDialog { Filter = "Kogaya Inventory JSON|*.json", Title = "Select Komagaya inventory file", CheckFileExists = true };
        if (dialog.ShowDialog() != true) return;
        IsBusy = true;
        _package = null;
        HasPackage = false;
        IncludeDefinitions = false;
        Definitions.Clear();
        Message = "";
        HasImportErrors = false;
        CompletionSummary = null;
        try
        {
            _package = await InventoryStore.ReadExchangeAsync(dialog.FileName);
            var account = ((JObject)_package["accounts"]!).Properties().Single();
            TargetUid = account.Name;
            var count = ((JObject)account.Value["inventory"]!).Count;
            foreach (var item in ((JObject)_package["itemDefinitions"]!).Properties())
                Definitions.Add($"{item.Name}：{item.Value["category"]}");
            Summary = $"{Path.GetFileName(dialog.FileName)}\nDocument UID: {account.Name} · Inventory {count} items · Dictionary supplement {Definitions.Count} items";
            if (account.Value["deltas"] is JArray { Count: > 0 } deltas) Summary += $"\n contains {deltas.Count} development test increments, which need to be confirmed before importing.";
            if (_package["note"]?.Type == JTokenType.String) Summary += "\n" + (string?)_package["note"];
            HasPackage = true;
        }
        catch (Exception ex) { Summary = "File not loaded."; Message = AccountRecordsErrorMessages.Describe(ex); }
        finally { IsBusy = false; }
    }

    /// <summary>Import after user confirmation, and keep errors for inventory red light processing. </summary>
    [RelayCommand]
    private async Task Import()
    {
        if (_package == null || IsBusy) return;
        var closeAfterImport = false;
        HasImportErrors = false;
        CompletionSummary = null;
        Message = "";
        IsBusy = true;
        try
        {
            var hasDeltas = ((JObject)_package["accounts"]!).Properties().Any(account => account.Value["deltas"] is JArray { Count: > 0 });
            if (hasDeltas && await ThemedMessageBox.ShowAsync("This file contains inventory incremental test data, which is only for development, debugging and error verification, and does not mean it is officially open. Do you want to continue importing?",
                "Development test operations", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            var uid = TargetUid.Trim();
            if (!InventoryStore.IsValidUid(uid)) throw new ArgumentException("The target UID must be a non-zero first 9-10 digit number.");
            // Kogaya only displays the UID in the account directory: if the target is not in the directory, first confirm and create the account (outside manual operation of the access control), and cancel it without importing.
            try
            {
                if (!await _ensureAccountAsync(uid))
                {
                    Message = "The import has been canceled and no account has been created.";
                    return;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Message = $"Failed to create account, no import: {AccountRecordsErrorMessages.Describe(ex)}";
                return;
            }
            // The import is saved in batches, and exceptions do not mean that there is no writing; the target of this actual operation must be refreshed after closing.
            ImportedUid = uid;
            var result = await AccountRecordsInteractionGate.Instance.ExecuteManualAsync(() => _store.ImportInventoryAsync(_package, uid, IncludeDefinitions, hasDeltas));
            AcceptedCount = result.Accepted.Count;
            RejectedCount = result.Rejected.Count;
            DuplicateCount = result.DuplicateCount;
            DuplicateErrorCount = result.DuplicateErrorCount;
            HasImportErrors = RejectedCount > 0 || DuplicateErrorCount > 0;
            CompletionSummary = $"Accept {AcceptedCount} items, ignore duplicate {DuplicateCount} items (there are already {DuplicateErrorCount} items with exceptions), add {RejectedCount} items with exceptions, and classify {result.Warnings.Count} items.";
            if (result.Warnings.Count > 0)
                Message = $"Classification reminder {result.Warnings.Count} items: Local classification has been reserved, and the quantity is processed independently. After closing the window, you can view the details of the orange light in the inventory. \n{CompletionSummary}";
            closeAfterImport = !HasImportErrors && result.Warnings.Count == 0;
            HasPackage = false;
            _package = null;
        }
        catch (Exception ex) { Message = $"The import is not completed: {AccountRecordsErrorMessages.Describe(ex)}\nThe batches that have been successfully saved will be retained."; }
        finally { IsBusy = false; }
        if (closeAfterImport) CloseRequested?.Invoke();
    }
}
