using System.Collections.Generic;

namespace BetterGenshinImpact.Infrastructure.Temp;

/// <summary>
/// Temporary file classification, determines the subdirectory name and the name in the storage space window
/// </summary>
/// <param name="Id">Subdirectory name, use only lowercase letters, numbers and dashes </param>
/// <param name="DisplayName">Display name</param>
public sealed record TempCategory(string Id, string DisplayName);

/// <summary>
/// Defined temporary file classification. Add a new function here and add <see cref="All"/> to clean it up by function
/// </summary>
public static class TempCategories
{
    /// <summary>
    /// Script warehouse ZIP import and decompression, re-cloning when changing warehouse address
    /// </summary>
    public static readonly TempCategory ScriptRepository = new("script-repo", "Script warehouse import and update");

    /// <summary>
    /// Pictures for Windows notifications
    /// </summary>
    public static readonly TempCategory Notification = new("notification", "Notification image");

    /// <summary>
    /// All categories for storage area registration
    /// </summary>
    public static IReadOnlyList<TempCategory> All { get; } = [ScriptRepository, Notification];
}
