using System.Windows.Controls;

namespace BetterGenshinImpact.View.Pages.SoloTaskSettings;

/// <summary>Exclusive settings card for automatic secret realm tasks, bound to AutoDomainSettingsViewModel. </summary>
public partial class AutoDomainSettingsView : UserControl
{
    /// <summary>Establish an independent interface, and the DataContext is injected by the host according to the current task. </summary>
    public AutoDomainSettingsView() => InitializeComponent();
}
