using System.Collections.Generic;
using BetterGenshinImpact.Infrastructure.Storage;

namespace BetterGenshinImpact.Core.Script;

/// <summary>
/// Register the data backup directory updated by the subscription script as a storage area. The backup is user data, which is only cleared after user confirmation and does not participate in one-click cleanup.
/// </summary>
public sealed class ScriptUpdateBackupStorageAreaProvider : IStorageAreaProvider
{
    /// <inheritdoc />
    public IEnumerable<StorageArea> GetAreas()
    {
        yield return new StorageArea("user:script-update-backup", "Script update backup", StorageGroup.UserData,
            [ScriptRepoUpdater.ScriptUpdateBackupPath])
        {
            Description = "Script data retained when subscription script updates are interrupted or fail to resume",
            CleanupEffect = "Once deleted, these files can no longer be retrieved from backup",
            RequiresConfirmation = true,
            IncludedInQuickCleanup = false,
        };
    }
}
