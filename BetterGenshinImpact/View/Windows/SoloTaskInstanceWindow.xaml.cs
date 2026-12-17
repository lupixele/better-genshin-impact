using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.GameTask.SoloTask.Execution;
using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.Service.Instance;
using BetterGenshinImpact.ViewModel.Windows;
using System;
using System.Threading.Tasks;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.View.Windows;

/// <summary>
/// Multi-instance independent task start and stop windows.
/// </summary>
public partial class SoloTaskInstanceWindow : FluentWindow
{
    /// <summary>
    /// The instance management ViewModel used by the window.
    /// </summary>
    public SoloTaskInstanceWindowViewModel ViewModel { get; }

    /// <summary>
    /// Create a modal instance management window.
    /// </summary>
    /// <param name="instanceService">Multi-instance connection and independent task operation service</param>
    /// <param name="registry">Independent task registry</param>
    /// <param name="taskId">Task ID to be managed</param>
    /// <param name="definitionFactory">Callback for collecting task parameters when starting for the first time</param>
    public SoloTaskInstanceWindow(
        InstanceService instanceService,
        SoloTaskRegistry registry,
        string taskId,
        Func<Task<SoloTaskStartDefinition?>> definitionFactory)
    {
        ViewModel = new SoloTaskInstanceWindowViewModel(instanceService, registry, taskId, definitionFactory);
        DataContext = ViewModel;
        InitializeComponent();
        SourceInitialized += (_, _) => WindowHelper.TryApplySystemBackdrop(this);
        // Tighten the default height according to the number of instances; when there are many instances, the list will be scrolled to avoid occupying an excessively large window.
        Height = Math.Clamp(218 + ViewModel.Instances.Count * 58, MinHeight, MaxHeight);
        ViewModel.CloseRequested += OnCloseRequested;
    }

    /// <summary>
    /// Receive the ViewModel's close request.
    /// </summary>
    private void OnCloseRequested(object? sender, EventArgs e)
    {
        Close();
    }

    /// <summary>
    /// Unsubscribe from the event and release the ViewModel when the window is closed.
    /// </summary>
    protected override void OnClosed(EventArgs e)
    {
        ViewModel.CloseRequested -= OnCloseRequested;
        ViewModel.Dispose();
        base.OnClosed(e);
    }
}
