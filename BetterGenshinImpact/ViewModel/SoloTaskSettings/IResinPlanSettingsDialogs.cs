using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.SoloTaskSettings;

/// <summary>Physical plan subtask setting pop-up window entrance; implemented by the view layer, the caller only receives confirmed new parameters. </summary>
public interface IResinPlanSettingsDialogs
{
    /// <summary>Copy and edit the parameters of a subtask; fields determined by the physical plan are not displayed and retain their original values. </summary>
    /// <param name="spec">Subtask setting instructions. </param>
    /// <param name="parameters">The current parameters of the subtask. </param>
    /// <returns> Complete parameters after confirmation; returns null when cancelled. </returns>
    JObject? EditSubTask(ResinPlanSubTaskSpec spec, JObject parameters);
}
