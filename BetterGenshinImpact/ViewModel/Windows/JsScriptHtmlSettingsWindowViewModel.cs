using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Windows;

/// <summary>
/// Display status of HTML settings window: save time in title and page load error. The page content and save button are all implemented by the script author.
/// </summary>
/// <param name="scriptName">Script name. </param>
/// <param name="scriptVersion">Script version. </param>
public partial class JsScriptHtmlSettingsWindowViewModel(string scriptName, string scriptVersion) : ObservableObject
{
    /// <summary>
    /// The time of the last successful save; empty if not saved.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title))]
    private DateTime? _lastSavedTime;

    /// <summary>
    /// Description of page loading failure or web page process exit; normally empty.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _errorMessage;

    /// <summary>
    /// Window title. WebView2 is a native window, WPF content cannot be overlapped on the page, the save time is displayed in the title, and the user can confirm even if the author does not prompt for saving.
    /// </summary>
    public string Title => $"Script settings: {scriptName} {scriptVersion} · Page provided by script author"
                           + (LastSavedTime is { } time ? $"· Saved {time:HH:mm:ss}" : string.Empty);

    /// <summary>
    /// Whether to display error message bar.
    /// </summary>
    public bool HasError => ErrorMessage is not null;
}
