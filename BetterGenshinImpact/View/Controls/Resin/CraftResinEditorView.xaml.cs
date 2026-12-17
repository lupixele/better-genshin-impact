using System.Windows.Controls;
using BetterGenshinImpact.ViewModel.Resin;

namespace BetterGenshinImpact.View.Controls.Resin;

/// <summary>The contents of the synthetic resin editor do not post-process input logic in the code. </summary>
public partial class CraftResinEditorView : UserControl
{
    /// <summary>For window templates to construct and inherit DataContext. </summary>
    public CraftResinEditorView() => InitializeComponent();

    /// <summary>Explicitly inject drafts for independent construction and layout testing. </summary>
    public CraftResinEditorView(CraftResinEditorViewModel viewModel) : this() => DataContext = viewModel;
}
