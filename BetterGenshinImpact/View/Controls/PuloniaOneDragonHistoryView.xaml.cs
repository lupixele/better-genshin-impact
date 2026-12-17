using System.Windows.Controls;

namespace BetterGenshinImpact.View.Controls;

/// <summary>New one-stop execution record window content: Shared execution record view, the second record layout is not maintained; route CD can be viewed on the account page. </summary>
public partial class PuloniaOneDragonHistoryView : UserControl
{
    /// <summary>Establish an independent interface and do not subscribe to or maintain the second execution status. </summary>
    public PuloniaOneDragonHistoryView() => InitializeComponent();
}
