using BetterGenshinImpact.Pulonia.Executors;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.Service;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.UnitTest.Pulonia;

/// <summary>The plan defaults to unlimited time and explicit running of the budget regression, without access to the game or UI. </summary>
public sealed class PuloniaTaskRunBudgetTests : IDisposable
{
    /// <summary>Exclusive status and history directory for each test. </summary>
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "bgi-" + BetterGenshinImpact.Helpers.ShortId.Create(null, 8));

    /// <summary>New requests and default JSON are not time-limited, and explicit numerical budgets maintain the original semantics. </summary>
    [Fact]
    public void DefaultsAndJson_KeepUnlimitedAndExplicitBudgetsDistinct()
    {
        Assert.Null(new PuloniaTaskRequest().TimeoutSeconds);
        Assert.Null(PuloniaTaskJson.Read<PuloniaTaskRequest>("{\"plan_id\":\"test\"}").TimeoutSeconds);
        var request = PuloniaTaskJson.Read<PuloniaTaskRequest>("{\"plan_id\":\"test\",\"timeout_seconds\":600}");
        Assert.Equal(600, PuloniaTaskJson.Read<PuloniaTaskRequest>(PuloniaTaskJson.Write(request)).TimeoutSeconds);
        var unlimited = PuloniaTaskJson.Read<PuloniaTaskRequest>(PuloniaTaskJson.Write(new PuloniaTaskRequest { PlanId = "test" }));
        Assert.Null(unlimited.TimeoutSeconds);
    }

    /// <summary>By default, there is no time limit and can still be actively stopped, and the explicit total budget can still be timed out; both have completed cleaning and archived the final status. </summary>
    [Theory]
    [InlineData(null, PuloniaTaskRunStatus.Cancelled)]
    [InlineData(1d, PuloniaTaskRunStatus.TimedOut)]
    public async Task RunBudget_KeepsUserStopAndExplicitTimeout(double? budget, PuloniaTaskRunStatus expected)
    {
        using var store = new PuloniaTaskStore(_directory);
        var registry = new PuloniaCSharpTaskRegistry();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cleaned = false;
        registry.Register("test.wait", async (_, _, ct) =>
        {
            entered.TrySetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, ct);
                return PuloniaTaskOutcome.Success("不应自然结束");
            }
            finally { cleaned = true; }
        });
        await using var service = CreateService(store, registry);
        var plan = await store.SavePlanAsync(new PuloniaTaskPlan { Name = "停止与超时", RootTask = new PuloniaTask
        { Name = "根", Children = [new PuloniaTask { Name = "等待", TaskType = "csharp", Parameters = new JObject { ["operation"] = "test.wait" } }] } });
        var id = await service.EnqueueAsync(new PuloniaTaskRequest { PlanId = plan.Id, TimeoutSeconds = budget });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        if (budget is null) await service.CancelAsync(id).WaitAsync(TimeSpan.FromSeconds(15));
        var run = await service.WaitForCompletionAsync(id).WaitAsync(TimeSpan.FromSeconds(15));
        Assert.True(cleaned);
        Assert.Equal(expected, run.Status);
        var archived = Assert.Single(await store.ListHistoryAsync());
        Assert.Equal(expected, archived.Status);
        Assert.Equal(budget, archived.Request.TimeoutSeconds);
    }

    /// <summary> can only be represented by null without time limit, and explicit budget verification cannot be bypassed by zero, negative or infinite values. </summary>
    [Theory]
    [InlineData(0d)]
    [InlineData(-1d)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(604801d)]
    public async Task ExplicitInvalidBudgets_AreRejected(double budget)
    {
        using var store = new PuloniaTaskStore(_directory);
        await using var service = CreateService(store, new PuloniaCSharpTaskRegistry());
        await Assert.ThrowsAsync<PuloniaTaskValidationException>(() => service.EnqueueAsync(
            new PuloniaTaskRequest { PlanId = "test", TimeoutSeconds = budget }));
    }

    /// <summary>Build a pure C# execution service without creating a game session. </summary>
    private static PuloniaTaskService CreateService(PuloniaTaskStore store, PuloniaCSharpTaskRegistry registry)
        => new(store, new PuloniaTaskBuilder(store), [new PuloniaCSharpTaskExecutor(registry)], new PuloniaGameTaskCoordinator(null!),
            new TaskStopService(NullLogger<TaskStopService>.Instance));

    /// <summary>Only clean up the exclusive temporary directory for this test. </summary>
    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }
}
