using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.View.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using OpenCvSharp;

namespace BetterGenshinImpact.ViewModel.Pages;

/// <summary>
/// The operations on the account page that require this example game are: reading UID from the current game, importing or collecting account pictures, and testing switching.
/// Each operation first obtains the game task lease of this instance. During this period, other edits are prohibited and can be canceled.
/// </summary>
public partial class PuloniaAccountsPageViewModel
{
    /// <summary>holds ownership of inputs during game operation. </summary>
    private readonly PuloniaGameTaskCoordinator _coordinator;

    /// <summary>Account switching, UID reading and image collection. </summary>
    private readonly IPuloniaGenshinAccountSwitcher _switcher;

    /// <summary>The cancellation source for ongoing game operations; null if there are no operations. </summary>
    private CancellationTokenSource? _operation;

    /// <summary> Whether there is any game operation in progress, the interface will display "Cancel" accordingly. </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelOperationCommand))]
    private bool _isGameOperationRunning;

    /// <summary>
    /// Instructions for "Test Switching": Yuanyuanshen instances cannot be switched; accounts cannot be switched when there is no UID; otherwise, the instructions will explain what will be done.
    /// </summary>
    public string TestSwitchHint
    {
        get
        {
            if (IsCloudInstance)
                return "Yunshen instances cannot switch accounts.";
            if (SelectedAccount is not { } account)
                return "";
            if (string.IsNullOrEmpty(account.Saved?.Uid))
                return "The account does not have a UID and cannot test switching. Please fill in the UID first and save it.";
            return "Switch to this account in the game of this instance and verify the UID. After success, the current account of this instance will be changed to this account. Use the saved login information, please save it first after modifying it.";
        }
    }

    /// <summary>Whether it is possible to perform game operations on the selected account. </summary>
    private bool CanRunGameOperation() => CanEdit && SelectedAccount is not null;

    /// <summary>Can you test the switch: It is not a Yuanshen instance, and the selected account has been saved and the UID has been filled in. </summary>
    private bool CanTestSwitch() => CanRunGameOperation() && !IsCloudInstance && !string.IsNullOrEmpty(SelectedAccount?.Saved?.Uid);

    /// <summary>
    /// Read the UID from the current game and fill in the draft: only take a screenshot of the main interface to identify it, no keys are pressed; if it cannot be read, it will prompt the game to stop on the main interface.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanRunGameOperation))]
    private async Task ReadUidAsync()
    {
        if (SelectedAccount is not { } account)
            return;
        await RunGameOperationAsync("Reading in-game UID...", "Failed to read UID:", async (lease, ct) =>
        {
            if (await _switcher.TryReadUidAsync(lease.Runtime, ct) is not { } uid)
            {
                Message = "The UID was not read, please let the game stop on the main interface and try again.";
                return;
            }
            account.Uid = uid;
            Message = $"UID {uid} has been read, it will take effect after clicking 'Save'.";
        });
    }

    /// <summary>Import the account logo image in the 1080p login list, verify that it can be decoded and save it as a new PNG for the account, without overwriting the existing image. </summary>
    [RelayCommand(CanExecute = nameof(CanRunGameOperation))]
    private async Task ImportImageAsync()
    {
        if (SelectedAccount is not { } account || IsBusy)
            return;
        var picker = new OpenFileDialog { Filter = "Account picture|*.png;*.jpg;*.jpeg", Title = "Select account logo crop in 1080p login list" };
        if (picker.ShowDialog() != true)
            return;
        IsBusy = true;
        try
        {
            var bytes = await File.ReadAllBytesAsync(picker.FileName);
            using var image = Cv2.ImDecode(bytes, ImreadModes.Color);
            if (image.Empty() || image.Width > 1920 || image.Height > 1080)
                throw new InvalidOperationException("Please select a decodable 1080p account logo crop, or use Capture Current Account Image.");
            // Account-images\<账户ID>-<时间>.png is created every time it is imported, and the old images referenced by the existing running snapshot remain unchanged.
            account.ImagePath = await _store.CreateAccountImageAsync(account.Id, image.ImEncode(".png"));
            Message = "The image has been imported and will take effect after clicking 'Save'.";
        }
        catch (Exception ex) { Message = "Picture not imported:" + ex.Message; }
        finally { IsBusy = false; }
    }

    /// <summary>Confirm before collecting and you will enter the login interface; identify the current UID and create a new account picture for the selected account, and enter the lease during the shared game task. </summary>
    [RelayCommand(CanExecute = nameof(CanRunGameOperation))]
    private async Task CaptureImageAsync()
    {
        if (SelectedAccount is not { } account)
            return;
        if (await ThemedMessageBox.ShowAsync("The UID will be identified from the currently logged-in account, exit to the login interface to collect the account ID, and then return to the game. Please confirm that you are currently logged in with the account you want to save.",
                "Collect account pictures", MessageBoxButton.YesNo, ThemedMessageBox.MessageBoxIcon.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        await RunGameOperationAsync("Collecting account pictures...", "Collection is not completed:", async (lease, ct) =>
        {
            var result = await _switcher.CaptureCurrentAccountAsync(lease.Runtime, account.Id, ct);
            account.Uid = result.Uid;
            account.ImagePath = result.ImagePath;
            Message = "The collection is completed and you have returned to the game. It will take effect after clicking 'Save'.";
        });
    }

    /// <summary>
    /// Test switching: Obtain the game lease in this instance, switch to the selected account according to the saved login information and verify the UID; after success, change the current account of this instance to this account.
    /// If the switch fails after the start (including cancellation), the current account of this instance will be changed to "Undetermined". Cloud Genshin Impact instances and accounts without UID are not available.
    /// </summary>
    /// <remarks>
    /// During the switch, the target account's occupation is also obtained (overall design 4.5), and the account will not be switched while any instance is running;
    /// When the current account of another online instance is the target account (4.6), the confirmation box indicates that switching will push it offline.
    /// </remarks>
    [RelayCommand(CanExecute = nameof(CanTestSwitch))]
    private async Task TestSwitchAsync()
    {
        if (SelectedAccount is not { Saved: { Uid: { Length: > 0 } } saved } account || IsCloudInstance)
            return;
        // 1. Switch according to the saved data. If the draft is modified, save it first to avoid testing data other than what is seen on the interface.
        if (account.IsDirty)
        {
            Message = "This account has unsaved modifications, please save them first and then test the switch.";
            return;
        }
        // 2. Check before switching: When other online instances are using this account, switching will push it offline. Please explain this in the confirmation box.
        IReadOnlyList<string> displaced;
        try { displaced = await _accounts.ListOtherOnlineInstancesUsingAccountAsync(saved.Id); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { displaced = []; System.Diagnostics.Debug.WriteLine(ex); }
        var displacedText = displaced.Count == 0
            ? ""
            : $"The current account of \n\n{string.Join('、', displaced.Select(PuloniaInstanceKey.Describe))} is “{saved.Name}” and is online. Switching will push it offline.";
        if (await ThemedMessageBox.ShowAsync($"In this instance of the game, you will switch to the account '{saved.Name}' (UID {saved.Uid}) and verify the UID. The currently logged in account will be logged out. {displacedText}\n\nAre you sure to continue?",
                "Test switching", MessageBoxButton.YesNo, ThemedMessageBox.MessageBoxIcon.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        // 3. Obtain the occupancy of the target account: Do not switch when the account is running on any instance to avoid using the same account in two places at the same time.
        IDisposable? occupancy;
        PuloniaLockOwner? occupant;
        try { occupancy = _accounts.TryAcquireAccountOccupancy(saved.Id, null, out occupant); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PuloniaTaskValidationException)
        {
            Message = $"Unable to obtain the occupation of account '{saved.Name}', not switched: {ex.Message}";
            return;
        }
        if (occupancy is null)
        {
                Message = $"Account '{saved.Name}' is running in {(occupant is null ? "another instance" : PuloniaAccountService.DescribeOccupant(occupant))}, not switched.";
            return;
        }
        using var heldOccupancy = occupancy;
        // 4. Switch and verify; when you have left the main interface to log out or failed to log in, the account logged in in the game is no longer determined.
        await RunGameOperationAsync($"Switching to '{saved.Name}'…", "Test switch failed:", async (lease, ct) =>
        {
            var switchStarted = false;
            string uid;
            try
            {
                uid = await _switcher.PrepareAsync(lease.Runtime, saved, () => switchStarted = true, ct);
            }
            catch (Exception ex) when (switchStarted)
            {
                var undetermined = await TrySetCurrentAccountAsync(null);
                Message = (ex is OperationCanceledException ? "Test switch canceled." : "Test switch failed:" + ex.Message)
                          + (undetermined
                              ? "The switch has started. The current account in this instance has been changed to 'Undetermined'. Please confirm the account logged in in the game and select again at the top."
                              : "The switch has started, but the current account of this instance cannot be changed to 'Undetermined'. Please confirm the account logged in in the game and select again at the top.");
                return;
            }
            // 5. After the verification is successful, the current account of this instance will be this account.
            Message = await TrySetCurrentAccountAsync(saved.Id)
                ? $"It has been switched to '{saved.Name}' and UID {uid} passed the verification; the current account of this instance has been changed to '{saved.Name}'."
                : $"It has been switched to '{saved.Name}', UID {uid} passed the verification, but the current account of this instance cannot be modified. Please select it manually at the top.";
        });
    }

    /// <summary>
    /// Try your best to modify the current account of this instance; use an independent time limit, and still write "Undetermined" when the switch is cancelled.
    /// </summary>
    /// <param name="accountId">New current account; empty means "undetermined" </param>
    /// <returns>Whether the modification is successful</returns>
    private async Task<bool> TrySetCurrentAccountAsync(string? accountId)
    {
        using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            await _accounts.SetCurrentAccountAsync(_accounts.CurrentInstanceKey, accountId, cleanup.Token);
            SetCurrentAccountIdSilently(accountId);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }

    /// <summary>Cancel the game operation in progress. </summary>
    [RelayCommand(CanExecute = nameof(IsGameOperationRunning))]
    private void CancelOperation() => _operation?.Cancel();

    /// <summary>
    /// Execute the operation after obtaining the game task lease of this instance; during the period, the page is busy and can be canceled. If it fails, the reason will be written in the status bar.
    /// </summary>
    /// <param name="progress">Instructions in Progress</param>
    /// <param name="failurePrefix">Failure description prefix </param>
    /// <param name="operation">Operations performed when holding a lease</param>
    private async Task RunGameOperationAsync(string progress, string failurePrefix,
        Func<PuloniaGameTaskLease, CancellationToken, Task> operation)
    {
        if (IsBusy)
            return;
        using var cancellation = new CancellationTokenSource();
        _operation = cancellation;
        IsBusy = true;
        IsGameOperationRunning = true;
        Message = progress;
        try
        {
            using var lease = await _coordinator.AcquireAsync(cancellation.Token);
            await operation(lease, cancellation.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            Message = "The operation has been cancelled.";
        }
        catch (Exception ex)
        {
            Message = failurePrefix + ex.Message;
        }
        finally
        {
            _operation = null;
            IsGameOperationRunning = false;
            IsBusy = false;
        }
    }

    /// <summary>Notifies the game operation command to recalculate the executable status. </summary>
    private void NotifyGameCommands()
    {
        ReadUidCommand.NotifyCanExecuteChanged();
        ImportImageCommand.NotifyCanExecuteChanged();
        CaptureImageCommand.NotifyCanExecuteChanged();
        TestSwitchCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(TestSwitchHint));
    }
}
