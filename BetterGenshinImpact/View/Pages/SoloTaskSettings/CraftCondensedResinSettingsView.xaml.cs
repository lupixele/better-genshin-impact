using System.Windows.Controls;

namespace BetterGenshinImpact.View.Pages.SoloTaskSettings;

/// <summary>The exclusive settings card for the task of synthesizing concentrated resin, bound to CraftCondensedResinSettingsViewModel. </summary>
public partial class CraftCondensedResinSettingsView : UserControl
{
    /// <summary>Establish an independent interface, and the DataContext is injected by the host according to the current task. </summary>
    public CraftCondensedResinSettingsView() => InitializeComponent();
}
