using System.IO;
using BetterGenshinImpact.Core.Config;
using Newtonsoft.Json;

namespace BetterGenshinImpact.GameTask.Common.Job;

/// <summary>
/// Read the currently selected one-stop configuration in the User\OneDragon directory.
/// Only used by FromSelectedOneDragonConfig of the parameter class, allowing old entries such as JS to maintain the original behavior of "reading the current one-stop configuration".
/// </summary>
internal static class SelectedOneDragonFlowConfigReader
{
    /// <summary>
    /// The directory where the one-stop configuration file is located.
    /// </summary>
    private static readonly string OneDragonFlowConfigFolder = Global.Absolute(@"User\OneDragon");

    /// <summary>
    /// Read the currently selected one-stop configuration according to the original logic:
    /// Configurations with the same name as <see cref="AllConfig.SelectedOneDragonFlowConfigName"/> take precedence;
    /// If not found, the first configuration is used; if there is no configuration in the directory, the default configuration is returned.
    /// </summary>
    /// <param name="config">Configuration root, providing the currently selected one-stop configuration name </param>
    /// <returns>The currently selected one-stop configuration will not be null</returns>
    public static OneDragonFlowConfig Read(AllConfig config)
    {
        Directory.CreateDirectory(OneDragonFlowConfigFolder);

        // Read all json configurations in the folder and record the first available configuration and the configuration with matching name (consistent with the original logic, if there are multiple with the same name, the last one is taken)
        var configFiles = Directory.GetFiles(OneDragonFlowConfigFolder, "*.json");
        OneDragonFlowConfig? first = null;
        OneDragonFlowConfig? selected = null;
        foreach (var configFile in configFiles)
        {
            var json = File.ReadAllText(configFile);
            var flowConfig = JsonConvert.DeserializeObject<OneDragonFlowConfig>(json);
            if (flowConfig == null)
            {
                continue;
            }

            first ??= flowConfig;
            if (flowConfig.Name == config.SelectedOneDragonFlowConfigName)
            {
                selected = flowConfig;
            }
        }

        // If the selected configuration cannot be found, return to the first configuration and then return to the default configuration.
        return selected ?? first ?? new OneDragonFlowConfig
        {
            Name = "Default configuration"
        };
    }
}
