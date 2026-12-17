using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Infrastructure.Storage;

namespace BetterGenshinImpact.Service.Instance;

/// <summary>
/// Register the web cache of each Yuanshen web version instance as a storage area: only the cache is cleared, and cookies and login status are retained; it cannot be cleared while the instance is running.
/// Only registered in the main instance, consistent with the boundary of "sub-instances do not operate other instances" (see section 8.5 of the design document)
/// </summary>
/// <param name="store">Instance Storage</param>
/// <param name="instanceBootstrap">Current instance information</param>
public sealed class CloudGameStorageAreaProvider(
    WebViewInstanceStore store,
    InstanceBootstrap instanceBootstrap) : IStorageAreaProvider
{
    /// <inheritdoc />
    public IEnumerable<StorageArea> GetAreas()
    {
        if (!instanceBootstrap.Context.IsRoot)
        {
            yield break;
        }

        foreach (var name in store.List())
        {
            yield return new StorageArea($"webview:cloud-game:{name}", $"Yunyuan Shen · {name}", StorageGroup.WebData,
                WebViewInstanceStore.GetCacheFolders(name))
            {
                Description = "Web page cache for this instance, retaining login status",
                CleanupEffect = "Reload page resources the next time you open it",
                IncludedInQuickCleanup = false,
                GetBusyReason = () => WebViewInstanceStore.IsRunning(name) ? "The instance is running, please shut down the instance first" : null,
                CleanupAsync = ct => Task.Run(() => store.ClearCache(name), ct),
            };
        }
    }
}
