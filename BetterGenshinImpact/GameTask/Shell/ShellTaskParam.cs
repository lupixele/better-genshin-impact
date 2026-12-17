using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.Model;

namespace BetterGenshinImpact.GameTask.Shell;

/// <summary>
/// Shell task parameters
/// </summary>
public class ShellTaskParam : BaseTaskParam
{
    /// <summary>
    /// Create default parameters, the default value is consistent with the default value of <see cref="ShellConfig"/>
    /// </summary>
    public ShellTaskParam() : base(null)
    {
    }

    /// <summary>
    /// Whether to disable the Shell task. When disabled, the task will be skipped directly.
    /// </summary>
    public bool Disable { get; set; }

    /// <summary>
    /// command to execute
    /// </summary>
    public string Command { get; set; } = string.Empty;

    /// <summary>
    /// The longest time to wait for the command to return, in seconds; if it is less than or equal to 0, only the command will be started, without waiting or obtaining output.
    /// </summary>
    public int TimeoutSeconds { get; set; } = 60;

    /// <summary>
    /// Whether to hide the command execution window
    /// </summary>
    public bool NoWindow { get; set; } = true;

    /// <summary>
    /// Whether to print command execution output to log
    /// </summary>
    public bool Output { get; set; } = true;

    /// <summary>
    /// Create parameters by shell execution configuration
    /// </summary>
    /// <param name="command">Command to be executed</param>
    /// <param name="config">Shell execution configuration</param>
    /// <returns>Task parameters</returns>
    public static ShellTaskParam BuildFromConfig(string command, ShellConfig config)
    {
        return new ShellTaskParam
        {
            Command = command,
            TimeoutSeconds = config.Timeout,
            NoWindow = config.NoWindow,
            Output = config.Output,
            Disable = config.Disable
        };
    }
}
