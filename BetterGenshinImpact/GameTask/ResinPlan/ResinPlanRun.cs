using System;

namespace BetterGenshinImpact.GameTask.ResinPlan;

/// <summary>
/// The memory state of a physical plan run: result data, last resin read, and points spent. It only exists in this run and will not be deleted.
/// </summary>
internal sealed class ResinPlanRun
{
    /// <summary>The result data and stage records of this run are appended in the order of execution. </summary>
    public ResinPlanData Data { get; } = new();

    /// <summary>The last resin holding amount read; null if it has not been read yet. </summary>
    public ResinPlanStock? Stock { get; private set; }

    /// <summary>The holding amount has changed after the execution of the subtask and needs to be read again before the next phase starts. </summary>
    public bool StockStale { get; private set; } = true;

    /// <summary>Budget remaining; null for all modes. </summary>
    public int? Remaining => ResinPlanBudget.Remaining(Data.Budget.MaxResin, Data.Budget.SpentPoints);

    /// <summary>Establish running status. </summary>
    /// <param name="maxResin">The most points consumed this time; 0 means all. </param>
    public ResinPlanRun(int maxResin) => Data.Budget.MaxResin = Math.Max(0, maxResin);

    /// <summary>The holding amount at the beginning of the record. </summary>
    /// <param name="stock">The holding amount read at the beginning. </param>
    public void Start(ResinPlanStock stock)
    {
        Data.Budget.StartOriginal = stock.Original;
        Data.Budget.StartCondensed = stock.Condensed;
        UpdateStock(stock);
    }

    /// <summary>Saves the latest read holding amount. </summary>
    /// <param name="stock">Holdings. </param>
    public void UpdateStock(ResinPlanStock stock)
    {
        Stock = stock;
        StockStale = false;
    }

    /// The <summary> subtask is about to be executed, and subsequent holdings need to be read again. </summary>
    public void MarkStockStale() => StockStale = true;

    /// <summary>Append a stage record. </summary>
    /// <param name="stage"> stage. </param>
    /// <param name="name">Stage Chinese name. </param>
    /// <param name="taskId">The subtask identifier called. </param>
    /// <param name="target">Object of this step. </param>
    /// <returns>New stage record, the default result is skipped. </returns>
    public ResinPlanStep AddStep(ResinPlanStage stage, string name, string taskId, string target)
    {
        var step = new ResinPlanStep { Stage = stage, Name = name, TaskId = taskId, Target = target };
        Data.Steps.Add(step);
        return step;
    }

    /// <summary>The consumption and synthesis copies of the executed phase are included in the total. </summary>
    /// <param name="step">Executed stage. </param>
    public void Complete(ResinPlanStep step)
    {
        Data.Budget.SpentPoints += ResinPlanBudget.Points(step.Resin);
        if (step.CraftedCount is { } crafted)
        {
            Data.Budget.CraftedCondensed += crafted;
        }
    }
}
