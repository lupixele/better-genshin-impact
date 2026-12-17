using Microsoft.ClearScript;

namespace BetterGenshinImpact.Core.Script.Dependence.Model;

/// <summary>
/// Independent Tasks
/// </summary>
public class SoloTask
{
    /// <summary>
    /// Independent task name
    /// </summary>
    public string Name { get; set; }

    /// <summary>
    /// Independent task configuration
    /// </summary>
    public object? Config { get; set; }

    public SoloTask(string name)
    {
        Name = name;
    }

    public SoloTask(string name, ScriptObject config)
    {
        Name = name;
        Config = config;
    }
}
