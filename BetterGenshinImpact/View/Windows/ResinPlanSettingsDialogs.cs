using System.Linq;
using System.Windows;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.ViewModel.Resin;
using BetterGenshinImpact.ViewModel.SoloTaskSettings;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.View.Windows;

/// <summary>The view layer entrance of the physical plan subtask setting pop-up window; generate Schema according to the parameter type in the registry, and cancellation will not return to the draft. </summary>
/// <param name="registry">Independent task registry, providing subtask parameter types. </param>
/// <param name="resinDialogs"> Resin setting pop-up window for nested fields. </param>
public sealed class ResinPlanSettingsDialogs(SoloTaskRegistry registry, IResinSettingsDialogs resinDialogs) : IResinPlanSettingsDialogs
{
    /// <inheritdoc />
    public JObject? EditSubTask(ResinPlanSubTaskSpec spec, JObject parameters)
    {
        var schema = PuloniaSoloTaskSchema.Create(registry.Get(spec.TaskId).ParamType);
        var viewModel = new ResinPlanSubTaskSettingsViewModel(spec, schema, parameters, resinDialogs);
        var window = new ResinPlanSubTaskSettingsWindow(viewModel) { Owner = GetOwner() };
        return window.ShowDialog() == true ? window.Result : null;
    }

    /// <summary>Prioritize the active window so that the pop-up window is displayed above the window that opens the entrance. </summary>
    private static Window? GetOwner()
        => Application.Current?.Windows.OfType<Window>().FirstOrDefault(window => window.IsActive)
           ?? Application.Current?.MainWindow;
}
