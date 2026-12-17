using System.Windows.Controls;

namespace BetterGenshinImpact.View.Pages.SoloTaskSettings;

/// <summary>Exclusive settings card for physical strength plan, bound to ResinPlanSettingsViewModel. </summary>
public partial class ResinPlanSettingsView : UserControl
{
    /// <summary>Establish an independent interface, and the DataContext is injected by the host according to the current task. </summary>
    public ResinPlanSettingsView() => InitializeComponent();
}
