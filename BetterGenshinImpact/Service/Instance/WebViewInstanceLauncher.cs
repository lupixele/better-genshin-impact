using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Service.Interface;
using Microsoft.Extensions.Logging;
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;

namespace BetterGenshinImpact.Service.Instance;

/// <summary>
/// Start the Yuanyuanshin web version instance from the Primary: start another BetterGI process in the same Windows Session,
/// The parameters are <c>--instance webview --instance-name &lt;Instance name&gt; start</c>.
/// The new process inherits the permissions of the current process, registers to the Primary through the root pipe after startup, and automatically opens the host window to wait for binding.
/// </summary>
public sealed class WebViewInstanceLauncher(
    WebViewInstanceStore store,
    IConfigService configService,
    ILogger<WebViewInstanceLauncher> logger)
{
    /// <summary>
    /// Start the specified instance. The instance does not exist or has been thrown at runtime <see cref="InvalidOperationException"/>
    /// </summary>
    public void Launch(string name)
    {
        if (!WebViewInstanceStore.TryNormalizeName(name, out var normalized, out var error))
        {
            throw new ArgumentException(error, nameof(name));
        }

        if (!store.Exists(normalized))
        {
            throw new InvalidOperationException($"Instance '{normalized}' does not exist, please create a new one first");
        }

        if (WebViewInstanceStore.IsRunning(normalized))
        {
            throw new InvalidOperationException($"Instance '{normalized}' is already running");
        }

        // All instances share the same config.json. Before starting, the configuration changes that have not yet been placed in the anti-shake window are written.
        configService.Flush();

        var startInfo = CreateStartInfo(normalized);
        using var process = Process.Start(startInfo)
                            ?? throw new InvalidOperationException("Failed to start the web version instance process");
        logger.LogInformation("Yunshen web version instance '{Name}' has been started, process {ProcessId}", normalized, process.Id);
    }

    private static ProcessStartInfo CreateStartInfo(string name)
    {
        var processPath = Path.GetFullPath(Environment.ProcessPath
                                           ?? throw new InvalidOperationException("Unable to get BetterGI program path."));
        var startInfo = new ProcessStartInfo
        {
            FileName = processPath,
            WorkingDirectory = AppContext.BaseDirectory,
            UseShellExecute = false,
        };

        // When running through dotnet BetterGI.dll, the entry is changed to dotnet, and the entry assembly path is added before the parameter.
        if (string.Equals(Path.GetFileNameWithoutExtension(processPath), "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            var entryAssemblyPath = Assembly.GetEntryAssembly()?.Location;
            if (string.IsNullOrWhiteSpace(entryAssemblyPath))
            {
                throw new InvalidOperationException("Unable to obtain BetterGI entry assembly path.");
            }

            startInfo.ArgumentList.Add(Path.GetFullPath(entryAssemblyPath));
        }

        startInfo.ArgumentList.Add(CommandLineOptions.InstanceArgument);
        startInfo.ArgumentList.Add("webview");
        startInfo.ArgumentList.Add(CommandLineOptions.InstanceNameArgument);
        startInfo.ArgumentList.Add(name);
        startInfo.ArgumentList.Add("start");
        return startInfo;
    }
}
