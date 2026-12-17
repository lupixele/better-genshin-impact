using System;
using System.Linq;
using BetterGenshinImpact.Core.Config;

namespace BetterGenshinImpact.Core.Script.Dependence;

/// <summary>
/// Combat strategy file access class
/// Provides a method for the JS script environment to access combat strategy files in the User\AutoFight directory
/// </summary>
public class StrategyFile
{
    private readonly LimitedFile _strategyFile = new(Global.Absolute(@"User\AutoFight"));

    /// <summary>
    /// Determine whether the path under the User\AutoFight directory is a folder
    /// </summary>
    /// <param name="subPath"> Path relative to User\AutoFight </param>
    /// <returns> is a folder and returns true, otherwise it returns false </returns>
    public bool IsFolder(string subPath) => _strategyFile.IsFolder(subPath);

    /// <summary>
    /// Determine whether the path in the User\AutoFight directory is a file
    /// </summary>
    /// <param name="subPath"> Path relative to User\AutoFight </param>
    /// <returns> returns true if the file is a file, otherwise returns false </returns>
    public bool IsFile(string subPath) => _strategyFile.IsFile(subPath);

    /// <summary>
    /// Determine whether the path under the User\AutoFight directory exists
    /// </summary>
    /// <param name="subPath"> Path relative to User\AutoFight </param>
    /// Returns true if <returns> exists, otherwise returns false </returns>
    public bool IsExists(string subPath) => _strategyFile.IsExists(subPath);

    /// <summary>
    /// Read the contents of the specified folder under the User\AutoFight directory (non-recursive)
    /// If the directory does not exist, an empty array will be returned and the directory will not be automatically created.
    /// </summary>
    /// <param name="subPath">The subdirectory path relative to User\AutoFight, defaulting to the root directory </param>
    /// <returns>The relative path array of all files and folders in the folder, and an empty array is returned in case of error</returns>
    public string[] ReadPathSync(string subPath = "./") => _strategyFile.ReadPathSync(subPath);
}
