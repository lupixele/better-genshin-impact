using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Script.Group;
using Newtonsoft.Json.Linq;
using JsonSerializer = System.Text.Json.JsonSerializer;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// Convert old configuration group settings or global configurations to shared settings; only write items that differ from the directory defaults to avoid obscuring upper-level settings.
/// The conversion is a one-time explicit copy, and subsequent modifications to the global configuration do not affect the generated settings.
/// </summary>
public static class PuloniaLegacySettingsConverter
{
    /// <summary>
    /// The old configuration group settings are converted to shared settings, and the borrowed global configuration is frozen according to the old master switch semantics:
    /// When the walking master switch is turned off, the team and character positions are configured according to conditions, combat and recovery, etc. take the global configuration, and the walking value within the group is ignored;
    /// When the battle switch is only turned off, the battle will take the global automatic battle configuration; when the group shell configuration is not enabled, the Shell item will not be written.
    /// </summary>
    /// <param name="source">Old configuration group settings. </param>
    /// <param name="global">Global configuration when importing. </param>
    /// <param name="includeShell">Whether to convert Shell settings. </param>
    /// <param name="notes">Need to write a description of the difference report. </param>
    public static JObject FromGroupConfig(ScriptGroupConfig source, AllConfig global, bool includeShell, ICollection<string> notes)
    {
        var pathing = source.PathingConfig;
        PathingPartyConfig effective;
        if (!pathing.Enabled)
        {
            effective = CreateFromGlobal(global);
            notes.Add("The original configuration did not enable map tracking and walking configuration. It has been changed to configure team selection based on map tracking conditions. Combat, recovery, props and medicine have been fixed according to the global configuration at the time of import.");
        }
        else
        {
            effective = pathing;
            if (!pathing.AutoFightEnabled)
            {
                // Only the battle configuration is replaced immediately after serialization, the global object is not modified or references saved.
                var withGlobalFight = JsonSerializer.Deserialize<PathingPartyConfig>(JsonSerializer.Serialize(pathing))!;
                withGlobalFight.AutoFightConfig = global.AutoFightConfig;
                effective = withGlobalFight;
                notes.Add("The original configuration did not enable group combat configuration, and the combat settings were fixed according to the global automatic combat configuration at the time of import.");
            }
        }

        var settings = new JObject();
        AddChanged(settings, PuloniaTaskCommonSettings.ToParameters("pathing", new ScriptGroupConfig { PathingConfig = effective }),
            PuloniaSettingCatalog.HostCategories);
        if (includeShell && source.EnableShellConfig)
            AddChanged(settings, PuloniaTaskCommonSettings.ToParameters("shell", source), [PuloniaSettingCatalog.ShellCategory]);
        return settings;
    }

    /// <summary>
    /// Generate shared settings based on the current global configuration: team and character positions are configured according to map tracking conditions, and battles take the global automatic battle configuration.
    /// The recovery timing, prop interval and automatic pill taking map tracking condition configuration are consistent with the behavior of the old scheduler when "configuration group settings are not enabled".
    /// </summary>
    /// <param name="global">Current global configuration. </param>
    public static JObject FromGlobalConfig(AllConfig global)
    {
        var settings = new JObject();
        AddChanged(settings, PuloniaTaskCommonSettings.ToParameters("pathing",
            new ScriptGroupConfig { PathingConfig = CreateFromGlobal(global) }), PuloniaSettingCatalog.HostCategories);
        return settings;
    }

    /// <summary>Establish the walking configuration that actually takes effect when the old scheduler falls back to the global configuration. </summary>
    private static PathingPartyConfig CreateFromGlobal(AllConfig global)
    {
        var condition = global.PathingConditionConfig;
        return new PathingPartyConfig
        {
            PartyByCondition = true,
            RecoverTiming = condition.RecoverTiming,
            UseGadgetIntervalMs = condition.UseGadgetIntervalMs,
            AutoEatEnabled = condition.AutoEatEnabled,
            AutoFightConfig = global.AutoFightConfig
        };
    }

    /// <summary>According to the parameter path of the setting item, the value will be written only if it is different from the default value of the directory. </summary>
    private static void AddChanged(JObject target, JObject parameters, string[] categories)
    {
        foreach (var definition in PuloniaSettingCatalog.Definitions.Where(item => categories.Contains(item.Category)))
        {
            JToken? value = parameters;
            foreach (var segment in definition.ParameterPath.Split('.'))
                value = (value as JObject)?[segment];
            if (value is not null && !JToken.DeepEquals(value, definition.DefaultValue))
                target[definition.Key] = value.DeepClone();
        }
    }
}
