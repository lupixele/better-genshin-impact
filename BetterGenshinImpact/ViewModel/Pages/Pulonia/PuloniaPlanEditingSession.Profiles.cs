using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>
/// Set the reading, saving and deletion of the plan: the plan is an independent file and does not enter the undo history of any plan; after saving, all open documents will be refreshed uniformly.
/// </summary>
public partial class PuloniaPlanEditingSession
{
    /// <summary>Currently loaded setting plans, sorted by name. </summary>
    internal IReadOnlyList<PuloniaSettingsProfile> Profiles => _profiles;

    /// <summary>
    /// Save the plan (newly created or modified), and refresh the plan list of all documents after success; throw out when revision conflict occurs and do not modify the loaded list.
    /// </summary>
    /// <param name="profile">The draft plan to be saved. </param>
    /// <returns>New revision after saving. </returns>
    internal async Task<PuloniaSettingsProfile> SaveProfileAsync(PuloniaSettingsProfile profile)
    {
        var saved = await _store.SaveProfileAsync(profile);
        await ReloadProfilesAsync();
        return _profiles.FirstOrDefault(item => item.Id == saved.Id) ?? saved;
    }

    /// <summary>
    /// Delete plan: Reject if any open plans (including unsaved drafts) are still in use, and the storage layer will check the saved plans again.
    /// </summary>
    /// <param name="profile">The scheme to be deleted. </param>
    /// The <exception cref="InvalidOperationException"> scheme is still used. </exception>
    internal async Task DeleteProfileAsync(PuloniaSettingsProfile profile)
    {
        var usages = GetProfileUsages(profile.Id);
        if (usages.Count > 0)
            throw new InvalidOperationException("This solution is still used in the following locations, please change it first and then delete it: \n" + string.Join("\n", usages));
        await _store.DeleteProfileAsync(profile.Id, profile.Revision);
        await ReloadProfilesAsync();
    }

    /// <summary>
    /// List the nodes using the specified plan in the open plan, in the form of "Plan "Daily" · Group "Mond"".
    /// </summary>
    internal IReadOnlyList<string> GetProfileUsages(string profileId)
        => AllDocuments.SelectMany(document => document.EnumerateNodes()
                .Where(node => node.Model.ProfileId == profileId)
                .Select(node => $"Plan「{document.Name}」·" + (node.IsRoot ? "Plan level settings" : $"「{node.Name}」")))
            .ToArray();

    /// <summary>
    /// Reread the plan and refresh the tree markers, summaries and open settings windows of all documents; only prompts for damaged files and does not block other plans.
    /// </summary>
    internal async Task ReloadProfilesAsync()
    {
        var result = await _store.ListProfilesAsync();
        _profiles = result.Items;
        foreach (var document in AllDocuments)
            document.SetProfiles(_profiles);
        if (result.Failures.Count > 0)
            ReportStatus($"There are {result.Failures.Count} configuration scheme files that cannot be read and have been skipped:" + string.Join("；", result.Failures.Select(item => item.ToString())));
    }
}
