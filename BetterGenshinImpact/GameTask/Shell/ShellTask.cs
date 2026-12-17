using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;
using Microsoft.Extensions.Logging;
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace BetterGenshinImpact.GameTask.Shell;

/// <summary>
/// Tasks to execute shell commands
/// </summary>
/// <param name="runtime">The running environment used for this operation. After the command is executed, its game window will be activated</param>
public class ShellTask(GameRuntime runtime) : ISoloTask<ShellTaskParam, NoData>
{
    /// <summary>
    /// Reason code: Shell task is disabled.
    /// </summary>
    public const string DisabledReason = "shell_disabled";

    /// <summary>
    /// Reason code: The Shell command did not complete execution within the timeout period.
    /// </summary>
    public const string TimeoutReason = "shell_timeout";

    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime = runtime;

    /// <summary>
    /// Execute shell commands.
    /// </summary>
    /// <param name="param">Shell task parameters</param>
    /// <param name="ct">Cancel token, throw OperationCanceledException</param> when canceling
    /// <returns>Returns Skipped when disabled; returns Failed when the command is empty or times out; returns Success when the command is completed; returns Unverified when not waiting. </returns>
    public async Task<SoloTaskResult<NoData>> RunAsync(ShellTaskParam param, CancellationToken ct)
    {
        if (param.Disable)
        {
            TaskControl.Logger.LogWarning("Unable to execute Shell: Shell task is disabled");
            return SoloTaskResult.Skipped(DisabledReason, "Shell tasks are disabled");
        }

        if (string.IsNullOrEmpty(param.Command))
        {
            TaskControl.Logger.LogWarning("Unable to execute Shell: Shell is empty");
            return SoloTaskResult.Failed(SoloTaskReasons.InvalidParameter, "Shell is empty");
        }

        // When canceled, it is thrown directly upward and the command is no longer started.
        ct.ThrowIfCancellationRequested();

        TaskControl.Logger.LogInformation("Execute shell:{Shell}, timeout is {Wait} seconds", param.Command, param.TimeoutSeconds);

        // When timeout is greater than 0, wait for the command to end, timeout cancellation or task cancellation; when less than or equal to 0, do not wait or obtain output, just start the shell and return
        var waitForExit = param.TimeoutSeconds > 0;
        using var timeoutSignal = waitForExit
            ? new CancellationTokenSource(TimeSpan.FromSeconds(param.TimeoutSeconds))
            : null;
        using var linkedSignal = timeoutSignal != null
            ? CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutSignal.Token)
            : null;
        var mixedToken = linkedSignal?.Token ?? ct;

        ShellExecutionRecord result;
        try
        {
            result = await StartAndInject(param, waitForExit, mixedToken);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && timeoutSignal is { IsCancellationRequested: true })
        {
            // Only cancellations caused by timeout will turn into failure results; when the task itself is canceled, it will continue to be thrown upward.
            TaskControl.Logger.LogError("shell {Shell} execution timeout", param.Command);
            return SoloTaskResult.Failed(TimeoutReason, $"shell {param.Command} execution timeout");
        }
        catch (OperationCanceledException)
        {
            TaskControl.Logger.LogError("shell {Shell} canceled", param.Command);
            throw;
        }

        if (result.End)
        {
            if (param.Output && result.HasOutput)
            {
                TaskControl.Logger.LogInformation("shell {End} ends, output: {Output}", result.Shell, result.Output);
                return SoloTaskResult.Success($"shell {param.Command} ends");
            }

            TaskControl.Logger.LogInformation("shell {End} ends", param.Command);
        }

        _runtime.Window.Activate();

        // Confirm that the process has exited to be considered successful; if you do not wait or exit without confirmation, you can only return unconfirmed.
        if (result.End)
        {
            return SoloTaskResult.Success($"shell {param.Command} ends");
        }

        return SoloTaskResult.Unverified(waitForExit
            ? $"shell {param.Command} Unconfirmed execution completion"
            : $"shell {param.Command} has been started and is not waiting for execution to end.");
    }

    /// <summary>
    /// Start cmd and inject the command to be executed
    /// </summary>
    /// <param name="param">Task parameter</param>
    /// <param name="waitForExit">Whether to wait until execution ends</param>
    /// <param name="ct">CancellationToken</param>
    private static async Task<ShellExecutionRecord> StartAndInject(ShellTaskParam param, bool waitForExit,
        CancellationToken ct)
    {
        using var cmd = new Process();
        cmd.StartInfo = BuildStartInfo(param);
        cmd.Start();
        await cmd.StandardInput.WriteLineAsync(param.Command.AsMemory(), ct);
        await cmd.StandardInput.FlushAsync(ct);
        cmd.StandardInput.Close();
        if (!waitForExit)
        {
            return new ShellExecutionRecord(false, "", "");
        }

        var outputShell = "";
        var outputText = "";
        await cmd.WaitForExitAsync(ct);
        if (param.Output)
        {
            outputShell = await cmd.StandardOutput.ReadLineAsync(ct) ?? "";
            outputText = await cmd.StandardOutput.ReadToEndAsync(ct);
        }

        if (cmd.HasExited)
        {
            return new ShellExecutionRecord(true, outputShell, outputText);
        }

        cmd.Kill();
        return new ShellExecutionRecord(false, outputShell, outputText);
    }

    private static ProcessStartInfo BuildStartInfo(ShellTaskParam param)
    {
        return new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = "/k @echo off",
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            CreateNoWindow = param.NoWindow,
            UseShellExecute = false
        };
    }

    /// <summary>
    /// Shell execution record
    /// </summary>
    /// Is <param name="End"> the record after the end? </param>
    /// <param name="Shell">Execute the output Shell</param>
    /// <param name="Output">Shell output content</param>
    private record ShellExecutionRecord(bool End, string Shell, string Output)
    {
        public bool HasOutput => !string.IsNullOrEmpty(Output) || !string.IsNullOrEmpty(Shell);
    }
}
