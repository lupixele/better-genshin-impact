using System.Windows.Controls;

namespace BetterGenshinImpact.View.Pages;

/// <summary>Trigger the "automatic dubbing" card of the page in real time; the DataContext is QuestVoiceCardViewModel, which is passed in from the page where it is located. </summary>
public partial class QuestVoiceCard : UserControl
{
    /// <summary> Only creates views, does not create or interrupt dubbing sessions. </summary>
    public QuestVoiceCard() => InitializeComponent();
}