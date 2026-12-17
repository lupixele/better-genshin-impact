using System;
using System.Windows;
using BetterGenshinImpact.Core.Script.Repositories;
using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.ViewModel.Windows.Pulonia;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.View.Windows.Pulonia;

/// <summary>Pulonia’s dedicated warehouse management window centrally manages the source references used by selectors. </summary>
public partial class PuloniaRepositoryManagerWindow : FluentWindow
{
    /// <summary>The management view model used by the window. </summary>
    public PuloniaRepositoryManagerViewModel ViewModel { get; }

    /// <summary>Establish binding and window life cycle events, and business commands are executed in the view model. </summary>
    public PuloniaRepositoryManagerWindow(PuloniaRepositoryManagementService service, string? repositoryId)
    {
        ViewModel = new PuloniaRepositoryManagerViewModel(service, repositoryId);
        DataContext = ViewModel;
        InitializeComponent();
        SourceInitialized += (_, _) => WindowHelper.TryApplySystemBackdrop(this);
        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    /// <summary>Open from the add task entrance and return the stable warehouse identity selected when closing. </summary>
    public static string? Show(ScriptRepositoryStore repositories, string? repositoryId, Window? owner)
    {
        var window = new PuloniaRepositoryManagerWindow(new PuloniaRepositoryManagementService(repositories), repositoryId)
        { Owner = owner ?? Application.Current.MainWindow };
        window.ShowDialog();
        return window.ViewModel.SelectedRepositoryId;
    }

    /// <summary>Read the configuration after the window is presented, so that the initialization state is displayed before disk access. </summary>
    private async void OnLoaded(object sender, RoutedEventArgs args)
    {
        Loaded -= OnLoaded;
        await ViewModel.InitializeAsync();
    }

    /// <summary>Cancel the request and unsubscribe from the shared official configuration when closed. </summary>
    private void OnClosed(object? sender, EventArgs args)
    {
        ViewModel.Close();
        Loaded -= OnLoaded;
        Closed -= OnClosed;
    }
}
