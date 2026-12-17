using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using BetterGenshinImpact.GameTask.AutoBoss;
using BetterGenshinImpact.Pulonia.Executors;
using BetterGenshinImpact.Pulonia.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>
/// Account page "Boss Rewards": Read-only list of the selected account's cumulative number of successful rewards within the current reset batch in the automatic boss crusade node of each plan (normal plan and one-stop configuration).
/// The times are stored in the account's boss-rewards.json, and the key is the hash of (plan ID, node ID, reset batch), which can only be queried one by one by nodes known in the session;
/// Reset the batch to get the current valid parameters of the node, which is consistent with the reading method in runtime and node settings. It is read when the tab is displayed, and refreshed after the process writes the progress of the account.
/// </summary>
public partial class PuloniaBossRewardOverviewViewModel : ObservableObject
{
    /// <summary>The task type of automatic boss subjugation node. </summary>
    private static readonly string BossTaskType = PuloniaSoloTaskExecutor.ToTaskType(AutoBossTask.TaskId);

    /// <summary>Edit Session: Plan Documents and Account Services. </summary>
    private readonly PuloniaPlanEditingSession _session;

    /// <summary>The UI thread where the page is located; account progress events come from the writing thread. </summary>
    private readonly Dispatcher _dispatcher;

    /// <summary>The currently viewed account ID; empty when no account is selected. </summary>
    private string? _accountId;

    /// <summary>Whether the tab is being displayed; it will only respond to account progress changes when it is displayed. </summary>
    private bool _isShown;

    /// <summary>Read version; after a new read starts, the results of earlier reads are no longer written to the list. </summary>
    private int _generation;

    /// <summary>The nodes with award-winning records in the current account are arranged in plan order and node order. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty), nameof(ShowEmptyText))]
    private IReadOnlyList<PuloniaBossRewardEntryViewModel> _entries = [];

    /// <summary>The count description above the list; it is empty when there is no boss crusade mission. </summary>
    [ObservableProperty] private string _summaryText = string.Empty;

    /// <summary>Explanation when the list is empty. </summary>
    [ObservableProperty] private string _emptyText = "Please select an account first.";

    /// <summary>Reading. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmptyText))]
    private bool _isLoading;

    /// <summary>The list is empty. </summary>
    public bool IsEmpty => Entries.Count == 0;

    /// <summary>Whether to display the empty list description: only the progress is displayed during reading, and the last description is not displayed. </summary>
    public bool ShowEmptyText => IsEmpty && !IsLoading;

    /// <summary>Create a leader reward list and subscribe to account progress changes; no files are read during construction. </summary>
    /// <param name="session">Edit session. </param>
    public PuloniaBossRewardOverviewViewModel(PuloniaPlanEditingSession session)
    {
        _session = session;
        _dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
        _session.AccountService.AccountProgressChanged += OnAccountProgressChanged;
    }

    /// <summary>Switch the viewed account; re-read immediately when the tab is displayed, otherwise clear the list and read when the tab is displayed. </summary>
    /// <param name="accountId">Account ID; empty means the account has not been selected. </param>
    public void SetAccount(string? accountId)
    {
        if (_accountId == accountId) return;
        _accountId = accountId;
        Entries = [];
        SummaryText = string.Empty;
        if (_isShown) _ = LoadAsync();
    }

    /// <summary>Read when the tab is displayed (called by the view Loaded through Behaviors). </summary>
    [RelayCommand]
    private Task ShowAsync()
    {
        _isShown = true;
        return LoadAsync();
    }

    /// <summary>The tab no longer responds to account progress changes after being hidden (called by the view Unloaded through Behaviors). </summary>
    [RelayCommand]
    private void Hide() => _isShown = false;

    /// <summary> Manual re-read (for example, other instances have just written times). </summary>
    [RelayCommand]
    private Task RefreshAsync() => LoadAsync();

    /// <summary>
    /// Read the number of times the selected account has been used in the current batch of automatic leader subjugation nodes, and only list nodes with times greater than 0; if the reading fails, explain the reason in the list.
    /// </summary>
    internal async Task LoadAsync()
    {
        var generation = ++_generation;
        if (_accountId is not { } accountId)
        {
            Entries = [];
            SummaryText = string.Empty;
            EmptyText = "Please select an account first.";
            return;
        }
        IsLoading = true;
        try
        {
            // 1. The account page may be opened before the task planning page: the first load of the session must be completed before the nodes in the plan can be listed.
            await _session.InitializeAsync();
            if (!_session.IsInitialized)
            {
                if (generation != _generation) return;
                Entries = [];
                SummaryText = string.Empty;
                EmptyText = "The mission plan failed to load and the boss quest mission could not be listed.";
                return;
            }
            // 2. Collect the automatic leader subjugation nodes of each plan; the nodes in the reference plan are recorded according to the plan in which they are located, and are not listed repeatedly at the reference point.
            var nodes = CollectBossNodes();
            // 3. Read the number of times in the current reset batch node by node
            var entries = new List<PuloniaBossRewardEntryViewModel>();
            foreach (var node in nodes)
            {
                var count = await _session.AccountService.GetBossRewardCountAsync(accountId, node.PlanId, node.TaskId, node.ResetId);
                if (count > 0)
                    entries.Add(new PuloniaBossRewardEntryViewModel(node.PlanName, node.NodeName, count, node.Limit));
            }
            // If you switch accounts or start a new read during reading, the old results will no longer be displayed.
            if (generation != _generation) return;
            Entries = entries;
            SummaryText = nodes.Count == 0
                ? string.Empty
                : $"There are {nodes.Count} automatic boss subjugation missions in total, {entries.Count} of which have reward records in the current reset batch."
                  + "The times are counted separately by task. After 'Clear Accumulation' in the task settings, it will start from 0 again.";
            EmptyText = nodes.Count == 0
                ? "There are no automatic boss quests in mission plans and dragon configurations."
                : "This account has no leader reward record in the current reset batch.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Newtonsoft.Json.JsonException
                                       or PuloniaTaskValidationException or InvalidOperationException)
        {
            if (generation != _generation) return;
            Entries = [];
            SummaryText = string.Empty;
            EmptyText = "Failed to read the number of times the leader has received rewards:" + ex.Message;
        }
        finally
        {
            if (generation == _generation) IsLoading = false;
        }
    }

    /// <summary>
    /// List the automatic boss subjugation nodes in the session in the order of normal plan and one-stop configuration, as well as the plan ID, node ID, reset batch and cumulative upper limit used during runtime.
    /// </summary>
    private List<BossNode> CollectBossNodes()
    {
        var nodes = new List<BossNode>();
        foreach (var (document, prefix) in _session.Documents.Select(document => (document, string.Empty))
                     .Concat(_session.OneDragonDocuments.Select(document => (document, "One-stop service:"))))
        {
            foreach (var node in document.EnumerateNodes().Where(node => node.IsLeaf && node.TaskType == BossTaskType))
            {
                // Same as the executor: reset the batch and cumulative upper limit to take the current valid parameters of the node, the default is empty batch and no limit
                var values = document.GetOneDragonParameters(node);
                var resetId = values.Value<string>(PuloniaSoloTaskExecutor.BossRewardCountResetParameter) ?? string.Empty;
                var limit = values.Value<int?>(PuloniaSoloTaskExecutor.BossTotalRunCountLimitParameter) ?? 0;
                nodes.Add(new BossNode(document.Id, node.Id, resetId, prefix + document.Name, DescribeNode(node), limit));
            }
        }
        return nodes;
    }

    /// <summary>The position of the node in the plan: the superior group and node name, such as "Zhou Chang/Crunt against Lei Yin Quanxian". </summary>
    /// <param name="node">Plan node. </param>
    private static string DescribeNode(PuloniaTaskNodeViewModel node)
    {
        var names = new List<string> { node.Name };
        for (var parent = node.Parent; parent is { IsRoot: false }; parent = parent.Parent)
            names.Insert(0, parent.Name);
        return string.Join(" / ", names);
    }

    /// <summary>After this process writes or clears the account progress, read it again when the tab is displayed and it is the current account. </summary>
    private void OnAccountProgressChanged(object? sender, PuloniaAccountProgressChangedEventArgs e)
    {
        if (_dispatcher.HasShutdownStarted) return;
        _dispatcher.InvokeAsync(() =>
        {
            if (_isShown && e.AccountId == _accountId)
                _ = LoadAsync();
        });
    }

    /// <summary>The query identity and display information of an automatic leader crusade node. </summary>
    /// The ID of the plan where the <param name="PlanId"> node is located. </param>
    /// <param name="TaskId">Node ID. </param>
    /// <param name="ResetId">Node’s current reset batch. </param>
    /// <param name="PlanName">Plan display name, one-stop configuration with "One-stop:" prefix. </param>
    /// The position and name of the <param name="NodeName">node in the plan. </param>
    /// <param name="Limit">Cumulative upper limit; 0 means no limit. </param>
    private sealed record BossNode(string PlanId, string TaskId, string ResetId, string PlanName, string NodeName, int Limit);
}

/// <summary>
/// A row in the "Leader Receives Rewards" list: plan name, node name, and the cumulative number of successful rewards received within the current reset batch.
/// </summary>
/// <param name="PlanName">Plan display name, one-stop configuration with "One-stop:" prefix. </param>
/// The position and name of the <param name="NodeName">node in the plan. </param>
/// <param name="Count">The cumulative number of successful rewards received. </param>
/// <param name="Limit">The cumulative upper limit set by the node; 0 means no limit. </param>
public sealed record PuloniaBossRewardEntryViewModel(string PlanName, string NodeName, int Count, int Limit)
{
    /// <summary>Number of times description, displayed when a cumulative upper limit is set, such as "3 times (upper limit 10)". </summary>
    public string CountText => Limit > 0 ? $"{Count} times (maximum {Limit})" : $"{Count} times";
}
