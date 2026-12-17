using BetterGenshinImpact.Pulonia.Executors;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.ViewModel.Pages;
using BetterGenshinImpact.ViewModel.Pages.Pulonia;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.UnitTest.Pulonia;

/// <summary>Resource update tags, static fingerprints and batch confirmation persistence are returned, without running games or real JS. </summary>
public sealed class PuloniaTaskResourceUpdateTests : IDisposable
{
    /// <summary>A temporary directory exclusive to each test and does not touch the real User data. </summary>
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "bgi-" + BetterGenshinImpact.Helpers.ShortId.Create(null, 8));

    /// <summary>Only the content changes of the two versions of the files in the root directory are considered updated, and other scripts and files with the same name in subdirectories are not involved. </summary>
    [Theory]
    [InlineData("records/账户.txt", false)]
    [InlineData("CDInfo/账户.json", false)]
    [InlineData("logs/run.log", false)]
    [InlineData("cache/result.json", false)]
    [InlineData("temp/output.txt", false)]
    [InlineData("main.js", true)]
    [InlineData("manifest.json", true)]
    [InlineData("README.md", false)]
    [InlineData("command.json", false)]
    [InlineData("helper.js", false)]
    [InlineData("assets/records/input.json", false)]
    [InlineData("assets/main.js", false)]
    [InlineData("assets/manifest.json", false)]
    [InlineData("CDInfo/helper.js", false)]
    [InlineData("records/module.mjs", false)]
    public async Task JavaScriptFingerprint_OnlyTracksManifestAndMain(string relativePath, bool changesVersion)
    {
        var root = Path.Combine(_directory, "script");
        await CreateJavaScriptProjectAsync(root);
        var file = Path.Combine(root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, "原始内容");
        var original = await PuloniaTaskResourceFingerprint.ComputeJavaScriptVersionAsync(root);
        await File.WriteAllTextAsync(file, "更新内容");
        var changed = await PuloniaTaskResourceFingerprint.ComputeJavaScriptVersionAsync(root);
        Assert.Equal(changesVersion, original != changed);
        if (!changesVersion)
        {
            // Adding and deleting irrelevant files cannot affect the version, and changes such as "content modification" cannot be excluded.
            File.Delete(file);
            Assert.Equal(original, await PuloniaTaskResourceFingerprint.ComputeJavaScriptVersionAsync(root));
        }
    }

    /// <summary>Inspection, preparation, and continuation only care about two files. Regardless of resource changes or occupation, the snapshot will not be destroyed. </summary>
    [Theory]
    [InlineData("CDInfo/账户.json", "main.js")]
    [InlineData("assets/helper.js", "manifest.json")]
    [InlineData("command.json", "main.js")]
    [InlineData("assets/main.js", "manifest.json")]
    [InlineData("helpers/manifest.json", "main.js")]
    public async Task JavaScriptOtherFiles_DoNotInvalidatePreparedOrResumedRun(string otherFile, string versionFile)
    {
        var root = Path.Combine(_directory, "script");
        await CreateJavaScriptProjectAsync(root);
        var runtimePath = Path.Combine(root, otherFile);
        Directory.CreateDirectory(Path.GetDirectoryName(runtimePath)!);
        await File.WriteAllTextAsync(runtimePath, "{\"cd\":1}");
        var executor = new ResourceExecutor(_directory);
        var task = new PuloniaTask { Name = "脚本", TaskType = "javascript", Path = "script" };
        task.ResourceVersion = await new PuloniaTaskResourceVersionService(new PuloniaTaskResourceCatalog())
            .ReadCurrentVersionAsync(task, executor.Definitions);
        using var store = new PuloniaTaskStore(Path.Combine(_directory, "store"));
        var plan = await store.SavePlanAsync(new PuloniaTaskPlan { Name = "CD 数据", RootTask = new PuloniaTask { Name = "根", Children = [task] } });
        await using var service = CreateService(store, executor);
        var id = await service.EnqueueAsync(new PuloniaTaskRequest { PlanId = plan.Id });
        var original = await service.WaitForCompletionAsync(id).WaitAsync(TimeSpan.FromSeconds(20));
        await File.WriteAllTextAsync(runtimePath, "{\"cd\":2}");
        using var exclusiveFile = new FileStream(runtimePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var clipboard = new PuloniaTaskClipboardService();
        var document = new PuloniaTaskPlanDocumentViewModel(plan, [], clipboard, isNew: false);
        var page = CreatePage(store, service, clipboard, document);
        await page.Session.RefreshResourceVersionsAsync();
        Assert.Equal(0, document.ResourceUpdateCount);
        Assert.Equal(0, document.ResourceErrorCount);
        var resumedId = await service.ResumeAsync(original.RunId, original.NodeResults.Single().TaskAddress);
        var resumed = await service.WaitForCompletionAsync(resumedId).WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(PuloniaTaskRunStatus.Succeeded, resumed.Status);
        var freshId = await service.EnqueueAsync(new PuloniaTaskRequest { PlanId = plan.Id });
        Assert.Equal(PuloniaTaskRunStatus.Succeeded, (await service.WaitForCompletionAsync(freshId).WaitAsync(TimeSpan.FromSeconds(20))).Status);
        await File.WriteAllTextAsync(Path.Combine(root, versionFile), "更新的版本文件内容");
        await page.Session.RefreshResourceVersionsAsync();
        Assert.Equal(1, document.ResourceUpdateCount);
        await Assert.ThrowsAsync<PuloniaTaskValidationException>(() => service.EnqueueAsync(new PuloniaTaskRequest { PlanId = plan.Id }));
        await Assert.ThrowsAsync<PuloniaTaskValidationException>(() => service.ResumeAsync(original.RunId, original.NodeResults.Single().TaskAddress));
    }

    /// <summary>Create a test JS project with all necessary files, without relying on any real scripts. </summary>
    private static async Task CreateJavaScriptProjectAsync(string directory)
    {
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(Path.Combine(directory, "manifest.json"), "{\"name\":\"测试脚本\",\"version\":\"1.0\"}");
        await File.WriteAllTextAsync(Path.Combine(directory, "main.js"), "// 测试脚本");
    }

    /// <summary>Establish a task service without game dependencies, and the version preparation and execution history are still implemented in production. </summary>
    private static PuloniaTaskService CreateService(PuloniaTaskStore store, IPuloniaTaskExecutor executor)
        => new(store, new PuloniaTaskBuilder(store), [executor], new PuloniaGameTaskCoordinator(null!),
            new TaskStopService(NullLogger<TaskStopService>.Instance));

    /// <summary>Create a pure view model page. The test does not create a window or start page polling. </summary>
    private static PuloniaTaskPlanViewModel CreatePage(PuloniaTaskStore store, PuloniaTaskService service,
        PuloniaTaskClipboardService clipboard, PuloniaTaskPlanDocumentViewModel document)
    {
        var page = new PuloniaTaskPlanViewModel(
            new PuloniaPlanEditingSession(store, clipboard, service, new PuloniaTaskResourceCatalog()),
            new PuloniaTaskHistoryViewModel(service, store)) { SelectedDocument = document };
        page.Documents.Add(document);
        return page;
    }

    /// <summary>Only clean up the exclusive temporary directory generated by this test. </summary>
    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }

    /// <summary>Resource test executor, only returns success and does not load real scripts, routes or playbacks. </summary>
    private sealed class ResourceExecutor : IPuloniaTaskExecutor
    {
        /// <summary>Declare resource types and JS binding identifiers just like the production builder. </summary>
        public IReadOnlyList<PuloniaTaskDefinition> Definitions { get; }

        /// <summary>Constrain all test resources to the test-exclusive directory. </summary>
        public ResourceExecutor(string root) => Definitions =
        [
            new PuloniaTaskDefinition { TaskType = "javascript", ResourceId = "script", ResourceBaseDirectory = root },
            new PuloniaTaskDefinition { TaskType = "pathing", ResourceBaseDirectory = root },
            new PuloniaTaskDefinition { TaskType = "keymouse", ResourceBaseDirectory = root }
        ];

        /// <summary>The resource content is not explained. Resource reading and version verification are handled by the real preparation and continuation service. </summary>
        public Task<PuloniaTaskOutcome> ExecuteAsync(PuloniaTaskPreparedTask task, PuloniaTaskExecutionContext context, CancellationToken ct)
            => Task.FromResult(PuloniaTaskOutcome.Success("测试资源已执行", new JObject()));
    }
}
