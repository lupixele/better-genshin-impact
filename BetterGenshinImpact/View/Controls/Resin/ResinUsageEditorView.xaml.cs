using System.Windows.Controls;
using BetterGenshinImpact.ViewModel.Resin;

namespace BetterGenshinImpact.View.Controls.Resin;

/// <summary>Receive the award-winning resin editor content and is only responsible for initializing views and receiving draft VMs. </summary>
public partial class ResinUsageEditorView : UserControl
{
    /// <summary>For window DataTemplate construction, inherit the DataContext provided by the template. </summary>
    public ResinUsageEditorView() => InitializeComponent();

    /// <summary>For independent hosting and layout testing to explicitly inject drafts. </summary>
    public ResinUsageEditorView(ResinUsageEditorViewModel viewModel) : this() => DataContext = viewModel;
}
