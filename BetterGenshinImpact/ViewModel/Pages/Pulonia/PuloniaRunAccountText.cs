using System.Collections.Generic;
using System.Linq;
using BetterGenshinImpact.Pulonia.Models;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>
/// The rules and copywriting of the planned "Run Account" entrance, the task planning page and the new one-stop page are shared to ensure that the two places are consistent:
/// The option is "Follow the current account" plus the account with the UID filled in; the account directory has only one account, and no entry is displayed when you plan to follow the current account.
/// </summary>
public static class PuloniaRunAccountText
{
    /// <summary>The key of "Follow current account" in the running account options; the selected value of the drop-down box cannot distinguish null, so it is represented by an empty string. </summary>
    public const string FollowCurrentKey = "";

    /// <summary>
    /// Create an option for the running account drop-down box: "Follow the current account (do not switch)" plus the account with the UID filled in, in the same order as the account list.
    /// </summary>
    /// <param name="accounts">Saved Account Directory</param>
    /// The <returns> key is the account ID (following the current account is an empty string), and the value is the option to display text </returns>
    public static IReadOnlyList<KeyValuePair<string, string>> BuildOptions(IEnumerable<PuloniaGenshinAccountProfile> accounts)
    {
        var options = new List<KeyValuePair<string, string>> { new(FollowCurrentKey, "Follow current account (without switching)") };
        // Only accounts with UIDs filled in can be specified, because switching and verification must find the target by UID.
        options.AddRange(accounts.Where(account => !string.IsNullOrEmpty(account.Uid))
            .Select(account => new KeyValuePair<string, string>(account.Id, $"{account.Name}（UID {account.Uid}）")));
        return options;
    }

    /// <summary>
    /// Whether "Running Account" is displayed next to the plan title: The plan specifies an account, or the account directory has multiple accounts.
    /// </summary>
    /// <param name="accountId">Planned running account settings; empty means following the current account </param>
    /// <param name="accountCount">The number of accounts in the account directory</param>
    public static bool ShouldShow(string? accountId, int accountCount) => accountId is not null || accountCount > 1;

    /// <summary>
    /// Can this account be set as the running account of the plan: The account is in the directory and the UID is filled in.
    /// </summary>
    /// <param name="accountId">Account ID to be specified</param>
    /// <param name="accounts">Saved Account Directory</param>
    public static bool CanSpecify(string accountId, IEnumerable<PuloniaGenshinAccountProfile> accounts)
        => accounts.Any(account => account.Id == accountId && !string.IsNullOrEmpty(account.Uid));

    /// <summary>
    /// The running account text shown next to the plan title; clear when the specified account has been deleted or does not have a UID.
    /// </summary>
    /// <param name="accountId">Planned running account settings; empty means following the current account </param>
    /// <param name="accounts">Saved Account Directory</param>
    public static string Describe(string? accountId, IEnumerable<PuloniaGenshinAccountProfile> accounts)
    {
        if (accountId is null)
            return "Running Account: Follow the current account";
        if (accounts.FirstOrDefault(account => account.Id == accountId) is not { } account)
            return "Running account: Account has been deleted, please select again";
        return string.IsNullOrEmpty(account.Uid)
            ? $"Running account: '{account.Name}' has no UID, please select again"
            : "Running account:" + account.Name;
    }

    /// <summary>
    /// Prompt when the specified running account is unavailable; null when following the current account or the specified account is available.
    /// </summary>
    /// <param name="accountId">Planned running account settings; empty means following the current account </param>
    /// <param name="accounts">Saved Account Directory</param>
    public static string? GetProblem(string? accountId, IEnumerable<PuloniaGenshinAccountProfile> accounts)
    {
        if (accountId is null)
            return null;
        if (accounts.FirstOrDefault(account => account.Id == accountId) is not { } account)
            return "The specified account has been deleted, please select a new running account.";
        return string.IsNullOrEmpty(account.Uid)
            ? $"'{account.Name}' has no UID and cannot be switched and verified. Please re-select the running account."
            : null;
    }
}
