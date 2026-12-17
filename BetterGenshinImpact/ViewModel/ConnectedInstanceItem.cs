using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.Service.Instance;
using BetterGenshinImpact.ViewModel.Pages.Pulonia;
using CommunityToolkit.Mvvm.ComponentModel;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.ViewModel;

/// <summary>
/// A display item for online sub-instances in the title bar of the main window. The instance identity is read-only; the current Pulonia account is filled in after reading the sharing settings by pressing the instance key in the main window.
/// </summary>
public sealed partial class ConnectedInstanceItem : ObservableObject
{
    /// <summary>
    /// The maximum number of instance icons displayed directly in the title bar.
    /// </summary>
    internal const int MaximumVisibleItems = 3;

    /// <summary>
    /// The floating prompt does not include the account. When the account changes, the current account will be appended after it.
    /// </summary>
    private readonly string _baseToolTip;

    /// <summary>
    /// The current account name of the sub-instance; when the account directory has only one account, the instance key cannot be determined or has not been read, it is null and the account part is not displayed.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAccount))]
    [NotifyPropertyChangedFor(nameof(AccountMenuHeader))]
    [NotifyPropertyChangedFor(nameof(MenuText))]
    [NotifyPropertyChangedFor(nameof(ToolTip))]
    private string? _accountName;

    /// <summary>
    /// The name of the Pulonia plan that the child instance is running (taken from the activity running in its state.json, or the tracker issued by the main instance); null when there is no activity running or cannot be read.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRunning))]
    [NotifyPropertyChangedFor(nameof(MenuText))]
    [NotifyPropertyChangedFor(nameof(ToolTip))]
    private string? _runningPlanName;

    /// <summary>
    /// Create an online sub-instance display item.
    /// </summary>
    /// <param name="endpoint">The child instance endpoint that has completed IPC registration. </param>
    public ConnectedInstanceItem(InstanceEndpoint endpoint)
    {
        Endpoint = endpoint;
        Icon = endpoint.InstanceType == BetterGiInstanceType.ChildSession
            ? SymbolRegular.DesktopCursor24
            : SymbolRegular.Globe24;
        DisplayName = CreateDisplayName(endpoint);
        _baseToolTip = $"Session {endpoint.WindowsSessionId} · PID {endpoint.ProcessId}";
        InstanceKey = TryGetInstanceKey(endpoint);
    }

    /// <summary>
    /// The IPC endpoint of the child instance, used to re-verify and activate the current connection on click.
    /// </summary>
    public InstanceEndpoint Endpoint { get; }

    /// <summary>
    /// The Pulonia instance key of the child instance, used to read and write its current account; null when it cannot be determined (for example, the Yuanyuanshen instance lacks an instance name).
    /// </summary>
    public string? InstanceKey { get; }

    /// <summary>
    /// The WPF-UI icon corresponding to the subinstance type.
    /// </summary>
    public SymbolRegular Icon { get; }

    /// <summary>
    /// The instance name shown in the title bar menu.
    /// </summary>
    public string DisplayName { get; }

    /// <summary>
    /// A complete floating prompt of the instance icon; the current account is included when there is an account part, and the plan name is included when a plan is running.
    /// </summary>
    public string ToolTip
    {
        get
        {
            var lines = new List<string> { DisplayName };
            if (AccountName is { } account)
                lines.Add("Current account:" + account);
            if (RunningPlanName is { } plan)
                lines.Add("Running:" + plan);
            lines.Add(_baseToolTip);
            return string.Join("\n", lines);
        }
    }

    /// <summary>Whether to display the account part. </summary>
    public bool HasAccount => AccountName is not null;

    /// <summary> Whether the Pulonia program is running. </summary>
    public bool IsRunning => RunningPlanName is not null;

    /// <summary>Modify the submenu title of the current account in the right-click menu. </summary>
    public string AccountMenuHeader => "Current account:" + AccountName;

    /// <summary>The text displayed in the "+N" list: instance name, add "— account name" when there is an account part, and add "· Running: plan name" when the plan is running. </summary>
    public string MenuText
    {
        get
        {
            var text = AccountName is { } account ? $"{DisplayName} — {account}" : DisplayName;
            return RunningPlanName is { } plan ? $"{text} · Running: {plan}" : text;
        }
    }

    /// <summary>The account that can be changed to, select it to write directly to the shared settings file of the sub-instance. </summary>
    public ObservableCollection<PuloniaAccountChoiceViewModel> AccountOptions { get; } = [];

    /// <summary>
    /// Fill in the current account and optional accounts of the child instance.
    /// </summary>
    /// <param name="accountName">Current account name; if "Undetermined", pass in "Undetermined" </param>
    /// <param name="options">Accounts that can be changed to </param>
    internal void SetAccount(string accountName, IEnumerable<PuloniaAccountChoiceViewModel> options)
    {
        AccountOptions.Clear();
        foreach (var option in options)
            AccountOptions.Add(option);
        AccountName = accountName;
    }

    /// <summary>
    /// The account section is not displayed (the account directory has only one account or the read fails).
    /// </summary>
    internal void ClearAccount()
    {
        AccountOptions.Clear();
        AccountName = null;
    }

    /// <summary>
    /// Convert sorted endpoint snapshots into title bar display items.
    /// </summary>
    /// <param name="endpoints">Collection of online sub-instance endpoints. </param>
    internal static IReadOnlyList<ConnectedInstanceItem> CreateItems(
        IEnumerable<InstanceEndpoint> endpoints)
    {
        return endpoints.Select(endpoint => new ConnectedInstanceItem(endpoint)).ToArray();
    }

    /// <summary>
    /// Get the first three instances shown directly in the title bar.
    /// </summary>
    /// <param name="items">All online sub-instance display items. </param>
    internal static IReadOnlyList<ConnectedInstanceItem> GetVisibleItems(
        IReadOnlyList<ConnectedInstanceItem> items)
    {
        return items.Take(MaximumVisibleItems).ToArray();
    }

    /// <summary>
    /// Calculate the number of instances that need to be included in the "+N" menu.
    /// </summary>
    /// <param name="items">All online sub-instance display items. </param>
    internal static int GetOverflowCount(IReadOnlyCollection<ConnectedInstanceItem> items)
    {
        return int.Max(0, items.Count - MaximumVisibleItems);
    }

    /// <summary>
    /// Generate a name suitable for title bar display based on the instance type.
    /// </summary>
    /// <param name="endpoint">On the online child instance endpoint. </param>
    private static string CreateDisplayName(InstanceEndpoint endpoint)
    {
        return endpoint.InstanceType switch
        {
            BetterGiInstanceType.ChildSession => $"Desktop clone (Session {endpoint.WindowsSessionId})",
            BetterGiInstanceType.WebView when !string.IsNullOrWhiteSpace(endpoint.InstanceName) =>
                $"Yunyuan Shen · {endpoint.InstanceName}",
            BetterGiInstanceType.WebView => $"Yunyuanshen (process {endpoint.ProcessId})",
            _ => $"Child instance (process {endpoint.ProcessId})"
        };
    }

    /// <summary>
    /// Get the Pulonia instance key from the endpoint; return null if the type is unknown or the Yuanyuanshen instance name is illegal.
    /// </summary>
    /// <param name="endpoint">On the online child instance endpoint. </param>
    private static string? TryGetInstanceKey(InstanceEndpoint endpoint)
    {
        if (endpoint.InstanceType is not (BetterGiInstanceType.ChildSession or BetterGiInstanceType.WebView))
        {
            return null;
        }

        try
        {
            return PuloniaInstanceKeyProvider.GetInstanceKey(endpoint.InstanceType, endpoint.InstanceName);
        }
        catch (PuloniaTaskValidationException)
        {
            return null;
        }
    }
}
