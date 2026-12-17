using System.Linq;
using BetterGenshinImpact.GameTask.Common.Resin;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.SoloTaskSettings;

/// <summary>
/// A draft card of a subtask in the physical plan settings page: participation switch, subtask parameters and summary.
/// Corresponding to the <c>{ "enabled": ..., "param": { ... } }</c> object in the physical plan parameters, it is written back as a whole when submitted.
/// </summary>
public sealed partial class ResinPlanSubTaskEntryViewModel : ObservableObject
{
    /// <summary>The entire subtask object when loading; null if missing. </summary>
    private readonly JObject? _original;

    /// <summary>Participation switch when loading. </summary>
    private readonly bool _originalEnabled;

    /// <summary>Subtask parameters when loading. </summary>
    private readonly JObject _originalParam;

    /// <summary> Optional subtask setting pop-up window; only summary is displayed in isolation environment. </summary>
    private readonly IResinPlanSettingsDialogs? _dialogs;

    /// <summary>Subtask setting instructions. </summary>
    public ResinPlanSubTaskSpec Spec { get; }

    /// <summary>Card title. </summary>
    public string DisplayName => Spec.DisplayName;

    /// <summary>Card Description. </summary>
    public string Description => Spec.Description;

    /// <summary> Whether to perform this task in the physical plan. </summary>
    [ObservableProperty] private bool _enabled;

    /// <summary>Draft of subtask parameters; replace the entire parameter after confirmation in the pop-up window. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    private JObject _param;

    /// <summary>Card Summary: Lists key settings that have been filled in. </summary>
    public string Summary
    {
        get
        {
            var parts = Spec.SummaryFields
                .Select(item => (item.Label, Value: Param[item.Field] is JValue { Value: not null } value ? value.ToString() : string.Empty))
                .Where(item => item.Value.Length > 0)
                .Select(item => $"{item.Label}：{item.Value}")
                .ToList();
            // When the resin usage is determined by the sub-task (boss), the summary will display the number of times at the same time, and the number of expeditions can be seen on the card.
            if (Spec.ReadResinUsage(Param) is { } resin && Spec.ResinCapability is { } capability)
            {
                parts.Add("Resin:" + ResinUsageText.Summary(resin, capability));
            }

            return parts.Count == 0 ? "Use default settings" : string.Join(" · ", parts);
        }
    }

    /// <summary>Whether it is possible to open the subtask setting pop-up window. </summary>
    public bool CanEdit => _dialogs is not null;

    /// <summary>Read the subtask object from the physical plan parameters. </summary>
    /// <param name="spec">Subtask setting instructions. </param>
    /// <param name="original">The current effective parameters of the physical strength plan. </param>
    /// <param name="defaultEnabled">Participation switch when parameter is missing. </param>
    /// <param name="dialogs">Optional subtask setting pop-up window. </param>
    public ResinPlanSubTaskEntryViewModel(ResinPlanSubTaskSpec spec, JObject original, bool defaultEnabled,
        IResinPlanSettingsDialogs? dialogs)
    {
        Spec = spec;
        _dialogs = dialogs;
        _original = original[spec.Key] as JObject;
        _originalEnabled = _original?["enabled"] is { Type: JTokenType.Boolean } enabled ? enabled.Value<bool>() : defaultEnabled;
        _originalParam = _original?["param"] as JObject ?? new JObject();
        _enabled = _originalEnabled;
        _param = (JObject)_originalParam.DeepClone();
    }

    /// <summary>Open the subtask setting pop-up window; after confirmation, only the draft of this page will be updated, and the submission is still the responsibility of the host. </summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void Edit()
    {
        if (_dialogs?.EditSubTask(Spec, Param) is { } edited)
        {
            Param = edited;
        }
    }

    /// <summary>When the switch or parameter changes relative to the loading time, the subtask object is written back as a whole and other fields in the object are retained. </summary>
    /// <param name="changes">Receive the changed object. </param>
    public void CollectChanges(JObject changes)
    {
        if (Enabled == _originalEnabled && JToken.DeepEquals(Param, _originalParam))
        {
            return;
        }

        var value = _original is null ? new JObject() : (JObject)_original.DeepClone();
        value["enabled"] = Enabled;
        value["param"] = Param.DeepClone();
        changes[Spec.Key] = value;
    }
}
