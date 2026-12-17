using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Routing;

namespace BetterGenshinImpact.ViewModel.Pages;

/// <summary>Hang the role directory draft editor to the settings window model without changing the session life cycle. </summary>
public partial class QuestVoiceSettingsViewModel
{
    /// <summary>The storage boundary of the role directory, provided by DI, is responsible for verification, conflict detection and backup. </summary>
    private readonly RoutingCatalogStore _store;
    /// <summary>Create the editor when you open the settings window for the first time. Unsaved drafts will remain after closing the window. </summary>
    private QuestVoiceManagementViewModel? _management;

    /// <summary>Routing files are safely and automatically saved through the shared editor, and other configurations follow the host mechanism. </summary>
    public QuestVoiceManagementViewModel Management => _management ??= new(this, _factory, _service, _store);

    /// <summary>Empty the open editor before closing the window and exiting; do not create a directory when the settings window has not been opened. </summary>
    public async Task<bool> FlushSettingsAsync()
    {
        var routesSaved = _management is null || await _management.FlushAutoSaveAsync();
        return routesSaved;
    }
}
