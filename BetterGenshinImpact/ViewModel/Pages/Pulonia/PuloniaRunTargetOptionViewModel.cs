using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Service.Instance;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>
/// An instance "running in": this instance (submitted locally by the main instance) or an online sub-instance (submitted in one step and handed over to it for execution),
/// "Instance name - current account" is displayed; when the account directory has multiple accounts, the current account of the instance can be modified on the spot (save immediately).
/// </summary>
public sealed partial class PuloniaRunTargetOptionViewModel : ObservableObject
{
    /// <summary>The placeholder key in the drop-down box when the current account is "Undetermined". </summary>
    private const string UndeterminedKey = "";

    /// <summary>Select the "Run on" to which the notification belongs after the change, and it will handle the single selection and summary. </summary>
    private readonly Action<PuloniaRunTargetOptionViewModel> _selectionChanged;

    /// <summary>Modify the current account in place: The parameters are this option and the new account ID, which are saved and refreshed by the corresponding "Run on". </summary>
    private readonly Func<PuloniaRunTargetOptionViewModel, string, Task> _changeAccount;

    /// <summary>Instance key; retains selections when refreshing the list. </summary>
    public string InstanceKey { get; }

    /// <summary>Instance display name, such as "Master Instance" and "Yun Yuanshen·Small A". </summary>
    public string InstanceName { get; }

    /// <summary>At the endpoint of the online child instance; null when submitted locally on this instance. </summary>
    public InstanceEndpoint? Endpoint { get; }

    /// <summary> Whether to submit locally in this instance. </summary>
    public bool IsLocal => Endpoint is null;

    /// <summary>Option identity: instance key plus process ID. After the child instance is restarted, the endpoint changes and the list needs to be rebuilt, but the selection is still retained by the instance key. </summary>
    public string Identity => CreateIdentity(InstanceKey, Endpoint);

    /// <summary> Whether to select; use checkboxes for multiple selections and radio buttons for single selections. </summary>
    [ObservableProperty] private bool _isSelected;

    /// <summary>Whether multiple selections are allowed (the plan follows the current account); only one instance can be selected when planning to specify an account. </summary>
    [ObservableProperty] private bool _isMultiSelect = true;

    /// <summary>Current account ID of the instance; null when "undetermined" or not yet read. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedAccountId))]
    private string? _currentAccountId;

    /// <summary>The current account name of the instance; if "Undetermined", it is "Undetermined". </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Display))]
    private string _accountName = "Undetermined";

    /// <summary>Options in the account drop-down box: The key is the account ID. When the current account is not determined, the first item is the "Undetermined" placeholder. </summary>
    [ObservableProperty] private IReadOnlyList<KeyValuePair<string, string>> _accountChoices = [];

    /// <summary> Whether to display the account drop-down box: There are multiple accounts in the account directory, or the current account is not determined and needs to be selected. </summary>
    [ObservableProperty] private bool _canChangeAccount;

    /// <summary>"Instance name - current account name", such as "Yun Yuanshen·Small A - B". </summary>
    public string Display => $"{InstanceName} — {AccountName}";

    /// <summary>
    /// The selected value of the account drop-down box: current account ID, if not determined, it is a placeholder key. Selecting another account sets it as the current account for the instance and saves it immediately;
    /// When the drop-down box rebuilds the options, null or placeholder keys will be written back, and these write-backs are ignored.
    /// </summary>
    public string SelectedAccountId
    {
        get => CurrentAccountId ?? UndeterminedKey;
        set
        {
            if (string.IsNullOrEmpty(value) || value == CurrentAccountId)
                return;
            _ = _changeAccount(this, value);
        }
    }

    /// <summary>
    /// Build options.
    /// </summary>
    /// <param name="instanceKey">Instance Key</param>
    /// <param name="instanceName">Instance display name</param>
    /// <param name="endpoint">On the online sub-instance endpoint; this instance is null</param>
    /// <param name="selectionChanged">Select change callback</param>
    /// <param name="changeAccount">Modify the callback of the current account in place</param>
    public PuloniaRunTargetOptionViewModel(string instanceKey, string instanceName, InstanceEndpoint? endpoint,
        Action<PuloniaRunTargetOptionViewModel> selectionChanged, Func<PuloniaRunTargetOptionViewModel, string, Task> changeAccount)
    {
        InstanceKey = instanceKey;
        InstanceName = instanceName;
        Endpoint = endpoint;
        _selectionChanged = selectionChanged;
        _changeAccount = changeAccount;
    }

    /// <summary>
    /// The display and drop-down options are updated based on the newly read account directory and the current account of the instance; first change the options and then notify the selected value, and then the drop-down box can select the current account.
    /// </summary>
    /// <param name="currentAccountId">Current account ID of the instance; null if "undetermined"</param>
    /// <param name="accounts">Account Directory</param>
    internal void UpdateAccount(string? currentAccountId, IReadOnlyList<PuloniaGenshinAccountProfile> accounts)
    {
        var current = accounts.FirstOrDefault(account => account.Id == currentAccountId);
        var choices = new List<KeyValuePair<string, string>>();
        // When the current account is not determined (or is no longer in the directory), it is displayed as a placeholder item and disappears after selecting the real account.
        if (current is null)
            choices.Add(new KeyValuePair<string, string>(UndeterminedKey, "Undetermined"));
        choices.AddRange(accounts.Select(account =>
            new KeyValuePair<string, string>(account.Id, PuloniaAccountChoiceViewModel.Describe(account))));
        AccountChoices = choices;
        CanChangeAccount = accounts.Count > 1 || (current is null && accounts.Count > 0);
        AccountName = current?.Name ?? "Undetermined";
        CurrentAccountId = current?.Id;
        OnPropertyChanged(nameof(SelectedAccountId));
    }

    /// <summary>
    /// Calculation rules for option identity: This instance is the instance key, and the sub-instance is "instance key#process ID".
    /// </summary>
    /// <param name="instanceKey">Instance Key</param>
    /// <param name="endpoint">On the online sub-instance endpoint; this instance is null</param>
    internal static string CreateIdentity(string instanceKey, InstanceEndpoint? endpoint)
        => endpoint is { } current ? $"{instanceKey}#{current.ProcessId}" : instanceKey;

    /// <summary>Select changes and hand them over to the corresponding "Run on" for processing. </summary>
    partial void OnIsSelectedChanged(bool value) => _selectionChanged(this);
}
