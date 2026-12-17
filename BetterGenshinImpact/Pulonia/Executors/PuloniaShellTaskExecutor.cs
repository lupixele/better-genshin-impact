using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Pulonia.Executors;

/// <summary>
/// Run the Shell node as an independent child process, and end the owned process tree when canceled or timed out.
/// </summary>
public sealed class PuloniaShellTaskExecutor : IPuloniaTaskExecutor
{
    /// <summary>
    /// The maximum number of characters retained by a single standard output. After it is exceeded, it will continue to be emptied but will no longer occupy memory.
    /// </summary>
    private const int MaxCapturedCharacters = 64 * 1024;

    /// <inheritdoc />
    public IReadOnlyList<PuloniaTaskDefinition> Definitions { get; } = [new()
    {
        TaskType = "shell",
        DisplayName = "Shell",
        Description = "Starts an independent process; commands, parameters, and working directory are verified before creation.",
        DefaultParameters = new(PuloniaTaskCommonSettings.CreateDefaults("shell"))
        {
            ["file_name"] = "cmd.exe",
            ["arguments"] = new JArray("/d", "/c", "echo Pulonia Shell sample")
        },
        ParameterSchema = new JObject
        {
            ["type"] = "object",
            ["properties"] = new JObject(PuloniaTaskCommonSettings.CreateSchemaProperties("shell"))
            {
                ["file_name"] = new JObject { ["type"] = "string" },
                ["arguments"] = new JObject
                {
                    ["type"] = "array",
                    ["items"] = new JObject { ["type"] = "string" }
                },
                ["working_directory"] = new JObject { ["type"] = new JArray("string", "null") }
            },
            ["required"] = new JArray("file_name", "arguments"),
            ["additionalProperties"] = false
        },
        // The command, arguments, and working directory are task parameters; execution mode (skip, timeout, window, output) is inherited by the shared settings.
        SettingBindings = PuloniaSettingCatalog.CreateBindings(PuloniaSettingCatalog.ShellCategory)
    }];

    /// <inheritdoc />
    public async Task<PuloniaTaskOutcome> ExecuteAsync(PuloniaTaskPreparedTask task,
        PuloniaTaskExecutionContext context, CancellationToken ct)
    {
        var parameters = task.Parameters;
        // The execution mode is always from the parameters (shared settings), and the default value is the same as when the shell configuration was not enabled before the transformation.
        BetterGenshinImpact.Core.Config.ShellConfig? shellConfig = PuloniaTaskCommonSettings.FromParameters("shell", parameters).ShellConfig;
        ct.ThrowIfCancellationRequested();
        if (shellConfig?.Disable == true)
            return new PuloniaTaskOutcome(PuloniaTaskOutcomeKind.Skipped, "Shell task skipped by execution settings.");
        if (shellConfig?.Timeout > int.MaxValue / 1000)
            return PuloniaTaskOutcome.Failure("Shell timeout number of seconds is too large.");

        // The time limit is only increased when shell configuration is explicitly enabled; external cancellation and node policies still follow the same process cleanup path.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (shellConfig?.Timeout > 0)
            timeout.CancelAfter(TimeSpan.FromSeconds(shellConfig.Timeout));
        var executionToken = timeout.Token;
        var fileName = parameters.Value<string>("file_name");
        if (string.IsNullOrWhiteSpace(fileName))
            return PuloniaTaskOutcome.Failure("Shell file_name cannot be empty.");

        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            CreateNoWindow = shellConfig?.NoWindow ?? true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = ResolveWorkingDirectory(parameters.Value<string?>("working_directory"))
        };
        foreach (var argument in parameters["arguments"]?.Values<string>() ?? [])
            startInfo.ArgumentList.Add(argument);

        using var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        executionToken.ThrowIfCancellationRequested();
        try
        {
            if (!process.Start())
                return PuloniaTaskOutcome.Failure($"Shell process {fileName} failed to start.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or FileNotFoundException)
        {
            return PuloniaTaskOutcome.Failure($"Shell process {fileName} failed to start: {ex.Message}");
        }

        // The two outputs must be drained in parallel immediately after the process is started to prevent the child process from deadlocking due to the pipe buffer being full.
        var standardOutputTask = DrainAsync(process.StandardOutput);
        var standardErrorTask = DrainAsync(process.StandardError);
        try
        {
            await process.WaitForExitAsync(executionToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (executionToken.IsCancellationRequested)
        {
            // Cancellation does not mean process exit; the entire process tree created this time must be ended and exit confirmed before returning control to the coordinator.
            var killError = TryKillProcessTree(process);
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            await Task.WhenAll(standardOutputTask, standardErrorTask).ConfigureAwait(false);
            if (killError is not null)
                throw new InvalidOperationException("Ending the shell process tree failed, but the process is waiting for it to exit on its own:" + killError.Message, killError);
            ct.ThrowIfCancellationRequested();
            if (shellConfig?.Timeout > 0)
                return PuloniaTaskOutcome.Failure($"The Shell process has exceeded the time limit of {shellConfig.Timeout} seconds and the process has been terminated.");
            throw;
        }

        var output = await standardOutputTask.ConfigureAwait(false);
        var error = await standardErrorTask.ConfigureAwait(false);
        // Output switches control real-time logging; structured execution records still retain diagnostic information, and pipelines are always drained.
        if (shellConfig?.Output == true && process.ExitCode == 0 && !string.IsNullOrWhiteSpace(output.Text))
            TaskControl.Logger.LogInformation("Shell command output: {Output}", output.Text);
        var data = new JObject
        {
            ["exit_code"] = process.ExitCode,
            ["standard_output"] = output.Text,
            ["standard_error"] = error.Text,
            ["standard_output_truncated"] = output.Truncated,
            ["standard_error_truncated"] = error.Truncated
        };
        return process.ExitCode == 0
            ? PuloniaTaskOutcome.Success($"The Shell process exits normally with exit code {process.ExitCode}.", data)
            : PuloniaTaskOutcome.Failure($"The Shell process exited abnormally with exit code {process.ExitCode}.", data);
    }

    /// <summary>
    /// Resolve the working directory; if not filled in, use the application base directory.
    /// </summary>
    private static string ResolveWorkingDirectory(string? configuredDirectory)
        => string.IsNullOrWhiteSpace(configuredDirectory)
            ? AppContext.BaseDirectory
            : Path.GetFullPath(configuredDirectory, AppContext.BaseDirectory);

    /// <summary>
    /// Try your best to end the process tree; no need to repeat the process when the process has exited naturally.
    /// </summary>
    private static Exception? TryKillProcessTree(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
            return null;
        }
        catch (InvalidOperationException)
        {
            // The process has exited after checking, and subsequent WaitForExitAsync will still confirm the final status.
            return null;
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            // The next request cannot be released early when the end fails; the caller will continue to wait for the process to exit on its own.
            return process.HasExited ? null : ex;
        }
    }

    /// <summary>
    /// Continuously drain an output stream, intercept only limited text and mark whether to truncate.
    /// </summary>
    private static async Task<CapturedText> DrainAsync(StreamReader reader)
    {
        var text = new StringBuilder();
        var buffer = new char[4096];
        var truncated = false;
        while (await reader.ReadAsync(buffer).ConfigureAwait(false) is var read && read > 0)
        {
            var remaining = MaxCapturedCharacters - text.Length;
            if (remaining > 0)
                text.Append(buffer, 0, Math.Min(remaining, read));
            if (read > remaining)
                truncated = true;
        }
        return new CapturedText(text.ToString(), truncated);
    }

    /// <summary>
    /// A limited capture of the output of a subprocess.
    /// </summary>
    private readonly record struct CapturedText(string Text, bool Truncated);
}
