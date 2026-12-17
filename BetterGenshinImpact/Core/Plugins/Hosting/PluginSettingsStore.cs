using System;
using System.IO;
using System.Text;
using System.Text.Json;
using BetterGenshinImpact.Service;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Core.Plugins.Hosting;

/// <summary>
/// Implementation of <see cref="IPluginSettingsStore"/>: settings.json in the plug-in data directory.
/// </summary>
/// <param name="dataDirectory">Get the plug-in data directory and create the directory when calling it for the first time. </param>
/// <param name="logger">Plug-in log. </param>
internal sealed class PluginSettingsStore(Func<string> dataDirectory, ILogger logger) : IPluginSettingsStore
{
    /// <summary>
    /// Set the file name.
    /// </summary>
    private const string FileName = "settings.json";

    /// <summary>
    /// UTF-8 has no BOM.
    /// </summary>
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    /// <summary>
    /// Serialize reads and writes from the same plugin.
    /// </summary>
    private readonly object _lock = new();

    /// <inheritdoc />
    public T Load<T>() where T : class, new()
    {
        lock (_lock)
        {
            var path = Path.Combine(dataDirectory(), FileName);
            if (!File.Exists(path))
            {
                return new T();
            }

            try
            {
                return JsonSerializer.Deserialize<T>(File.ReadAllText(path, Utf8NoBom), ConfigService.JsonOptions) ?? new T();
            }
            catch (JsonException e)
            {
                // Keep a copy of the damaged file for easy troubleshooting, and then continue with the default settings.
                logger.LogWarning(e, "The plug-in settings file is damaged and has been backed up as {Backup} with default settings.", path + ".bak");
                File.Copy(path, path + ".bak", overwrite: true);
                return new T();
            }
        }
    }

    /// <inheritdoc />
    public void Save<T>(T settings) where T : class
    {
        ArgumentNullException.ThrowIfNull(settings);
        var json = JsonSerializer.Serialize(settings, ConfigService.JsonOptions);
        lock (_lock)
        {
            var directory = dataDirectory();
            var path = Path.Combine(directory, FileName);
            // Bring the process ID and GUID to prevent multiple instances from stepping on the same temporary file.
            var tempFile = Path.Combine(directory, $"{FileName}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp");
            try
            {
                File.WriteAllText(tempFile, json, Utf8NoBom);
                // Same volume as rename, replacement is atomic
                File.Move(tempFile, path, overwrite: true);
            }
            finally
            {
                if (File.Exists(tempFile))
                {
                    File.Delete(tempFile);
                }
            }
        }
    }
}
