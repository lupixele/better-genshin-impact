using BetterGenshinImpact.GameTask.Common.Resin;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterGenshinImpact.ViewModel.Resin;

/// <summary>Resin setting entrance, only replaces the entire value when the pop-up window is confirmed or external Reset is performed. </summary>
public partial class ResinUsageEntryViewModel : ObservableObject
{
    /// <summary>The task name in the title. </summary>
    private readonly string _taskName;
    /// <summary>Mission capabilities. </summary>
    private readonly ResinUsageCapability _capability;
    /// <summary>Pop-up service, allowed to be empty when displayed offline. </summary>
    private readonly IResinSettingsDialogs? _dialogs;
    /// The independent value held by the <summary>entry does not expose variable references to the outside world. </summary>
    private ResinUsage _value;

    /// <summary>Create an entry and copy the current value. </summary>
    public ResinUsageEntryViewModel(string taskName, ResinUsageCapability capability, ResinUsage value, IResinSettingsDialogs? dialogs)
    {
        _taskName = taskName;
        _capability = capability;
        _value = value.Clone();
        _dialogs = dialogs;
    }

    /// <summary>An independent copy of the current settings, the caller updates it as a whole through Reset or a pop-up window. </summary>
    public ResinUsage Value => _value.Clone();
    /// <summary>Card summary. </summary>
    public string Summary => ResinUsageText.Summary(_value, _capability);
    /// <summary>Invalid reason, null when legal. </summary>
    public string? Problem => _value.Validate(_capability);
    /// <summary>Whether to display a warning. </summary>
    public bool HasProblem => Problem is not null;
    /// <summary>Whether a service that can open pop-up windows has been injected. </summary>
    public bool CanEdit => _dialogs is not null;

    /// <summary>Open the draft pop-up window, and neither cancellation nor equal values ​​will notify the host to write back. </summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void Edit()
    {
        if (_dialogs?.EditResinUsage(_taskName, _capability, _value.Clone()) is { } value)
            Reset(value);
    }

    /// <summary>Receive new external values, and only notify the binding if the structures are different after copying. </summary>
    public void Reset(ResinUsage value)
    {
        if (_value == value) return;
        _value = value.Clone();
        OnPropertyChanged(nameof(Value));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(Problem));
        OnPropertyChanged(nameof(HasProblem));
    }
}
