using System.Collections.Generic;

namespace BetterGenshinImpact.Infrastructure.Storage;

/// <summary>
/// Storage area source. Each function implements it to register the disk area it occupies, and can return a dynamic number of areas (such as one for each Yuanyuanshin instance)
/// </summary>
public interface IStorageAreaProvider
{
    /// <summary>
    /// The current storage area. Re-acquire every time the storage space window is opened
    /// </summary>
    IEnumerable<StorageArea> GetAreas();
}
