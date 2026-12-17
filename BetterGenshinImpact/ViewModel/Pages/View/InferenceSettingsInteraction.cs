using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using BetterGenshinImpact.Core.Recognition.ONNX;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.View.Windows;

namespace BetterGenshinImpact.ViewModel.Pages.View;

public interface IInferenceSettingsInteraction
{
    Task<bool> ConfirmDownloadAsync(IReadOnlyList<RuntimeDownloadPackage> packages, bool dependencies);
    Task<bool> ConfirmRestartAsync(string pending, string validationHint, string currentEngine, bool interruptsTask);
    void Restart();
}

/// <summary>The settings page interaction is separated from the installation and verification process, and the test does not open the window or restart the program. </summary>
public sealed class InferenceSettingsInteraction : IInferenceSettingsInteraction
{
    public async Task<bool> ConfirmDownloadAsync(IReadOnlyList<RuntimeDownloadPackage> packages, bool dependencies)
    {
        var components = string.Join("\n", packages.Select(p => $"• {p.Name}：{p.DownloadBytes / 1048576d:F0} MB"));
        var required = packages.Sum(p => p.DownloadBytes + p.InstalledBytes) / 1073741824d;
        return await ThemedMessageBox.ShowAsync($"{components}\n\nEstimated download:{packages.Sum(p => p.DownloadBytes) / 1048576d:F0}MB\nEstimated space required (including temporary storage): Max.{required:F1}GB\n has been downloaded and can be re-uploaded; the installation will not automatically switch the engine. \nDownload?",
            dependencies ? "Complete supporting dependencies" : "Download runtime library", MessageBoxButton.YesNo,
            ThemedMessageBox.MessageBoxIcon.Question) == MessageBoxResult.Yes;
    }

    public async Task<bool> ConfirmRestartAsync(string pending, string validationHint, string currentEngine, bool interruptsTask)
    {
        var warning = interruptsTask ? "The current task will be interrupted. \n" : "";
        return await ThemedMessageBox.ShowAsync($"{warning}Settings saved: {pending}\nRestart the software now? \n{validationHint}\nSelect “No” to restart later, and the current process will continue to use {currentEngine}.",
            "Inference settings", MessageBoxButton.YesNo, ThemedMessageBox.MessageBoxIcon.Question) == MessageBoxResult.Yes;
    }

    public void Restart() => SystemControl.RestartApplication([], graceful: true);
}
