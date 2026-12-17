using System.Linq;
using System.Windows;
using BetterGenshinImpact.Core.Script.Settings;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.Service.Interface;
using BetterGenshinImpact.View.Controls;
using BetterGenshinImpact.ViewModel.Pages.Pulonia;
using BetterGenshinImpact.ViewModel.Windows.Pulonia;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.View.Windows.Pulonia;

/// <summary>
/// Share settings, setting plans, route CD, run preview and JS script setting windows; create windows in the view layer and read the software configuration, and return the results to the view model for submission.
/// </summary>
public sealed class PuloniaTaskSettingsDialogs : IPuloniaTaskSettingsDialogs
{
    /// <summary>Software configuration; "Create solution from global configuration" needs to read the current global configuration. </summary>
    private readonly IConfigService _configService;

    /// <summary>Inject software configuration service. </summary>
    /// <param name="configService">Configuration service. </param>
    public PuloniaTaskSettingsDialogs(IConfigService configService) => _configService = configService;

    /// <inheritdoc />
    public void EditSharedSettings(PuloniaSharedSettingsEditorViewModel editor)
    {
        var window = new PuloniaSharedSettingsWindow(editor) { Owner = GetOwner() };
        try
        {
            window.ShowDialog();
        }
        finally
        {
            editor.Dispose();
        }
    }

    /// <inheritdoc />
    public void ManageProfiles(PuloniaPlanEditingSession session, string? selectProfileId)
    {
        // The global configuration is only read once and copied when the user clicks "Create from global configuration". Subsequent modifications to the global configuration will not affect the solution.
        var manager = new PuloniaSettingsProfileManagerViewModel(session, this,
            () => PuloniaLegacySettingsConverter.FromGlobalConfig(_configService.Get()), selectProfileId);
        var window = new PuloniaSettingsProfileManagerWindow(manager) { Owner = GetOwner() };
        try
        {
            window.ShowDialog();
        }
        finally
        {
            manager.Dispose();
        }
    }

    /// <inheritdoc />
    public PuloniaTaskSettingsDialogResult? EditRouteCooldown(PuloniaRouteCooldownViewModel draft, bool isLeaf)
    {
        var restore = false;
        PromptDialog? dialog = null;
        var config = new PromptDialogConfig
        {
            ShowLeftButton = true,
            LeftButtonText = "Restore inheritance",
            LeftButtonClick = (_, _) => { restore = true; dialog!.DialogResult = true; }
        };
        dialog = new PromptDialog(isLeaf ? "The time is only recorded after the entire route is successfully executed; modifying the rules will recalculate the existing CD according to the new rules."
                : "This configuration is inherited by the subordinate map tracking task as a whole, and subtasks can be overridden individually.",
            "Route CD", new PuloniaRouteCooldownView { DataContext = draft }, null, config)
        {
            Owner = GetOwner(),
            Width = 580, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        return dialog.ShowDialog() == true ? new PuloniaTaskSettingsDialogResult(null, restore) : null;
    }

    /// <inheritdoc />
    public bool ShowRunPreview(PuloniaTaskRunPreviewViewModel viewModel)
    {
        var window = new PuloniaTaskRunPreviewWindow(viewModel) { Owner = GetOwner() };
        window.ShowDialog();
        return viewModel.StartRequested;
    }

    /// <inheritdoc />
    public JObject? EditJavaScriptSettings(PuloniaJsScriptSettingsDialogViewModel viewModel)
        => PuloniaJsScriptSettingsDialog.Show(viewModel, GetOwner());

    /// <inheritdoc />
    public string? EditJavaScriptHtmlSettings(ScriptSettingsEditRequest request)
        => JsScriptHtmlSettingsWindow.Show(request, GetOwner());

    /// <summary> Make the currently active window the owner, causing the window to appear above the window that opens it. </summary>
    private static Window GetOwner()
        => Application.Current.Windows.OfType<Window>().FirstOrDefault(window => window.IsActive)
           ?? Application.Current.MainWindow;
}
