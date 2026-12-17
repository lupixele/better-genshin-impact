using System.Linq;
using System.Windows;
using BetterGenshinImpact.GameTask.Common.Resin;
using BetterGenshinImpact.ViewModel.Resin;

namespace BetterGenshinImpact.View.Windows;

/// <summary>The view layer entrance of the resin editing pop-up window. Cancel will not return the draft value. </summary>
public sealed class ResinSettingsDialogs : IResinSettingsDialogs
{
    /// <inheritdoc />
    public ResinUsage? EditResinUsage(string taskName, ResinUsageCapability capability, ResinUsage current)
    {
        ResinSettingsDialog? dialog = null;
        var editor = new ResinUsageEditorViewModel(taskName, capability, current, async confirmation =>
            await ThemedMessageBox.ShowAsync(confirmation.Message, confirmation.Title,
                MessageBoxButton.YesNo, ThemedMessageBox.MessageBoxIcon.Question,
                defaultResult: MessageBoxResult.No, owner: dialog) == MessageBoxResult.Yes);
        dialog = new ResinSettingsDialog(editor) { Owner = GetOwner() };
        return dialog.ShowDialog() == true ? editor.BuildValue() : null;
    }

    /// <inheritdoc />
    public int? EditCraftResin(int minResinToKeep)
    {
        var editor = new CraftResinEditorViewModel(minResinToKeep);
        var dialog = new ResinSettingsDialog(editor) { Owner = GetOwner() };
        return dialog.ShowDialog() == true ? editor.BuildValue() : null;
    }

    /// <summary>Prioritize the active window so that the secondary confirmation is displayed above the pop-up window that opens the entrance. </summary>
    private static Window? GetOwner()
        => Application.Current?.Windows.OfType<Window>().FirstOrDefault(window => window.IsActive)
           ?? Application.Current?.MainWindow;
}
