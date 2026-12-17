namespace BetterGenshinImpact.GameTask.AutoPathing.Suspend;

public interface ISuspendable
{
    void Suspend();         // Pause operation
    void Resume();          // Recovery operation
    bool IsSuspended { get; } // Is it in paused state?
}