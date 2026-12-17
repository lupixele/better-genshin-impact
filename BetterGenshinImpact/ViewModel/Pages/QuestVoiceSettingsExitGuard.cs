using System.Threading.Tasks;
using BetterGenshinImpact.View.Windows;

namespace BetterGenshinImpact.ViewModel.Pages;

/// <summary>Submit delayed binding and effective routing draft before the host is shut down normally. Failure to do so will keep the window editable. </summary>
internal static class QuestVoiceSettingsExitGuard
{
    /// <summary>Wait for the text binding anti-shake to be completed; do not force the input method combination to end, and do not pop up a window when successful. </summary>
    public static async Task<bool> PrepareAsync()
    {
        // The page text is delayed up to 600ms, leaving one Dispatcher submission opportunity before closing.
        await Task.Delay(700);
        var owner = App.GetService<QuestVoiceSettingsViewModel>();
        if (owner is null || await owner.FlushSettingsAsync()) return true;
        await ThemedMessageBox.WarningAsync("There are still unsaved drafts of the auto dubbing configuration. Please correct the input, handle file conflicts, or export the draft and explicitly give up and reload before exiting.", "Configuration has not been saved");
        return false;
    }
}
