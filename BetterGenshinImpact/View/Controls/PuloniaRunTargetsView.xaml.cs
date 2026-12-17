using System.Windows.Controls;

namespace BetterGenshinImpact.View.Controls;

/// <summary>
/// The "Run on" shared by the task schedule page and the new one-stop page: When collapsed, the selected instance is summarized. When expanded, the instance is checked and the current account of each instance can be modified in place.
/// The DataContext is PuloniaRunTargetsViewModel, and the interaction is completed through the properties and commands of the view model.
/// </summary>
public partial class PuloniaRunTargetsView : UserControl
{
    /// <summary>
    /// Initialize the shared layout, and the data context is provided by the host page.
    /// </summary>
    public PuloniaRunTargetsView()
    {
        InitializeComponent();
    }
}
