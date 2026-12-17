using BetterGenshinImpact.GameTask.AutoPathing.Model.Enum;
using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace BetterGenshinImpact.GameTask.AutoPathing.Model;

/// <summary>
/// Path tracking task configuration class
/// </summary>
[Serializable]
public class PathingTaskConfig
{
    /// <summary>
    /// Real-time trigger configuration switch list
    /// </summary>
    public Dictionary<string, bool> RealtimeTriggers { get; set; } = new()
    {
        { "AutoPick", true },        // Auto Pickup
    };
}
