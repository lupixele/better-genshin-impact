using System;
using BetterGenshinImpact.GameTask.AutoDomain;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Pages.View;

/// <summary>
/// The "secret realm source" of the automatic secret realm: split the domain_name into two mutually exclusive options: "Follow the training plan" and "Specify the secret realm".
/// The storage format remains unchanged: when following the training plan, domain_name is <see cref="AutoDomainTask.TrainingGuideOption"/>, and when specifying a secret realm, it is the name of the secret realm (empty means not selected).
/// The last designated secret realm will be remembered while this object exists, and will be restored when switching back to the "designated secret realm".
/// </summary>
public class DomainSourceViewModel : ObservableObject
{
    /// <summary>Read the currently saved secret realm name. </summary>
    private readonly Func<string?> _getDomainName;

    /// <summary>Write the name of the secret realm. </summary>
    private readonly Action<string> _setDomainName;

    /// <summary>The name of the last secret realm specified; restored when switching back to "Specified Secret Realm". If not specified, it will be an empty string. </summary>
    private string _lastManualDomainName = string.Empty;

    /// <summary>Establish the source of the secret realm; the secret realm name is saved by the host, and the host calls <see cref="Refresh"/> after the secret realm name changes. </summary>
    /// <param name="getDomainName">Read the current secret realm name. </param>
    /// <param name="setDomainName">Write the name of the secret realm. </param>
    public DomainSourceViewModel(Func<string?> getDomainName, Action<string> setDomainName)
    {
        _getDomainName = getDomainName;
        _setDomainName = setDomainName;
        Remember();
    }

    /// <summary>
    /// Whether to follow the training plan. Only handle selected: The radio button will write back false when another item in the same group is selected, ignoring it to avoid overwriting the secret name.
    /// </summary>
    public bool IsTrainingPlan
    {
        get => IsTrainingPlanValue(_getDomainName());
        set
        {
            if (!value || IsTrainingPlan) return;
            Remember();
            _setDomainName(AutoDomainTask.TrainingGuideOption);
            Refresh();
        }
    }

    /// <summary>Whether to specify the secret realm; when selected, the last designated secret realm will be restored. Same as <see cref="IsTrainingPlan"/> only handles selections. </summary>
    public bool IsManualDomain
    {
        get => !IsTrainingPlan;
        set
        {
            if (!value || !IsTrainingPlan) return;
            _setDomainName(_lastManualDomainName);
            Refresh();
        }
    }

    /// <summary>Refresh the two options after the secret realm name changes, and remember the newly designated secret realm. </summary>
    public void Refresh()
    {
        Remember();
        OnPropertyChanged(nameof(IsTrainingPlan));
        OnPropertyChanged(nameof(IsManualDomain));
    }

    /// <summary>Determine whether the saved secret realm name indicates following the training plan. </summary>
    /// <param name="domainName">The name of the saved secret. </param>
    /// <returns>Return true when following the training plan. </returns>
    public static bool IsTrainingPlanValue(string? domainName) => domainName == AutoDomainTask.TrainingGuideOption;

    /// <summary>Remember the name of the secret realm (including unselected one) when it is currently a designated secret realm, and restore it to its original state when switching back. </summary>
    private void Remember()
    {
        var name = _getDomainName();
        if (!IsTrainingPlanValue(name))
            _lastManualDomainName = name ?? string.Empty;
    }
}
