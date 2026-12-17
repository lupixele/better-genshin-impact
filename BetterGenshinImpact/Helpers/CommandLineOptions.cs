using System;
using System.Collections.Generic;
using System.Linq;
using BetterGenshinImpact.Service.Instance;

namespace BetterGenshinImpact.Helpers;

/// <summary>
/// Command line parameters are parsed uniformly, parsed once at startup, and parsed results are queried everywhere.
/// </summary>
public class CommandLineOptions
{
    public const string InstanceArgument = "--instance";
    public const string InstanceNameArgument = "--instance-name";
    public const string RestartFromProcessIdArgument = "--restart-from-pid";

    private static CommandLineOptions? _instance;

    public static CommandLineOptions Instance => _instance ??= Parse(Environment.GetCommandLineArgs());

    public CommandLineAction Action { get; }
    /// <summary> Command line specifies the saved plan ID to run, does not accept paths or arbitrary JSON. </summary>
    public string? PuloniaPlanId { get; }
    /// <summary>Should it be handed over to the Pulonia kernel to prevent the old boot process from touching the game. </summary>
    public bool IsPuloniaAction => Action is CommandLineAction.PuloniaRun;

    /// <summary>
    /// The current instance type of BetterGI.
    /// </summary>
    public BetterGiInstanceType InstanceType { get; }

    /// <summary>
    /// Whether the instance type that can only be run as a client has been explicitly specified via the command line.
    /// </summary>
    public bool HasExplicitInstanceType { get; }

    /// <summary>
    /// Instance name (--instance-name) is only meaningful for web version instances and has not been verified.
    /// </summary>
    public string? InstanceName { get; }

    /// <summary>
    /// The old process ID that is replaced when the app is restarted.
    /// </summary>
    public int? RestartFromProcessId { get; }

    /// <summary>
    /// Optional configuration name when startingOneDragon (3rd parameter)
    /// </summary>
    public string? OneDragonConfigName { get; }

    /// <summary>
    /// List of group names passed in when --startGroups (from the 3rd parameter onwards)
    /// </summary>
    public string[] GroupNames { get; } = [];

    /// <summary>
    /// Is there a command line task parameter (startOneDragon/--startGroups/start)
    /// </summary>
    public bool HasTaskArgs => Action != CommandLineAction.None;

    /// <summary>
    /// Is it a command that requires the task to handle the game startup by itself?
    /// (One-stop and configuration groups start the game on demand by TaskRunner in their respective processes)
    /// </summary>
    public bool ShouldDeferGameStart => Action is CommandLineAction.StartOneDragon
        or CommandLineAction.StartGroups or CommandLineAction.PuloniaRun;

    private CommandLineOptions(
        CommandLineAction action,
        string? oneDragonConfigName = null,
        string[]? groupNames = null,
        BetterGiInstanceType instanceType = BetterGiInstanceType.Primary,
        bool hasExplicitInstanceType = false,
        int? restartFromProcessId = null,
        string? instanceName = null, string? puloniaPlanId = null)
    {
        Action = action;
        OneDragonConfigName = oneDragonConfigName;
        GroupNames = groupNames ?? [];
        InstanceType = instanceType;
        HasExplicitInstanceType = hasExplicitInstanceType;
        RestartFromProcessId = restartFromProcessId;
        InstanceName = instanceName;
        PuloniaPlanId = puloniaPlanId;
    }

    internal static CommandLineOptions Parse(string[] args)
    {
        var launchArgs = args.Skip(1).Select(x => x.Trim()).ToArray();
        var instanceType = BetterGiInstanceType.Primary;
        var hasExplicitInstanceType = false;
        int? restartFromProcessId = null;
        string? instanceName = null;
        var commandArgs = new List<string>();

        for (var index = 0; index < launchArgs.Length; index++)
        {
            var argument = launchArgs[index];
            if (argument.Equals(InstanceArgument, StringComparison.OrdinalIgnoreCase))
            {
                if (TryReadNext(launchArgs, ref index, out var instanceTypeValue))
                {
                    var parsedType = instanceTypeValue.ToLowerInvariant() switch
                    {
                        "childsession" => BetterGiInstanceType.ChildSession,
                        "webview" => BetterGiInstanceType.WebView,
                        _ => (BetterGiInstanceType?)null
                    };
                    if (parsedType is not null)
                    {
                        instanceType = parsedType.Value;
                        hasExplicitInstanceType = true;
                    }
                }
                continue;
            }

            if (argument.Equals(InstanceNameArgument, StringComparison.OrdinalIgnoreCase))
            {
                if (TryReadNext(launchArgs, ref index, out var instanceNameValue))
                {
                    instanceName = instanceNameValue;
                }
                continue;
            }

            if (argument.Equals(RestartFromProcessIdArgument, StringComparison.OrdinalIgnoreCase))
            {
                if (TryReadNext(launchArgs, ref index, out var processIdValue)
                    && int.TryParse(processIdValue, out var parsedProcessId)
                    && parsedProcessId > 0)
                {
                    restartFromProcessId = parsedProcessId;
                }
                continue;
            }

            commandArgs.Add(argument);
        }

        if (commandArgs.Count == 0)
        {
            return Create(CommandLineAction.None);
        }

        var arg1 = commandArgs[0];
        var extra = commandArgs.Skip(1).ToArray();
        if (arg1.Equals("--pulonia-run", StringComparison.OrdinalIgnoreCase))
        {
            if (extra.Length != 1)
                throw new ArgumentException("--pulonia-run requires and only accepts a plan ID.");
            Pulonia.Services.PuloniaTaskValidator.ValidateId(extra[0], "--pulonia-run");
            return Create(CommandLineAction.PuloniaRun, puloniaPlanId: extra[0]);
        }

        if (arg1.Contains("startOneDragon", StringComparison.OrdinalIgnoreCase))
        {
            return Create(
                CommandLineAction.StartOneDragon,
                oneDragonConfigName: extra.Length > 0 ? extra[0] : null);
        }

        if (arg1.Equals("--startGroups", StringComparison.OrdinalIgnoreCase))
        {
            return Create(
                CommandLineAction.StartGroups,
                groupNames: extra);
        }

        if (arg1.Contains("start", StringComparison.OrdinalIgnoreCase))
        {
            return Create(CommandLineAction.Start);
        }

        return Create(CommandLineAction.None);

        CommandLineOptions Create(
            CommandLineAction action,
            string? oneDragonConfigName = null,
            string[]? groupNames = null, string? puloniaPlanId = null)
        {
            return new CommandLineOptions(
                action,
                oneDragonConfigName,
                groupNames,
                instanceType,
                hasExplicitInstanceType,
                restartFromProcessId,
                instanceName, puloniaPlanId);
        }
    }

    private static bool TryReadNext(string[] args, ref int index, out string value)
    {
        if (index + 1 >= args.Length)
        {
            value = string.Empty;
            return false;
        }

        value = args[++index];
        return true;
    }
}

public enum CommandLineAction
{
    /// <summary>Double-click to start, no command line parameters </summary>
    None,

    /// <summary>Pure "start" — only starts the screenshot maker </summary>
    Start,

    /// <summary>startOneDragon — Start One Dragon </summary>
    StartOneDragon,

    /// <summary>--startGroups — Start scheduling group </summary>
    StartGroups,
    /// <summary> Manually submit a new run by plan ID. </summary>
    PuloniaRun,

}
