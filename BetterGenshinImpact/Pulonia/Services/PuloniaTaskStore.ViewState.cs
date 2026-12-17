using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Pulonia.Models;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>Independent persistence of the expanded state of the task plan editor; does not overwrite plan revisions, nor enter running snapshots. </summary>
public sealed partial class PuloniaTaskStore
{
    /// <summary>The editor interface status file name at the same level as plan-order.json. </summary>
    private const string PlanViewStateFileName = "plan-view-state.json";

    /// <summary>The interface status allows the maximum number of records to be recorded and the maximum number of single plan nodes, which is consistent with the upper limit of the plan directory and plan nodes. </summary>
    private const int MaxViewStateEntries = 10000;

    /// <summary>
    /// Read the editor expansion status; return the empty status of all expansions when the file has not been created.
    /// When an existing file is damaged, an error is clearly reported, and the caller decides whether to fall back to full expansion.
    /// </summary>
    /// <param name="ct">Cancel token. </param>
    public async Task<PuloniaTaskPlanViewState> LoadPlanViewStateAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var json = await ReadIfExistsAsync(Path.Combine(RootDirectory, PlanViewStateFileName), ct).ConfigureAwait(false);
            if (json is null)
                return new PuloniaTaskPlanViewState();
            var state = PuloniaTaskJson.Read<PuloniaTaskPlanViewState>(json);
            ValidatePlanViewState(state);
            return state;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Save the editor expansion state; the last writer wins, failure only affects the expanded display the next time it is opened.
    /// </summary>
    /// <param name="state">Expanded state. </param>
    /// <param name="ct">Cancel token. </param>
    public async Task SavePlanViewStateAsync(PuloniaTaskPlanViewState state, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        ValidatePlanViewState(state);
        var json = PuloniaTaskJson.Write(state);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var writerLock = await AcquireWriterLockAsync(ct).ConfigureAwait(false);
            await WriteAtomicallyAsync(Path.Combine(RootDirectory, PlanViewStateFileName), json, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Verify the format version, quantity limit and ID format to avoid damaging metadata entering the editor. </summary>
    /// <param name="state">Expanded state. </param>
    private static void ValidatePlanViewState(PuloniaTaskPlanViewState state)
    {
        if (state.SchemaVersion != PuloniaTaskPlanViewState.CurrentSchemaVersion)
            throw new PuloniaTaskValidationException(PlanViewStateFileName, $"Editor status format version {state.SchemaVersion} is not supported.");
        if (state.CollapsedTaskIds is null || state.CollapsedTaskIds.Count > MaxViewStateEntries)
            throw new PuloniaTaskValidationException(PlanViewStateFileName, "The editor status is empty or exceeds the maximum number.");
        foreach (var (planId, taskIds) in state.CollapsedTaskIds)
        {
            PuloniaTaskValidator.ValidateId(planId, PlanViewStateFileName);
            if (taskIds is null || taskIds.Count > MaxViewStateEntries)
                throw new PuloniaTaskValidationException(PlanViewStateFileName, "The list of collapsed nodes is empty or exceeds the maximum number.");
            foreach (var taskId in taskIds)
                PuloniaTaskValidator.ValidateId(taskId, PlanViewStateFileName);
        }
    }
}
