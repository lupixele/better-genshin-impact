using System.Collections.Generic;
using BetterGenshinImpact.Core.Config;

namespace BetterGenshinImpact.GameTask.Common.Job;

/// <summary>
/// Parameters of the mission to receive the Dust Song Pot reward.
/// </summary>
public class SereniteaPotParam
{
    /// <summary>
    /// How to enter the Dust Song Pot: "Map Teleport" to teleport through the large map; other values ​​(such as "Dust Song Pot Props") use the Dust Song Pot props in the backpack.
    /// </summary>
    public string TeleportType { get; set; } = "map transfer";

    /// <summary>
    /// Dongtianbaobao purchase configuration. The first item is the purchase date ("Monday" ~ "Sunday" or "Repeat every day"), followed by the name of the product to be purchased; empty means not to purchase.
    /// </summary>
    public List<string> SecretTreasureObjects { get; set; } = [];

    /// <summary>
    /// According to the original logic, read the pot entry method and Dongtianbaobao purchase configuration in the currently selected one-stop configuration, and generate parameters. Provides JS entry to maintain original behavior.
    /// </summary>
    /// <param name="config">Configuration root, providing the currently selected one-stop configuration name </param>
    /// <returns>Receive the dust song pot reward parameter </returns>
    public static SereniteaPotParam FromSelectedOneDragonConfig(AllConfig config)
    {
        var selected = SelectedOneDragonFlowConfigReader.Read(config);
        return new SereniteaPotParam
        {
            TeleportType = selected.SereniteaPotTpType,
            // Make a copy to avoid sharing the same list with the one-stop configuration when the task is running
            SecretTreasureObjects = [.. selected.SecretTreasureObjects]
        };
    }
}
