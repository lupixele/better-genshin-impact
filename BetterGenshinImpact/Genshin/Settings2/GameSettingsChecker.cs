using System;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.Genshin.Settings;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Genshin.Settings2;

public class GameSettingsChecker
{
    public static void LoadGameSettingsAndCheck()
    {
        try
        {
            var settingStr = GenshinGameSettings.GetStrFromRegistry();
            if (settingStr == null)
            {
                TaskControl.Logger.LogDebug("Failed to obtain Genshin Impact game settings");
                return;
            }

            GenshinGameSettings? settings = GenshinGameSettings.Parse(settingStr);
            if (settings == null)
            {
                TaskControl.Logger.LogDebug("Failed to obtain Genshin Impact game settings");
                return;
            }

            GenshinGameInputSettings? inputSettings = GenshinGameInputSettings.Parse(settings.InputData);
            if (inputSettings == null)
            {
                TaskControl.Logger.LogError("Failed to obtain Genshin Impact game input settings");
                return;
            }
            
            if (settings.GammaValue != "2.200000047683716")
            {
                TaskControl.Logger.LogError("It is detected that the game brightness is not the default value, which will affect the normal use of the function. Please restore the default brightness in Genshin Impact Game Settings - Image - Brightness!");
            }

            if (settings.MiniMapConfig != 1)
            {
                TaskControl.Logger.LogWarning("It is detected that the lock configuration of the game minimap is not [Lock Direction], and the map tracking function cannot be used normally. Please adjust to [Lock Direction] in Genshin Impact Game Settings - Others - Minimap Lock!");
            }

            if (inputSettings.MouseSenseIndex != 2
                || inputSettings.MouseSenseIndexY != 2
                || inputSettings.MouseFocusSenseIndex != 2
                || inputSettings.MouseFocusSenseIndexY != 2)
            {
                TaskControl.Logger.LogInformation("Current: Lens horizontal sensitivity {X1}, Lens vertical sensitivity {Y1}, Lens horizontal sensitivity (aiming mode) {X2}, Lens vertical sensitivity (aiming mode) {Y2}",
                    inputSettings.MouseSenseIndex + 1, inputSettings.MouseSenseIndexY + 1,
                    inputSettings.MouseFocusSenseIndex + 1, inputSettings.MouseFocusSenseIndexY + 1);
                TaskControl.Logger.LogError("It is detected that the lens sensitivity is not the default value 3, which will affect the normal use of all perspective movement functions. Please restore the default sensitivity in Genshin Impact Game Settings - Control!");
            }

            var lang = (TextLanguage)settings.DeviceLanguageType;
            if (lang != TextLanguage.SimplifiedChinese)
            {
                TaskControl.Logger.LogWarning("The current game language {Lang} is not Simplified Chinese, and some functions may not work properly. The game language is not Simplified Chinese, some functions may not work properly", lang);
            }

            if (settings.PcTpsAimControlType == TpsAimControlType.PresetTwo)
            {
                TaskControl.Logger.LogWarning("Currently, the winter gun operation default uses the default scheme 2. The scroll wheel binding in this scheme will cause the scroll wheel to interrupt the waiting progress bar opened by the team, which will affect some JS (such as automatic hoeing) or the detection of the end of the battle in the battle scene. Please go to [Settings] - [Third Person Shooter Settings] in the upper right corner - [Button] menu on the left - click [Restore Defaults] - select Preset One to modify this configuration.");
            }
        }
        catch (Exception e)
        {
            TaskControl.Logger.LogDebug(e, "Failed to obtain Genshin Impact game settings");
        }
    }
}
