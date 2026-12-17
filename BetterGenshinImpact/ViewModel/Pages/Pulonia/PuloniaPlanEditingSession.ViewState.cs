using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>Reading and delayed saving of the task tree expansion status; expansion or collapse does not modify the plan, does not enter undo, and does not trigger plan saving. </summary>
public partial class PuloniaPlanEditingSession
{
    /// <summary> Anti-bounce delay waiting to be written to the expanded state; only the last time is written for continuous expansion or collapse. </summary>
    private CancellationTokenSource? _viewStateSaveDelay;

    /// <summary>Read the expansion status; fall back to full expansion when the file is damaged or unreadable, and does not prevent plan loading. </summary>
    private async Task<PuloniaTaskPlanViewState> LoadViewStateAsync()
    {
        try
        {
            return await _store.LoadPlanViewStateAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or PuloniaTaskValidationException or Newtonsoft.Json.JsonException)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            return new PuloniaTaskPlanViewState();
        }
    }

    /// <summary>Arrange disk writing after the document expansion status changes. </summary>
    private void OnDocumentViewStateChanged(object? sender, EventArgs e) => ScheduleViewStateSave();

    /// <summary>Rearrange expansion state saving to keep only the last request. </summary>
    private void ScheduleViewStateSave()
    {
        _viewStateSaveDelay?.Cancel();
        var cancellation = new CancellationTokenSource();
        _viewStateSaveDelay = cancellation;
        _ = SaveViewStateAfterDelayAsync(cancellation);
    }

    /// <summary>Wait for the anti-shake time and save all planned folding nodes in the session; failure only affects the expanded display the next time it is opened. </summary>
    private async Task SaveViewStateAfterDelayAsync(CancellationTokenSource cancellation)
    {
        try
        {
            await Task.Delay(AutoSaveDelayMilliseconds, cancellation.Token);
            var state = new PuloniaTaskPlanViewState();
            foreach (var document in AllDocuments.Where(document => !document.IsDeleted))
            {
                var collapsed = document.GetCollapsedNodeIds();
                if (collapsed.Count > 0)
                    state.CollapsedTaskIds[document.Id] = collapsed.ToList();
            }
            await _store.SavePlanViewStateAsync(state);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // The new expansion operation has been rescheduled for saving.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PuloniaTaskValidationException)
        {
            ReportStatus("The expanded state of the task could not be saved, and it may be fully expanded the next time it is opened:" + ex.Message);
        }
        finally
        {
            if (ReferenceEquals(_viewStateSaveDelay, cancellation))
                _viewStateSaveDelay = null;
            cancellation.Dispose();
        }
    }
}
