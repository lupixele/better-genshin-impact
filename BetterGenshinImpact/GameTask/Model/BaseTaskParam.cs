using BetterGenshinImpact.Service;
using System.Globalization;
using System.Text.Json.Serialization;

namespace BetterGenshinImpact.GameTask.Model;

/// <summary>
/// Independent task parameter base class
/// </summary>
public abstract class BaseTaskParam
{
    /// <summary>
    /// Game language CultureInfo. Runtime dependency, does not participate in parameter JSON.
    /// The in-game recognition text is obtained through <see cref="I18n.GameTextService"/> by pressing <c>GameCultureInfo.Name</c>
    /// </summary>
    [JsonIgnore]
    public CultureInfo GameCultureInfo { get; private set; }

    protected BaseTaskParam(CultureInfo? gameCultureInfo)
    {
        // The parameter class can be new directly by the script. If no configuration is passed in by the creator, the language fallback temporarily reads the configuration root (see section 5 of task-context-removal.md).
        GameCultureInfo = gameCultureInfo ?? new CultureInfo(ConfigService.Config!.OtherConfig.GameCultureInfoName);
    }
}
