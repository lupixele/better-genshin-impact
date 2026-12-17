using System.ComponentModel;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Service.Guide;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterGenshinImpact.ViewModel.Windows;

/// <summary>
/// ViewModel for subtitle floating window: display text, style and adjust position mode (see Design Document Section 11)
/// </summary>
public partial class GuideSubtitleWindowViewModel : ObservableObject, IViewModel
{
    /// <summary>
    /// Sample text shown when there are no subtitles in adjustment mode
    /// </summary>
    private const string PreviewText = "Subtitle position preview: drag to move the position, drag the right edge to adjust the width, Ctrl+scroll wheel to adjust the font size";

    private readonly IGuideWindowService _service;

    /// <summary>
    /// The maximum width of subtitles (interface unit), calculated by the window according to the width of the game screen
    /// </summary>
    [ObservableProperty]
    private double _maxTextWidth = 900;

    /// <param name="service">Small window service</param>
    public GuideSubtitleWindowViewModel(IGuideWindowService service)
    {
        _service = service;
        State.PropertyChanged += OnStatePropertyChanged;
    }

    /// <summary>
    /// small window status
    /// </summary>
    public GuideWindowState State => _service.State;

    /// <summary>
    /// Small window configuration
    /// </summary>
    public GuideWindowConfig Config => _service.Config;

    /// <summary>
    /// Whether in adjust position mode
    /// </summary>
    public bool IsAdjusting => State.IsSubtitleAdjusting;

    /// <summary>
    /// Mouse penetration or not: It can be operated when adjusting the position, and does not block the game at other times.
    /// </summary>
    public bool IsClickThrough => !State.IsSubtitleAdjusting;

    /// <summary>
    /// Displayed text: Example of display without subtitles in adjustment mode
    /// </summary>
    public string DisplayText => State.IsSubtitleAdjusting && !State.HasSubtitle ? PreviewText : State.SubtitleText;

    /// <summary>
    /// End adjusting position
    /// </summary>
    [RelayCommand]
    private void FinishAdjust()
    {
        _service.EndSubtitleAdjust();
    }

    /// <summary>
    /// Unsubscribe when window closes
    /// </summary>
    public void Detach()
    {
        State.PropertyChanged -= OnStatePropertyChanged;
    }

    /// <summary>
    /// Refresh display properties when subtitles or adjustment mode changes
    /// </summary>
    private void OnStatePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(GuideWindowState.SubtitleText):
                OnPropertyChanged(nameof(DisplayText));
                break;
            case nameof(GuideWindowState.IsSubtitleAdjusting):
                OnPropertyChanged(nameof(IsAdjusting));
                OnPropertyChanged(nameof(IsClickThrough));
                OnPropertyChanged(nameof(DisplayText));
                break;
        }
    }
}
