using System.Windows.Controls;

namespace BetterGenshinImpact.View.Controls;

/// <summary>
/// A read-only history browser that reuses global pages and plan pages. The interaction is completed through view model commands.
/// </summary>
public partial class PuloniaTaskHistoryView : UserControl
{
    /// <summary>
    /// Initialize the shared layout, and the data context is provided by the host page.
    /// </summary>
    public PuloniaTaskHistoryView()
    {
        InitializeComponent();
    }
}
