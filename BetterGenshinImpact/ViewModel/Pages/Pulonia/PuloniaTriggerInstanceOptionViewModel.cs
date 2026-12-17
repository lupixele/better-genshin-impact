using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>
/// One of the "Execution Instances" in the scheduled trigger editing area (Coordinated Design 9.5): the main instance, desktop clone or established Yuanyuanshin instance, which does not need to be online.
/// You can select multiple options (checkboxes) when planning to follow the current account, and you can select only one (radio button) when planning to specify an account.
/// </summary>
public sealed partial class PuloniaTriggerInstanceOptionViewModel : ObservableObject
{
    /// <summary>Notify the editor after the selection changes, and it will handle the single selection and verification. </summary>
    private readonly Action<PuloniaTriggerInstanceOptionViewModel> _selectionChanged;

    /// <summary>Instance key. </summary>
    public string InstanceKey { get; }

    /// <summary>Instance display name, such as "Master Instance" and "Yun Yuanshen·Small A". </summary>
    public string InstanceName { get; }

    /// <summary> Whether to select as execution instance. </summary>
    [ObservableProperty] private bool _isSelected;

    /// <summary>Whether multiple selections are allowed; only one execution instance can be selected when planning to specify an account. </summary>
    [ObservableProperty] private bool _isMultiSelect = true;

    /// <summary>
    /// Build options.
    /// </summary>
    /// <param name="instanceKey">Instance Key</param>
    /// <param name="instanceName">Instance display name</param>
    /// <param name="selectionChanged">Select change callback</param>
    public PuloniaTriggerInstanceOptionViewModel(string instanceKey, string instanceName,
        Action<PuloniaTriggerInstanceOptionViewModel> selectionChanged)
    {
        InstanceKey = instanceKey;
        InstanceName = instanceName;
        _selectionChanged = selectionChanged;
    }

    /// <summary>Select changes and hand them over to the editor for processing. </summary>
    partial void OnIsSelectedChanged(bool value) => _selectionChanged(this);
}
