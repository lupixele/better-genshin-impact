using System.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Resin;

/// <summary>Resin sets the content contract of the window, and the window frame does not depend on the specific editor. </summary>
public interface IResinSettingsDialogContent : INotifyPropertyChanged
{
    /// <summary>Title. </summary>
    string Title { get; }
    /// <summary>Summary of current settings. </summary>
    string Summary { get; }
    /// <summary>Invalid reason, null when legal. </summary>
    string? ValidationMessage { get; }
    /// <summary>Can you confirm it currently? </summary>
    bool CanConfirm { get; }
}
