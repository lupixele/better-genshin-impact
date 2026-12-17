using System;
using System.IO;
using System.Text;
using Newtonsoft.Json;

namespace BetterGenshinImpact.Core.Config;

/// <summary>
/// Reading and writing of one-stop configuration file (User\OneDragon\{配置名}.json).
/// All instances share this directory, and writing uses "temporary files + atomic replacement". Other instances will not read half-written files when reading.
/// </summary>
public static class OneDragonFlowConfigStore
{
    /// <summary>
    /// The directory where the one-stop configuration file is located
    /// </summary>
    public static readonly string Folder = Global.Absolute(@"User\OneDragon");

    /// <summary>
    /// UTF-8 without BOM, consistent with the original default encoding of File.WriteAllText
    /// </summary>
    private static readonly Encoding Utf8WithoutBom = new UTF8Encoding(false);

    /// <summary>
    /// Serialize writing within this process to prevent the task thread and the interface thread from replacing the same file at the same time
    /// </summary>
    private static readonly object WriteLock = new();

    /// <summary>
    /// The one-stop task is triggered after writing the cumulative number of boss defeats and rewards to a file. The parameters are the configuration name and the new number of times.
    /// Only triggered within the writing process, possibly from the task thread
    /// </summary>
    public static event Action<string, int>? AutoBossCompletedRunCountSaved;

    /// <summary>
    /// Return configuration file path
    /// </summary>
    /// <param name="configName">Configuration name</param>
    /// <returns>Absolute path to configuration file</returns>
    public static string GetFilePath(string configName) => Path.Combine(Folder, $"{configName}.json");

    /// <summary>
    /// Read one-stop configuration by configuration name
    /// </summary>
    /// <param name="configName">Configuration name</param>
    /// <returns>Configuration; returns null</returns> if the file does not exist
    /// <exception cref="JsonException">The configuration file content is invalid</exception>
    public static OneDragonFlowConfig? Load(string configName)
    {
        var filePath = GetFilePath(configName);
        if (!File.Exists(filePath))
        {
            return null;
        }

        return JsonConvert.DeserializeObject<OneDragonFlowConfig>(File.ReadAllText(filePath));
    }

    /// <summary>
    /// Write the configuration atom into {配置名}.json
    /// </summary>
    /// <param name="config">Configuration to be written</param>
    public static void Write(OneDragonFlowConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var json = JsonConvert.SerializeObject(config, Formatting.Indented);
        lock (WriteLock)
        {
            WriteAtomically(GetFilePath(config.Name), json);
        }
    }

    /// <summary>
    /// Only the cumulative number of boss defeat rewards in the file is updated, and the other fields keep the latest values ​​in the file.
    /// Avoid overwriting changes made by the user on the interface (or in other instances) while the task is running
    /// </summary>
    /// <param name="configName">Configuration name</param>
    /// <param name="count">New cumulative number of prize claims</param>
    public static void SaveAutoBossCompletedRunCount(string configName, int count)
    {
        lock (WriteLock)
        {
            var config = Load(configName);
            if (config is null)
            {
                return;
            }

            config.AutoBossCompletedRunCount = count;
            WriteAtomically(GetFilePath(configName), JsonConvert.SerializeObject(config, Formatting.Indented));
        }

        AutoBossCompletedRunCountSaved?.Invoke(configName, count);
    }

    /// <summary>
    /// Read the cumulative number of boss defeats and rewards received from the file
    /// </summary>
    /// <param name="configName">Configuration name</param>
    /// <param name="count">Read times</param>
    /// <returns> Returns true</returns> when the file exists and the content is valid
    public static bool TryReadAutoBossCompletedRunCount(string configName, out int count)
    {
        count = 0;
        try
        {
            var config = Load(configName);
            if (config is null)
            {
                return false;
            }

            count = config.AutoBossCompletedRunCount;
            return true;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// First write the temporary file, then atomically replace the target file
    /// </summary>
    /// <param name="filePath">Target file</param>
    /// <param name="json">File content</param>
    private static void WriteAtomically(string filePath, string json)
    {
        var directory = Path.GetDirectoryName(filePath)!;
        Directory.CreateDirectory(directory);
        var tempPath = Path.Combine(directory, $".{Path.GetFileName(filePath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(tempPath, json, Utf8WithoutBom);
            File.Move(tempPath, filePath, overwrite: true);
        }
        finally
        {
            File.Delete(tempPath);
        }
    }
}
