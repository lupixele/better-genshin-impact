using System;
using System.Windows;
using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.ViewModel.SoloTaskSettings;
using Newtonsoft.Json.Linq;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.View.Windows;

/// <summary>The physical plan subtask sets the window frame, which is only responsible for the theme and modal results; the fields and verification are provided by the view model. </summary>
public partial class ResinPlanSubTaskSettingsWindow : FluentWindow
{
    /// <summary>Draft settings for the window. </summary>
    private readonly ResinPlanSubTaskSettingsViewModel _viewModel;

    /// <summary>Complete parameters after confirmation; null when canceling. </summary>
    public JObject? Result { get; private set; }

    /// <summary>Inject settings draft, using the same DataContext for title, description and card. </summary>
    /// <param name="viewModel">Set up draft. </param>
    public ResinPlanSubTaskSettingsWindow(ResinPlanSubTaskSettingsViewModel viewModel)
    {
        _viewModel = viewModel;
        DataContext = viewModel;
        InitializeComponent();
        SourceInitialized += OnSourceInitialized;
    }

    /// <summary> Follow the app theme to enable the system background. </summary>
    private void OnSourceInitialized(object? sender, EventArgs e) => WindowHelper.TryApplySystemBackdrop(this);

    /// <summary> Only after the input passes the verification will it be closed and return OK. </summary>
    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.TryBuild() is { } result)
        {
            Result = result;
            DialogResult = true;
        }
    }

    /// <summary>Cancel or Esc to discard the entire draft. </summary>
    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
