using System.Windows.Controls;

namespace BetterGenshinImpact.View.Pages.SoloTaskSettings;

/// <summary>The exclusive settings card for the automatic Leyline Flower task, bound to AutoLeyLineOutcropSettingsViewModel. </summary>
public partial class AutoLeyLineOutcropSettingsView : UserControl
{
    /// <summary>Establish an independent interface, and the DataContext is injected by the host according to the current task. </summary>
    public AutoLeyLineOutcropSettingsView() => InitializeComponent();
}
