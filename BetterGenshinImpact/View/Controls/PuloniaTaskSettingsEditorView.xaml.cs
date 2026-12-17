using System.Windows.Controls;

namespace BetterGenshinImpact.View.Controls;

/// <summary>
/// Task settings editor view: Prioritizes the exclusive settings interface for independent tasks, otherwise displays the automatically generated general settings card.
/// DataContext is bound by the host as <see cref="ViewModel.Pages.Pulonia.PuloniaTaskSettingsEditorViewModel"/>.
/// </summary>
public partial class PuloniaTaskSettingsEditorView : UserControl
{
    /// <summary>Initialize the new task setting area shared with the editing pop-up window. </summary>
    public PuloniaTaskSettingsEditorView() => InitializeComponent();
}
