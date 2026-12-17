using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Infrastructure.Storage;

namespace BetterGenshinImpact.Infrastructure.Temp;

/// <summary>
/// Temporary file service. The temporary file is located in the directory of the process under Data/Temp and is deleted when the process exits. After the process ends abnormally, it will be recycled at the next startup.
/// </summary>
public interface ITempFileService
{
    /// <summary>
    /// Create an exclusive temporary directory and delete it when freeing. Used for one-time operations such as decompression and cloning
    /// </summary>
    TempScope CreateScope(TempCategory category);

    /// <summary>
    /// Returns a temporary file path that has not been created yet. The file will be deleted when the process exits. Files for external components to read
    /// </summary>
    /// <param name="category">category</param>
    /// <param name="extension">extension, such as .png</param>
    string CreateFilePath(TempCategory category, string extension);

    /// <summary>
    /// Clean up a category: delete the remnants of the ended process and files not in use by this process, and skip the directories of other running instances.
    /// </summary>
    Task<StorageCleanupResult> CleanupAsync(TempCategory category, CancellationToken ct);
}
