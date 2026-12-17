using BetterGenshinImpact.Core.Config;

namespace BetterGenshinImpact.GameTask.Common.Job;

/// <summary>
/// Parameters for the Synthesize Condensed Resin task.
/// </summary>
public class CraftCondensedResinParam
{
    /// <summary>
    /// The synthesis station in which country you want to go to corresponds to the route file "synthesis station_{国家}.json".
    /// </summary>
    public string Country { get; set; } = "Fontaine";

    /// <summary>
    /// The amount of original resin that needs to be retained after synthesis; if it is greater than 0, the number of synthesis times will be calculated based on the retained amount, otherwise it will be synthesized directly with the default amount.
    /// </summary>
    public int MinResinToKeep { get; set; }

    /// <summary>
    /// Specify the number of copies for this synthesis; if it is null, it will be calculated as <see cref="MinResinToKeep"/>.
    /// The retention amount is ignored when specifying, and the actual number of copies does not exceed the remaining vacancies in the upper limit of the concentrated resin and the number of copies that can be synthesized by the current original resin.
    /// </summary>
    public int? CraftCount { get; set; }

    /// <summary>
    /// Read the number of reserved resins in the currently selected one-stop configuration according to the original logic and generate parameters. Provides JS entry to maintain original behavior.
    /// </summary>
    /// <param name="config">Configuration root, providing the currently selected one-stop configuration name </param>
    /// <param name="country">Which country to go to for synthesis station</param>
    /// <returns>Synthetic concentrated resin parameters</returns>
    public static CraftCondensedResinParam FromSelectedOneDragonConfig(AllConfig config, string country)
    {
        var selected = SelectedOneDragonFlowConfigReader.Read(config);
        return new CraftCondensedResinParam
        {
            Country = country,
            MinResinToKeep = selected.MinResinToKeep
        };
    }
}
