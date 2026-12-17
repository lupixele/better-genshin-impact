using BetterGenshinImpact.Service.Guide;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Pages;

/// <summary>
/// An item in the collection list on the settings page; the title can be edited directly, and the collection can be renamed after editing.
/// </summary>
public partial class GuideFavoriteItemViewModel : ObservableObject
{
    private readonly GuideLibraryStore _library;

    /// <summary>
    /// title
    /// </summary>
    [ObservableProperty]
    private string _title;

    /// <param name="library">Collections and Viewing Records</param>
    /// <param name="favorite">Collection</param>
    /// <param name="progress">View progress description</param>
    public GuideFavoriteItemViewModel(GuideLibraryStore library, GuideFavorite favorite, string progress)
    {
        _library = library;
        Id = favorite.Id;
        Url = favorite.Url;
        _title = favorite.Title;
        Progress = progress;
    }

    /// <summary>Collection Id</summary>
    public string Id { get; }

    /// <summary>Website</summary>
    public string Url { get; }

    /// <summary>View progress description</summary>
    public string Progress { get; }

    /// <summary>
    /// Rename collection after title editing
    /// </summary>
    partial void OnTitleChanged(string value)
    {
        _library.RenameFavorite(Id, value);
    }
}

/// <summary>
/// An item in the watch history list on the Settings page
/// </summary>
/// <param name="record">Viewing Record</param>
/// <param name="progress">View progress description</param>
public sealed class GuideHistoryItemViewModel(GuideWatchRecord record, string progress)
{
    /// <summary>Video Logo</summary>
    public string VideoKey { get; } = record.VideoKey;

    /// <summary>Title</summary>
    public string Title { get; } = string.IsNullOrWhiteSpace(record.Title) ? record.Url : record.Title;

    /// <summary>Website</summary>
    public string Url { get; } = record.Url;

    /// <summary>View progress description</summary>
    public string Progress { get; } = progress;
}

/// <summary>
/// Set an option for the page drop-down box
/// </summary>
/// <param name="Value"> takes the value </param>
/// <param name="Name">Display name</param>
public sealed record GuideSettingOption(object Value, string Name);
