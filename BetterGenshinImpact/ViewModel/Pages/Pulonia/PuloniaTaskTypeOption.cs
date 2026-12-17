namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>
/// The task type that can be selected when adding a leaf task.
/// </summary>
public sealed class PuloniaTaskTypeOption
{
    /// <summary>
    /// A persistent stable task type.
    /// </summary>
    public string TaskType { get; }

    /// <summary>
    /// User visible name.
    /// </summary>
    public string DisplayName { get; }

    /// <summary>
    /// Create a task type option.
    /// </summary>
    public PuloniaTaskTypeOption(string taskType, string displayName)
    {
        TaskType = taskType;
        DisplayName = displayName;
    }
}
