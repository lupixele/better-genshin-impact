using System.Windows.Controls;

namespace BetterGenshinImpact.View.Pages;

/// <summary>Independent routing management subview, inherits the Management draft model passed in from the parent page. </summary>
public partial class QuestVoiceManagementView : UserControl
{
    /// <summary>Only creates views; does not read files, create services, or operate games. </summary>
    public QuestVoiceManagementView() => InitializeComponent();
}
