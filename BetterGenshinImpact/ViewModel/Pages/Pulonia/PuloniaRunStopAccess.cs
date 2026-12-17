namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>
/// Can an unfinished run in the execution record be stopped from this instance (Overall Design 6.5: Each instance can only stop the run of this instance, and the master instance can also stop the runs issued by itself).
/// </summary>
public enum PuloniaRunStopAccess
{
    /// <summary>The running of this instance is stopped by the task service of this instance. </summary>
    Local,

    /// <summary>The main instance delivers it to the sub-instance, the connection runs normally, and the client requests the sub-instance to stop. </summary>
    Dispatched,

    /// <summary>The main instance is running, but the connection with the execution instance is disconnected and cannot be stopped remotely. </summary>
    Disconnected,

    /// <summary>Run operations submitted by other instances can only be stopped on the instance interface. </summary>
    OtherInstance
}
