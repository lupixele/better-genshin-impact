using System.Collections.Generic;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// An account has been designated as the plan to run the account (Overview of the Account page of Design 9.3 "Plans assigned to this account").
/// </summary>
/// <param name="PlanId">Plan ID</param>
/// <param name="PlanName">Plan Name</param>
/// <param name="Purpose">Plan usage: Ordinary plans are opened on the task planning page, and one-stop configurations are opened on the new one-stop page</param>
public sealed record PuloniaAccountPlanUsage(string PlanId, string PlanName, PuloniaTaskPlanPurpose Purpose);

/// <summary>
/// Data that will be deleted when an account is deleted (Overall Design 4.1: List these data and confirm before deletion).
/// </summary>
/// <param name="RouteCompletionCount"> Route CD completed records</param>
/// <param name="BossRewardEntryCount">The number of entries (plans, nodes, reset batches) that record the number of times the leader has received rewards</param>
/// <param name="HasCredential">Have the login credentials (account password) been saved? </param>
/// <param name="ImageCount">The number of account pictures that will no longer be referenced by other accounts and will be deleted</param>
/// <param name="OtherData">Data names stored by UID in other modules and will be deleted, such as "Komakariya Records" </param>
public sealed record PuloniaAccountRemovalImpact(int RouteCompletionCount, int BossRewardEntryCount, bool HasCredential,
    int ImageCount, IReadOnlyList<string> OtherData)
{
    /// <summary>
    /// Itemizes the data that will be deleted, such as "Route CD Completion Records 12" "Login Credentials"; empty if there is no data.
    /// </summary>
    public IReadOnlyList<string> Describe()
    {
        var items = new List<string>();
        if (HasCredential) items.Add("Saved login credentials (account password)");
        if (ImageCount > 0) items.Add($"Account picture {ImageCount}");
        if (RouteCompletionCount > 0) items.Add($"Route CD completed record {RouteCompletionCount}");
        if (BossRewardEntryCount > 0) items.Add($"The number of times the leader has received awards {BossRewardEntryCount}");
        items.AddRange(OtherData);
        return items;
    }
}
