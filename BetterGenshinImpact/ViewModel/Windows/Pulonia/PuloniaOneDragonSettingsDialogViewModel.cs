using System;
using BetterGenshinImpact.ViewModel.Pages.Pulonia;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Windows.Pulonia;

/// <summary>
/// The view model of the one-stop "Advanced Settings" window: only serves one checklist step selected when opening, the advanced editing status is calculated on demand, and modifications are written to the shared document immediately.
/// </summary>
public partial class PuloniaOneDragonSettingsDialogViewModel : ObservableObject, IDisposable
{
    /// <summary>Edit session, providing commands to update resources and set plans. </summary>
    public PuloniaPlanEditingSession Session { get; }

    /// <summary>The edited checklist step. </summary>
    public PuloniaTaskNodeViewModel Node { get; }

    /// The one-stop configuration to which step <summary> belongs. </summary>
    public PuloniaTaskPlanDocumentViewModel Document => Node.Document;

    /// <summary>The shared setting entrance, original parameters, strategies, sources and valid parameter sources only exist while this window is open. </summary>
    public PuloniaTaskNodeAdvancedSettingsViewModel Advanced { get; }

    /// <summary> Creates an advanced settings window state for the specified step. </summary>
    /// <param name="session">Edit session. </param>
    /// <param name="node">The edited checklist step. </param>
    /// <param name="dialogs">Shared settings and solution window entrance; when empty, the shared settings entrance is unavailable. </param>
    public PuloniaOneDragonSettingsDialogViewModel(PuloniaPlanEditingSession session, PuloniaTaskNodeViewModel node,
        IPuloniaTaskSettingsDialogs? dialogs = null)
    {
        Session = session;
        Node = node;
        Advanced = new PuloniaTaskNodeAdvancedSettingsViewModel(node.Document, node, dialogs, session);
    }

    /// <summary>Release document subscriptions for advanced settings when the window is closed. </summary>
    public void Dispose() => Advanced.Dispose();
}
