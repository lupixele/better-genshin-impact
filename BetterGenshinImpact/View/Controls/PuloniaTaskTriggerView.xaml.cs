using System.Windows.Controls;

namespace BetterGenshinImpact.View.Controls;

/// <summary>
/// Trigger configuration view, task planning page and one-stop trigger setting window are shared; all interactions are undertaken by PuloniaPlanTriggersViewModel and independent draft commands.
/// </summary>
public partial class PuloniaTaskTriggerView : UserControl
{
    /// <summary>Initialize the scrollable configuration layout. </summary>
    public PuloniaTaskTriggerView() => InitializeComponent();
}
