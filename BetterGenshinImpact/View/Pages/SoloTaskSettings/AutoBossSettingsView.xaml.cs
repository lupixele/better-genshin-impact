using System.Windows.Controls;

namespace BetterGenshinImpact.View.Pages.SoloTaskSettings;

/// <summary>The exclusive settings card for the automatic boss crusade mission, bound to AutoBossSettingsViewModel. </summary>
public partial class AutoBossSettingsView : UserControl
{
    /// <summary>Establish an independent interface, and the DataContext is injected by the host according to the current task. </summary>
    public AutoBossSettingsView() => InitializeComponent();
}
