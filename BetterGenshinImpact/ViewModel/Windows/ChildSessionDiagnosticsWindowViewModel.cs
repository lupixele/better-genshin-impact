using System;
using System.Collections.ObjectModel;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using BetterGenshinImpact.Service.ChildSession;
using BetterGenshinImpact.View.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wpf.Ui.Controls;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxResult = System.Windows.MessageBoxResult;

namespace BetterGenshinImpact.ViewModel.Windows;

/// <summary>
/// View model of the desktop clone Diagnosis and Repair window.
///
/// The panel is only responsible for display and triggering: check at <see cref="ChildSessionEnvironmentCheck"/>,
/// Fixed in <see cref="ChildSessionEnvironmentFixer"/>, where the registry is not touched directly.
/// </summary>
public partial class ChildSessionDiagnosticsWindowViewModel : ObservableObject
{
    /// <summary>Waiting for termsrv.dll to verify the upper limit of the conclusion. Sfc single file verification usually takes 1~3 seconds. </summary>
    private static readonly TimeSpan TermsrvWaitTimeout = TimeSpan.FromSeconds(20);

    /// <summary> Whether an exception was thrown last time. Don't treat an empty list as "everything is fine" when it fails. </summary>
    private bool _checkFailed;

    /// <summary>Whether you have arranged to "wait for the background verification to complete and then refresh again" to avoid repeated waiting. </summary>
    private bool _refreshAfterVerificationPending;

    /// <summary>
    /// Check if the confirmation box is open.
    ///
    /// The modal dialog box only blocks the input, and the message is still pumped: the background refresh will clear and rebuild the list during this period.
    /// After the user clicks "Yes", what he modifies is an old item that is no longer in the list. Make a gate here and let the brushing wait.
    /// </summary>
    private bool _confirmDialogOpen;

    /// <summary>
    /// The re-brushing is blocked by the timeout gate of the confirmation box. You need to wait for the box to be closed before re-brushing.
    ///
    /// There is only one situation where you have to make up for it: the rest of the time you have to make up for it or you are still in the queue (you will leave as soon as the box is closed),
    /// Or it has been finished a long time ago - unconditional re-flash will make the results area flash and collapse all the rows expanded by the user.
    /// </summary>
    private bool _refreshAbandonedByDialog;

    [ObservableProperty]
    private string _statusText = "Detecting…";

    [ObservableProperty]
    private bool _isBusy;

    /// <summary>
    /// Conclusion of the latest restoration.
    ///
    /// Occupy a separate line, discord <see cref="StatusText"/> Grab: Will recheck immediately after repair,
    /// The status bar immediately changes to "Check completed:...", and the reason for the repair failure is no longer visible.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLastFixResult))]
    private string _lastFixResult = string.Empty;

    /// <summary>Is there any demonstrable repair conclusion? </summary>
    public bool HasLastFixResult => !string.IsNullOrWhiteSpace(LastFixResult);

    /// <summary>
    /// Is it still being tested? No conclusion is displayed during the detection: the verification of termsrv.dll is run in the background.
    /// If you first render according to the old conclusion, a "File Inconsistency" message will appear, and then it will be removed after the verification is completed, which looks like a false alarm.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowResults))]
    private bool _isChecking = true;

    /// <summary>The conclusion area will be displayed only after the detection is completed. </summary>
    public bool ShowResults => !IsChecking;

    /// <summary>Check items that need to be processed (will block or significantly affect startup). </summary>
    public ObservableCollection<ChildSessionDiagnosticItem> Warnings { get; } = [];

    /// <summary>Check items recommended for processing (does not affect startup, but will invalidate the repair or affect use). </summary>
    public ObservableCollection<ChildSessionDiagnosticItem> Notices { get; } = [];

    /// <summary>There are currently no triggered inspection items, and the actual values ​​are attached to facilitate the distinction between "no problem" and "no inspection". </summary>
    public ObservableCollection<ChildSessionDiagnosticItem> NormalItems { get; } = [];

    /// <summary> Whether there are any items that need to be processed. </summary>
    public bool HasWarnings => Warnings.Count > 0;

    /// <summary>Are there any items that are recommended for processing? </summary>
    public bool HasNotices => Notices.Count > 0;

    /// <summary> Whether there are any untriggered items. </summary>
    public bool HasNormalItems => NormalItems.Count > 0;

    /// <summary>Is everything normal (the test has ended and was successful, and there are no items that need to be processed or recommended to be processed). </summary>
    public bool IsAllGood => !IsChecking && !_checkFailed && Warnings.Count == 0 && Notices.Count == 0;

    partial void OnIsCheckingChanged(bool value)
    {
        OnPropertyChanged(nameof(IsAllGood));
    }

    /// <summary>
    /// Constructor: Run a check first when opening.
    /// </summary>
    public ChildSessionDiagnosticsWindowViewModel()
    {
        // Open the window and take the cache path: the conclusions within five minutes are directly reused, without having to run sfc again every time you open the panel.
        _ = RecheckCoreAsync(forceVerify: false);
    }

    /// <summary>
    /// "Recheck" button: The user actively requests recheck, and the cache will be invalidated.
    ///
    /// In particular, the integrity conclusion of termsrv.dll will be cached for 5 minutes - if the user repairs the file elsewhere,
    /// If you don't clear the cache, if you click it again, the old warning will still be there, and there will also be a "Repair" button that cannot be repaired if you click it.
    /// </summary>
    [RelayCommand]
    private Task RecheckAsync() => RecheckCoreAsync(forceVerify: true);

    /// <summary>
    /// Check the environment again. After all tests have concluded, the results are handed over to the interface.
    /// </summary>
    /// <param name="forceVerify">
    /// true means that the user actively clicks "Recheck": first clear the cache and force recheck termsrv.dll.
    /// false is used for internal refresh (after repair, after background verification is completed): at those times the cache has just been written by the verification itself,
    /// Clearing it again will only make one more trip to sfc.
    /// </param>
    private async Task RecheckCoreAsync(bool forceVerify)
    {
        if (IsBusy)
        {
            return;
        }

        // This recheck itself is a refresh: consume the intention of "waiting for the box to be closed before replenishing it", so as not to keep it hanging there.
        _refreshAbandonedByDialog = false;

        if (forceVerify)
        {
            ChildSessionEnvironmentCheck.InvalidateScanCache();
        }

        IsBusy = true;
        IsChecking = true;
        _checkFailed = false;
        StatusText = "Detecting…";

        try
        {
            // The check itself is a registry reading + scanning task, which is placed in the thread pool to avoid the panel from getting stuck.
            var issues = await Task.Run(() => ChildSessionEnvironmentCheck.CollectAll());

            // termsrv.dll can only be verified by sfc, and it takes a few seconds to reach a conclusion. Here wait for it to finish running before rendering:
            // Otherwise, a message "Inconsistent with the system component library" will be highlighted according to the last conclusion, and then removed when the new conclusion comes back.
            // What the user sees is an inexplicable false alarm. If you can't wait (timeout or privileges are not raised), click "Unverified" to render.
            // It is up to the check item itself to decide whether to draw a conclusion, rather than making up the number using old values.
            if (ChildSessionEnvironmentCheck.IsElevated())
            {
                if (!ChildSessionEnvironmentCheck.GetTermsrvState().Verified)
                {
                    var deadline = DateTime.UtcNow + TermsrvWaitTimeout;
                    var noticeShown = false;

                    while (ChildSessionEnvironmentCheck.IsTermsrvVerifying
                           && DateTime.UtcNow < deadline)
                    {
                        if (!noticeShown)
                        {
                            noticeShown = true;
                            StatusText = "Verifying system component library (termsrv.dll)...";
                        }

                        await Task.Delay(200);
                    }
                }

                // Collect again regardless of whether you have waited or not: the verification may be completed just "after collection but before judgment".
                // The completeness was missing from that conclusion, and at this time the interface had no chance to be refreshed.
                issues = await Task.Run(() => ChildSessionEnvironmentCheck.CollectAll());
            }

            Warnings.Clear();
            Notices.Clear();
            NormalItems.Clear();

            var warningCount = 0;
            var noticeCount = 0;

            foreach (var issue in issues)
            {
                var item = new ChildSessionDiagnosticItem(issue);

                switch (issue.Severity)
                {
                    case ChildSessionIssueSeverity.Warning:
                        Warnings.Add(item);
                        warningCount++;
                        break;
                    case ChildSessionIssueSeverity.Notice:
                        Notices.Add(item);
                        noticeCount++;
                        break;
                    default:
                        NormalItems.Add(item);
                        break;
                }
            }

            OnPropertyChanged(nameof(HasWarnings));
            OnPropertyChanged(nameof(HasNotices));
            OnPropertyChanged(nameof(HasNormalItems));
            OnPropertyChanged(nameof(IsAllGood));

            var status = warningCount == 0 && noticeCount == 0
                ? "Check completed: no problems found."
                : $"Checks completed: {warningCount} required processing, {noticeCount} recommended.";

            // Don’t say too much without verifying termsrv.dll: running sfc by a non-administrator will only return 1.
            // This item is treated as "no conclusion" - then it must be clearly stated in the status bar to prevent users from thinking that everything has been checked.
            if (!ChildSessionEnvironmentCheck.GetTermsrvState().Verified)
            {
                status += ChildSessionEnvironmentCheck.IsElevated()
                    ? "(The integrity of termsrv.dll failed to be verified this time and can be rechecked)"
                    : "(Not running as administrator, the integrity of termsrv.dll has not been verified)";
            }

            StatusText = status;

            // The wait times out, but the background verification is still running: first render "temporarily unverifiable" as it is, wait for it to produce the result, and then automatically refresh it again.
            // Otherwise, the "Unverified" will always hang, unless the user wants to click "Recheck".
            if (ChildSessionEnvironmentCheck.IsElevated()
                && ChildSessionEnvironmentCheck.IsTermsrvVerifying)
            {
                _ = RefreshAfterVerificationAsync();
            }
        }
        catch (Exception exception)
        {
            _checkFailed = true;
            OnPropertyChanged(nameof(IsAllGood));
            StatusText = $"Check failed: {exception.Message}";
        }
        finally
        {
            IsChecking = false;
            IsBusy = false;
        }
    }

    /// <summary>
    /// After the background verification is completed, the conclusion will be refreshed.
    ///
    /// The panel can wait up to <see cref="TermsrvWaitTimeout"/>, and sfc will occasionally exceed it; after that, no one will verify the result.
    /// Rendering, there is a sentence "temporarily unable to verify" on the panel. Here, wait for it to finish running and make up for it once, and only make up for it once:
    /// No brushing during the repair period (IsBusy) - it will recheck itself at the end of the repair process; it will not be repeated if it is already being checked.
    /// </summary>
    private async Task RefreshAfterVerificationAsync()
    {
        if (_refreshAfterVerificationPending)
        {
            return;
        }

        _refreshAfterVerificationPending = true;

        try
        {
            // The upper limit is shorter than the timeout of a single sfc (3 minutes). If it gets stuck, don’t wait. Don’t keep running in the background.
            var deadline = DateTime.UtcNow + TimeSpan.FromMinutes(2);
            while (ChildSessionEnvironmentCheck.IsTermsrvVerifying && DateTime.UtcNow < deadline)
            {
                // There is no ConfigureAwait(false) here: after the delay, you have to return to the UI thread to continue, and then you can get the interface status.
                await Task.Delay(500);
            }

            // Don’t touch the list while the confirmation box is open: wait until it closes before deciding whether to swipe or not.
            // This also covers the situation where "when the user is confirming the repair, the user refreshes and replaces this item from the list."
            var dialogDeadline = DateTime.UtcNow + TimeSpan.FromMinutes(5);
            while (_confirmDialogOpen && DateTime.UtcNow < dialogDeadline)
            {
                await Task.Delay(200);
            }

            if (_confirmDialogOpen)
            {
                // When the timeout expires and the box is still open: just give up this time. It is better not to refresh, than to change the list during the user confirmation period.
                // After closing the frame, either go through the repair process (it will recheck itself), or make up for this time by canceling the branch.
                _refreshAbandonedByDialog = true;
                return;
            }

            if (ChildSessionEnvironmentCheck.IsTermsrvVerifying || IsBusy || IsChecking)
            {
                return;
            }

            // The verification has just been written into the cache. Clearing it here will only cause sfc to be run again immediately.
            await RecheckCoreAsync(forceVerify: false);
        }
        finally
        {
            _refreshAfterVerificationPending = false;
        }
    }

    /// <summary>
    /// Fix a check item and automatically recheck it after completion.
    /// </summary>
    /// <param name="item">Item to fix. </param>
    [RelayCommand]
    private async Task FixAsync(ChildSessionDiagnosticItem? item)
    {
        if (item is null || item.IsFixing || IsBusy)
        {
            return;
        }

        var confirm = MessageBoxResult.No;
        _confirmDialogOpen = true;
        try
        {
            confirm = ThemedMessageBox.Question(
                $"Coming soon: {item.Title}{Environment.NewLine}{Environment.NewLine}{item.FixHint}"
                + $"{Environment.NewLine}{Environment.NewLine}Continue?",
                "Confirm fix",
                MessageBoxButton.YesNo,
                MessageBoxResult.No);
        }
        finally
        {
            _confirmDialogOpen = false;
        }

        if (confirm != MessageBoxResult.Yes)
        {
            // Only replenish the brush when it is really blocked by the frame (give up after timeout). The wheel frame in the queue will continue by itself as soon as it is closed,
            // Unconditional complementation will cause the result area to flash and collapse all rows expanded by the user back to the default state.
            // It no longer requires "verification has ended": the re-brushing will wait for sfc to come to a conclusion before rendering.
            // Otherwise, the verification will be skipped while it is still running, the flag will remain unavailable, and the panel will always be "Unverified".
            if (_refreshAbandonedByDialog
                && ChildSessionEnvironmentCheck.IsElevated()
                && !IsBusy)
            {
                _refreshAbandonedByDialog = false;
                _ = RefreshAfterVerificationAsync();
            }

            return;
        }

        // The user confirms the repair: it will be rechecked when it is finished, so don’t fix it again.
        _refreshAbandonedByDialog = false;

        item.IsFixing = true;

        // Disable "re-detection" during the repair period: the two concurrently will overwrite each other's conclusions.
        IsBusy = true;
        StatusText = $"Repairing: {item.Title}…";

        try
        {
            var result = await Task.Run(() => ChildSessionEnvironmentFixer.Fix(item.Id));
            StatusText = result.Message;
            LastFixResult = result.Message;

            // Only invalidate cache on success. One category in the failed branch is "sfc /scannow started in a new window":
            // At that time, clearing the cache will cause the following recheck to immediately start a sfc /verifyfile, and the two sfcs will collide.
            // SfcGate can only control the process we started, but not the independent window.
            if (result.Success)
            {
                ChildSessionEnvironmentCheck.InvalidateScanCache();
            }
        }
        catch (Exception exception)
        {
            StatusText = $"Repair failed: {exception.Message}";
            LastFixResult = StatusText;
        }
        finally
        {
            item.IsFixing = false;
            IsBusy = false;
        }

        // The repair result is in the system, and reading it again is more credible than "changing the local list".
        // The cache has just been invalidated, so there is no need to clear it again here.
        await RecheckCoreAsync(forceVerify: false);
    }

    /// <summary>
    /// Copy the current environment conclusion to the clipboard so that it can be posted to the developer when reporting problems.
    /// </summary>
    [RelayCommand]
    private void CopyEnvironment()
    {
        var builder = new StringBuilder();
        builder.AppendLine("Desktop clone environment check");
        builder.AppendLine($"Time:{DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        builder.AppendLine($"Administrator:{ChildSessionEnvironmentCheck.IsElevated()}");
        builder.AppendLine();

        AppendSection(builder, "Need to be processed", Warnings);
        AppendSection(builder, "Recommended treatment", Notices);
        AppendSection(builder, "Not triggered", NormalItems);

        try
        {
            Clipboard.SetText(builder.ToString());
            StatusText = "Environment information has been copied to the clipboard.";
        }
        catch (Exception exception)
        {
            StatusText = $"Copy failed: {exception.Message}";
        }
    }

    /// <summary>
    /// Write conclusions into the text by section.
    /// </summary>
    private static void AppendSection(
        StringBuilder builder,
        string title,
        ObservableCollection<ChildSessionDiagnosticItem> items)
    {
        if (items.Count == 0)
        {
            return;
        }

        builder.AppendLine($"【{title}】");
        foreach (var item in items)
        {
            builder.AppendLine($"- {item.Title}：{item.Summary}");
        }

        builder.AppendLine();
    }
}

/// <summary>
/// A row of check items in the panel.
/// </summary>
public partial class ChildSessionDiagnosticItem : ObservableObject
{
    /// <summary>
    /// Constructed with a check conclusion.
    /// </summary>
    /// <param name="issue">Check the conclusion. </param>
    internal ChildSessionDiagnosticItem(ChildSessionEnvironmentCheck.Issue issue)
    {
        Id = issue.Id;
        Title = issue.Title;
        Summary = issue.Summary;
        Detail = issue.Detail;
        CanAutoFix = issue.CanAutoFix;
        Severity = issue.Severity;

        Icon = issue.Severity switch
        {
            ChildSessionIssueSeverity.Warning => SymbolRegular.ErrorCircle24,
            ChildSessionIssueSeverity.Notice => SymbolRegular.Info24,
            _ => SymbolRegular.CheckmarkCircle24
        };
    }

    /// <summary>Check item identifier. </summary>
    public string Id { get; }

    /// <summary>Title. </summary>
    public string Title { get; }

    /// <summary>One sentence conclusion. </summary>
    public string Summary { get; }

    /// <summary>Full description after expansion. </summary>
    public string Detail { get; }

    /// <summary>Whether one-click repair is provided. </summary>
    public bool CanAutoFix { get; }

    /// <summary>Severity. </summary>
    public ChildSessionIssueSeverity Severity { get; }

    /// <summary>The icon to the left of the list. </summary>
    public SymbolRegular Icon { get; }

    /// <summary>Prompt given to the user before repair (different items have different side effects). </summary>
    public string FixHint => Id switch
    {
        "rdp-disabled" => "This will turn on the local remote desktop monitoring and restart the remote desktop service.",
        "rdp-wrapper" => "This will restore TermService to the system's native termsrv.dll and clean up related startup tasks;"
                         + "After restoration, the ability of multi-user concurrent remote desktop will be disabled.",
        "termservice-disabled" => "This will change the startup type of Remote Desktop Services from 'Disabled' back to 'Manual' and start it.",
        "termservice-stopped" => "This starts the Remote Desktop service.",
        "termservice-dll-type" => "This will write the ServiceDll back to its native path and correct type, and then restart the service.",
        "termservice-key-broken" => "This will restore the TermService service key to its default value (depending on append-only) and then restart the service.",
        "rdp-tool-persistence" => "This will delete these boot tasks and self-start items after exporting the backup.",
        "termsrv-dll-tampered" => "This will first use the backup left by the tool to restore termsrv.dll (it will be reviewed after the restoration and will not be automatically rolled back);"
                                  + "When there is no backup available, use sfc to repair only this file when the service is stopped. It will take a few seconds to tens of seconds."
                                  + "It takes effect on the spot and does not require a restart; if it cannot be repaired, a command line window will pop up to run a complete scan (5 to 15 minutes).",
        _ => "This will modify system settings."
    };

    /// <summary>Whether it is being fixed (for disabling the button). </summary>
    [ObservableProperty]
    private bool _isFixing;
}
