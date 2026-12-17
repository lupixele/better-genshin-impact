namespace BetterGenshinImpact.ViewModel.Pages.Plugins;

/// <summary>
/// Store source management dialog. ViewModel only submits the VM of the dialog box, the window is created by the view layer.
/// </summary>
public interface IPluginStoreSourcesDialog
{
    /// <summary>
    /// Display store source management in a modal window and return after closing the window. Additions and deletions are saved immediately during operation.
    /// </summary>
    /// <param name="viewModel">Dialog VM. </param>
    void Show(PluginStoreSourcesViewModel viewModel);
}
