namespace BetterGenshinImpact.Model;

/// <summary>
/// Instance basic information in the management window of Yuanyuanshen web version
/// </summary>
/// <param name="Name">Instance name</param>
/// <param name="IsRunning">Whether </param> is running when refreshing
public sealed record CloudWebInstanceItem(string Name, bool IsRunning)
{
    /// <summary>A short instance name containing the running status of the process. </summary>
    public string DisplayName => IsRunning ? $"{Name}(running)" : Name;
}
