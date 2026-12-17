using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.View.Windows;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>
/// The result of confirmation before submission: whether to continue submitting, and whether the operation of this instance allows other online instances to be pushed offline (Overall Design 4.6).
/// </summary>
/// <param name="AllowDisplaceOnlineInstance">The user has confirmed that switching will push other online instances offline; it will only take effect on the local running of this instance</param>
public sealed record PuloniaRunTargetConfirmation(bool AllowDisplaceOnlineInstance)
{
    /// <summary>There is no need to confirm, please submit directly. </summary>
    public static PuloniaRunTargetConfirmation Proceed { get; } = new(false);
}

/// <summary>
/// The situation of a target instance before submission: instance key, display name, current account (reread before submission) and the expected running account this time.
/// </summary>
/// <param name="InstanceKey">Instance Key</param>
/// <param name="InstanceName">Instance display name</param>
/// <param name="IsLocal"> Whether to submit </param> locally in this instance
/// <param name="CurrentAccountId">Current account of the instance; null</param> when "undetermined"
/// <param name="RunAccountId">Intended running account: This is the account when planning to specify an account, otherwise it is the current account of the instance </param>
internal sealed record PuloniaRunTargetState(string InstanceKey, string InstanceName, bool IsLocal, string? CurrentAccountId,
    string? RunAccountId)
{
    /// <summary>Yun Yuanshen instance cannot switch accounts. </summary>
    public bool IsWebView => InstanceKey.StartsWith(PuloniaInstanceKey.WebViewPrefix, StringComparison.Ordinal);
}

/// <summary>
/// Conclusions of the pre-submission check: issues that require prompting but are allowed to persist in submission, and "squeeze offline" instructions that need to be confirmed to run this instance.
/// </summary>
/// <param name="Problems">Problem description, one sentence for each item</param>
/// <param name="LocalDisplacement">Instructions that other online instances will be pushed offline when this instance is running and switched; if not, it is null</param>
internal sealed record PuloniaRunTargetFindings(IReadOnlyList<string> Problems, string? LocalDisplacement);

/// <summary>
/// "Run on" pre-submission check (Core Design 4.5, 4.6, 9.4), the task planning page is shared with the new one-stop page:
/// Calculate the expected running account for each target instance, check account duplication, account has been occupied, current account is not determined, Yuanyuan Shen cannot be switched, and switching will squeeze other online instances offline.
/// If there is a problem, explain the reason. The user can insist on submitting, or go back and modify the current account of each instance in "Run on"; if there is only one instance and there is no problem, no box will pop up.
/// Plans that do not contain game nodes do not determine the running account and are not checked.
/// </summary>
public sealed class PuloniaRunTargetCheck
{
    /// <summary>Account service: account directory, current account of each instance, account occupancy and online judgment. </summary>
    private readonly IPuloniaAccountService _accounts;

    /// <summary>Task Type → Whether a game session is required. </summary>
    private readonly IReadOnlyDictionary<string, bool> _requiresGameSession;

    /// <summary>
    /// Create a check.
    /// </summary>
    /// <param name="accounts">Account Service</param>
    /// <param name="definitions">Task capability definition, used to determine whether the plan contains game nodes </param>
    public PuloniaRunTargetCheck(IPuloniaAccountService accounts, IReadOnlyList<PuloniaTaskDefinition> definitions)
    {
        _accounts = accounts;
        _requiresGameSession = definitions.GroupBy(definition => definition.TaskType, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First().RequiresGameSession, StringComparer.Ordinal);
    }

    /// <summary>
    /// Confirm before submission: Read the latest account directory and the current account of each instance, check according to the rules; prompt if there is a problem, and call <paramref name="returnToChoice"/> when the user chooses to return.
    /// </summary>
    /// <param name="document">Plan to run</param>
    /// <param name="targets">Target instance</param>
    /// <param name="returnToChoice"> Called when the user chooses to return to modifications, for example, expand "Run on" </param>
    /// <returns>The confirmation result when continuing to submit; null</returns> when the user cancels
    public async Task<PuloniaRunTargetConfirmation?> ConfirmAsync(PuloniaTaskPlanDocumentViewModel document,
        IReadOnlyList<PuloniaRunTargetOptionViewModel> targets, Action returnToChoice)
    {
        if (targets.Count == 0 || !RequiresRunAccount(document))
            return PuloniaRunTargetConfirmation.Proceed;

        // 1. Read the latest account directory, the current account and online instance of each target instance; if it cannot be read, the submission will not be blocked, and the actual situation will be processed when the operation starts.
        IReadOnlyList<PuloniaGenshinAccountProfile> accounts;
        List<PuloniaRunTargetState> states;
        IReadOnlyList<(string InstanceKey, string? CurrentAccountId)> online;
        try
        {
            accounts = (await _accounts.LoadAccountsAsync()).Accounts;
            states = [];
            var planAccountId = document.Plan.AccountId;
            foreach (var target in targets)
            {
                var current = await _accounts.GetCurrentAccountIdAsync(target.InstanceKey);
                states.Add(new PuloniaRunTargetState(target.InstanceKey, target.InstanceName, target.IsLocal, current,
                    planAccountId ?? current));
            }
            online = await ListOnlineInstancesAsync();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            return PuloniaRunTargetConfirmation.Proceed;
        }

        // 2. Check according to rules
        var findings = Evaluate(document.Plan.AccountId, states, accounts, online,
            accountId => _accounts.GetAccountOccupant(accountId));

        // 3. If there is a problem: explain and ask if you insist on submitting; when you choose to return, expand "Run in" and modify the current account of each instance there.
        if (findings.Problems.Count > 0)
        {
            var message = "If the following conditions are found before submission, the relevant operation may be pending at the beginning: \n\n"
                          + string.Join("\n", findings.Problems.Select(problem => "• " + problem))
                          + "\n\nSubmit anyway? Select 'No' to modify the current account of each instance first (modify in 'Run in' or the title bar).";
            if (await ThemedMessageBox.ShowAsync(message, "Check running account", MessageBoxButton.YesNo,
                    ThemedMessageBox.MessageBoxIcon.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            {
                returnToChoice();
                return null;
            }
        }

        // 4. When the operation of this instance is switched, other online instances will be pushed offline: after confirmation, this local request will have a confirmation mark.
        if (findings.LocalDisplacement is { } displacement)
        {
            if (await ThemedMessageBox.ShowAsync(displacement + "\n\nContinue?", "Switch account", MessageBoxButton.YesNo,
                    ThemedMessageBox.MessageBoxIcon.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                return null;
            return new PuloniaRunTargetConfirmation(true);
        }
        return PuloniaRunTargetConfirmation.Proceed;
    }

    /// <summary>
    /// Checking rules (pure logic, no file reading):
    /// The current account is not determined (when following the current account); the expected running account of several targets is the same; the expected running account is being occupied by other instances;
    /// Specify an account and the target is Yuanyuanshen, and its current account is not that account; the specified account needs to be switched, and the current account of another online instance is this account (will squeeze you offline).
    /// </summary>
    /// <param name="planAccountId">Planned running account settings; empty means following the current account </param>
    /// <param name="targets">The situation of each target instance</param>
    /// <param name="accounts">Account Directory</param>
    /// <param name="online">Online instances and their current accounts (including this instance)</param>
    /// <param name="occupantOf">Read the current occupier of the account; if it is not occupied, return null</param>
    /// <returns>Problem and offline instructions that need to be confirmed in this example</returns>
    internal static PuloniaRunTargetFindings Evaluate(string? planAccountId, IReadOnlyList<PuloniaRunTargetState> targets,
        IReadOnlyList<PuloniaGenshinAccountProfile> accounts, IReadOnlyList<(string InstanceKey, string? CurrentAccountId)> online,
        Func<string, PuloniaLockOwner?> occupantOf)
    {
        var problems = new List<string>();
        string? localDisplacement = null;
        string Name(string? accountId) => accounts.FirstOrDefault(account => account.Id == accountId)?.Name ?? "Undetermined";

        // 1. Follow the current account: Instances whose current account is not determined cannot determine the running account.
        foreach (var target in targets.Where(target => target.RunAccountId is null))
            problems.Add($"The current account of {target.InstanceName} is undetermined, please select the current account for it first.");

        // 2. Several targets run for the same account: the same account cannot run on two instances at the same time, and the one started later will be processed.
        foreach (var group in targets.Where(target => target.RunAccountId is not null)
                     .GroupBy(target => target.RunAccountId!, StringComparer.Ordinal).Where(group => group.Count() > 1))
            problems.Add($"{string.Join('、', group.Select(target => target.InstanceName))} will all run for “{Name(group.Key)}”,"
                         + "The same account cannot run on two instances at the same time, and the one started later will be pending.");

        // 3. The expected running account is occupied by other instances; when it is occupied by the target instance itself, it will just be queued at the back of its queue without prompting.
        foreach (var target in targets.Where(target => target.RunAccountId is not null))
        {
            if (occupantOf(target.RunAccountId!) is { } occupant && occupant.InstanceKey != target.InstanceKey)
                problems.Add($"Account “{Name(target.RunAccountId)}” is running on {PuloniaAccountService.DescribeOccupant(occupant)},"
                             + $"The run of {target.InstanceName} will be pending when it starts.");
        }

        // 4. Designated account: Yuanyuanshen cannot be switched; when other instances are switched, the online instance may be squeezed offline.
        if (planAccountId is not null)
        {
            foreach (var target in targets.Where(target => target.CurrentAccountId != planAccountId))
            {
                if (target.IsWebView)
                {
                    problems.Add($"The current account of {target.InstanceName} is “{Name(target.CurrentAccountId)}”, and the Yuanshen instance cannot be switched to “{Name(planAccountId)}”.");
                    continue;
                }
                var displaced = online.Where(instance => instance.InstanceKey != target.InstanceKey
                                                         && instance.CurrentAccountId == planAccountId)
                    .Select(instance => PuloniaInstanceKey.Describe(instance.InstanceKey)).ToArray();
                if (displaced.Length == 0)
                    continue;
                var text = $"{string.Join('、', displaced)}’s current account is “{Name(planAccountId)}” and is online."
                           + $"Switching {target.InstanceName} to “{Name(planAccountId)}” will push it offline.";
                // The running of this instance can be confirmed here; the running of the sub-instance cannot be confirmed and will be pending before switching.
                if (target.IsLocal)
                    localDisplacement = text;
                else
                    problems.Add(text + "The delivered runs will not be pushed offline but will be pending for processing.");
            }
        }
        return new PuloniaRunTargetFindings(problems, localDisplacement);
    }

    /// <summary>
    /// Online instances and their current accounts (including this instance): Set enumeration by instance, and read the online mark of each instance through online judgment. Unreadable configuration files are skipped.
    /// </summary>
    private async Task<IReadOnlyList<(string InstanceKey, string? CurrentAccountId)>> ListOnlineInstancesAsync()
    {
        var settings = await _accounts.ListInstanceSettingsAsync();
        return settings.Items
            .Select(entry => (Key: PuloniaInstanceKey.TryFromDirectoryName(entry.DirectoryName), entry.Settings.CurrentAccountId))
            .Where(entry => entry.Key is not null && _accounts.IsInstanceOnline(entry.Key))
            .Select(entry => (entry.Key!, entry.CurrentAccountId))
            .ToArray();
    }

    /// <summary>
    /// Whether the plan will determine the running account: with enabled game nodes, or with enabled references (plan references and directory references may have game nodes after expansion).
    /// </summary>
    /// <param name="document">Plan to run</param>
    private bool RequiresRunAccount(PuloniaTaskPlanDocumentViewModel document)
        => document.EnumerateNodes().Any(node => node.IsEffectivelyEnabled
            && (node.IsLeaf
                ? _requiresGameSession.GetValueOrDefault(node.TaskType)
                : node.Model.Source is not null));
}
