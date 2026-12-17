using System.Windows.Controls;

namespace BetterGenshinImpact.View.Pages.SoloTaskSettings;

/// <summary>Receive the exclusive settings card for the Chensong Pot reward task and bind it to SereniteaPotSettingsViewModel. </summary>
public partial class SereniteaPotSettingsView : UserControl
{
    /// <summary>Establish an independent interface, and the DataContext is injected by the host according to the current task. </summary>
    public SereniteaPotSettingsView() => InitializeComponent();
}
