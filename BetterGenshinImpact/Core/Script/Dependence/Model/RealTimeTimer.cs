using System;
using BetterGenshinImpact.Core.Script.Dependence.Model.TimerConfig;
using BetterGenshinImpact.GameTask.AutoSkip;
using BetterGenshinImpact.Helpers;

namespace BetterGenshinImpact.Core.Script.Dependence.Model;

/// <summary>
/// Real-time task trigger
/// </summary>
public class RealtimeTimer
{
    /// <summary>
    /// Real-time task trigger name
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// Real-time task trigger interval
    /// Default 50ms
    /// </summary>
    public int Interval { get; set; } = 50;

    /// <summary>
    /// Real-time task configuration
    /// </summary>
    public object? Config;

    public RealtimeTimer()
    {
    }

    public RealtimeTimer(string name)
    {
        Name = name;
    }

    public RealtimeTimer(string name, dynamic config)
    {
        Name = name;
        if (Name == "AutoPick")
        {
            Config = ScriptObjectConverter.ConvertTo<AutoPickExternalConfig>(config);
        }
        else if (Name == "AutoSkip")
        {
            if (config is AutoSkipConfig)
            {
                Config = config;
            }
            else 
            {
                throw new ArgumentException("The configuration parameters of AutoSkip need to be of AutoSkipConfig type");
            }
        }
    }
}
