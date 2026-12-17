using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Windows;

/// <summary>
/// The data source of the automatic combo behavior tree floating window: the tree creation task (including the preview refresh decorator midway) and the running task write the latest behavior tree ASCII,
/// The floating window is displayed through DataContext binding, and the INPC property change notification is automatically pushed to the UI (the background thread assignment is also automatically scheduled by WPF binding)
/// </summary>
public partial class AutoComboTreeViewModel : ObservableObject
{
    /// <summary>Globally unique instance: data is written by the creation/running task in the background thread, and the floating window is read-only </summary>
    public static AutoComboTreeViewModel Instance { get; } = new();

    /// <summary>The latest rendered behavior tree ASCII (Tick path or tree preview), null if there is no content</summary>
    [ObservableProperty]
    private string? _latestTreeAscii;

    /// <summary>The latest rendered attack behavior tree ASCII (building preview or runtime Tick path), null if there is no content</summary>
    [ObservableProperty]
    private string? _latestFallbackTreeAscii;

    /// <summary>Clear all tree previews</summary>
    public void Clear()
    {
        LatestTreeAscii = null;
        LatestFallbackTreeAscii = null;
    }
}
