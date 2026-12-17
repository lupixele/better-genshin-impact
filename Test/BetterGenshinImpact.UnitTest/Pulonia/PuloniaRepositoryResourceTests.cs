using System.Text;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Script.Dependence;
using BetterGenshinImpact.UnitTest.GameTaskTests;
using Vanara.PInvoke;
using BetterGenshinImpact.Core.Script.Repositories;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.View.Behavior;
using LibGit2Sharp;
using Newtonsoft.Json.Linq;
using System.IO.Compression;

namespace BetterGenshinImpact.UnitTest.Pulonia;

/// <summary>Verify resource isolation through real temporary Git object library and offline file warehouse without starting the game. </summary>
public sealed class PuloniaRepositoryResourceTests : IDisposable
{
    /// <summary>Separate temporary root directory for each test. </summary>
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bgi-" + BetterGenshinImpact.Helpers.ShortId.Create(null, 8));
    /// <summary>Test files strictly use UTF-8 without BOM. </summary>
    private static readonly UTF8Encoding Utf8 = new(false);
    /// <summary> Generate a list of projects that comply with the old script protocol. </summary>
    private const string ScriptManifest = "{\"manifest_version\":1,\"name\":\"测试脚本\",\"version\":\"1\",\"main\":\"main.js\",\"saved_files\":[\"progress.json\"]}";

    /// <summary>Create an isolated repository manager. </summary>
    private ScriptRepositoryStore CreateStore() => new(Path.Combine(_root, "resources"), Path.Combine(_root, "repos"));

    /// <summary>Build a small source repository containing JS, public packages and routes read by the old host API. </summary>
    private string CreateSource(string name, bool git = true)
    {
        var directory = Path.Combine(_root, "repos", name);
        // JS projects are directory nodes with versions in the official index, and the text is not listed in children.
        Write(directory, "repo.json", new JObject
        {
            ["indexes"] = new JArray
            {
                new JObject { ["name"] = "js", ["type"] = "directory", ["children"] = new JArray
                { new JObject { ["name"] = "示例", ["type"] = "directory", ["version"] = "1" } } },
                new JObject { ["name"] = "pathing", ["type"] = "directory", ["children"] = new JArray
                {
                    new JObject { ["name"] = "路线.json", ["type"] = "file" },
                    new JObject { ["name"] = "子目录", ["type"] = "directory", ["children"] = new JArray
                    { new JObject { ["name"] = "第二条.json", ["type"] = "file" } } }
                } }
            }
        }.ToString());
        Write(directory, "repo/js/示例/main.js", "// 初始版本");
        Write(directory, "repo/js/示例/manifest.json", ScriptManifest);
        Write(directory, "repo/js/示例/helper.js", "// 旧模块");
        Write(directory, "repo/pathing/路线.json", "{\"route\":1}");
        Write(directory, "repo/pathing/子目录/第二条.json", "{\"route\":2}");
        Write(directory, "packages/shared.js", "// 旧公共包");
        if (git) { Repository.Init(directory); Commit(directory); }
        return directory;
    }

    /// <summary>Write a regular file within a temporary source. </summary>
    private static void Write(string root, string relative, string content)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content, Utf8);
    }

    /// <summary>Submit the test changes, using the real submission identity as the source version. </summary>
    private static void Commit(string directory)
    {
        using var repository = new Repository(directory);
        Commands.Stage(repository, "*");
        var author = new Signature("resource-test", "resource-test@example.invalid", DateTimeOffset.UtcNow);
        repository.Commit("resource version", author, author);
    }

    /// <summary> Pin the current source and establish an explicit resource reference. </summary>
    private static async Task<ScriptResourceReference> ReferenceAsync(ScriptRepositoryStore store, string source,
        string relative = "js/示例")
    {
        var registration = await store.RegisterAsync(source);
        using var snapshot = await store.OpenCurrentAsync(registration.Id);
        return new ScriptResourceReference
        {
            RepositoryId = registration.Id, RelativePath = relative, ApprovedRevision = snapshot.Revision
        };
    }

    /// <summary>Read a text file from the confirmed version without going through any extraction cache. </summary>
    private static async Task<string> ReadApprovedAsync(ScriptRepositoryStore store, ScriptResourceReference reference, string path)
    {
        using var snapshot = await store.OpenApprovedAsync(reference);
        return snapshot.ReadText(path);
    }

    /// <summary>Start cleaning only deletes free readable name locks and retains active locks and non-locked files. </summary>
    [Fact]
    public void LockCleanup_RemovesOnlyInactiveLocks()
    {
        var store = CreateStore();
        var directory = Path.Combine(store.RootDirectory, "Locks");
        Directory.CreateDirectory(directory);
        var stale = Path.Combine(directory, "registry.lock");
        var active = Path.Combine(directory, "retain.rep_0123456789abcdef.lock");
        var foreign = Path.Combine(directory, "readme.txt");
        File.WriteAllBytes(stale, []);
        File.WriteAllBytes(active, []);
        File.WriteAllBytes(foreign, []);

        using var activeGate = new FileStream(active, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(1, store.CleanupStaleLockFiles());
        Assert.False(File.Exists(stale));
        Assert.True(File.Exists(active));
        Assert.True(File.Exists(foreign));
    }

    /// <summary>New registrations use short warehouse IDs, which are fixed to official, and reference verification rejects old 32-bit GUIDs. </summary>
    [Fact]
    public async Task RepositoryIds_AreShortAndReadable()
    {
        var store = CreateStore();
        var registration = await store.RegisterAsync(CreateSource("short-id", false));
        Assert.Matches("^rep_[0-9a-hjkmnp-tv-z]{16}$", registration.Id);
        Assert.Equal("official", (await store.EnsureOfficialRepositoryAsync()).Id);
        Assert.True(ScriptResourceReference.IsValidRepositoryId(registration.Id));
        Assert.False(ScriptResourceReference.IsValidRepositoryId(new string('a', 32)));
    }

    /// <summary>ZIP must identify unique repository roots before importing, and reject repo.json that is missing an indexes manifest. </summary>
    [Fact]
    public async Task RepositoryZipValidation_RequiresValidRepoJson()
    {
        var store = CreateStore();
        var source = CreateSource("zip-valid", false);
        var validZip = Path.Combine(_root, "valid.zip");
        ZipFile.CreateFromDirectory(source, validZip);
        await store.ValidateRepositoryZipAsync(validZip);

        var invalidSource = CreateSource("zip-invalid", false);
        Write(invalidSource, "repo.json", "{}");
        var invalidZip = Path.Combine(_root, "invalid.zip");
        ZipFile.CreateFromDirectory(invalidSource, invalidZip);
        var error = await Assert.ThrowsAsync<IOException>(() => store.ValidateRepositoryZipAsync(invalidZip));
        Assert.Contains("indexes", error.Message);
        // The import entry must also be verified first, and the shared importer cannot be called or invalid warehouse registration created.
        var service = new PuloniaRepositoryManagementService(store);
        await Assert.ThrowsAsync<IOException>(() => service.ImportLocalZipAsync(invalidZip));
        Assert.Empty((await store.GetRepositoriesAsync()).Where(repository => !repository.IsOfficial));
    }

    /// <summary>Directory and ZIP automatic selection operates correctly, ordinary files, shortcuts, missing paths and multiple drag-ins are rejected. </summary>
    [Fact]
    public void LocalSource_RecognizesDirectoryAndZip_AndRejectsOtherInputs()
    {
        var source = CreateSource("local-source", false);
        var zip = Path.Combine(_root, "source.ZIP");
        ZipFile.CreateFromDirectory(source, zip);
        Assert.Equal(PuloniaLocalRepositorySourceKind.Directory,
            PuloniaRepositoryManagementService.ClassifyLocalSource(FileSystemDropBehavior.GetSinglePath([source])));
        Assert.Equal(PuloniaLocalRepositorySourceKind.Zip,
            PuloniaRepositoryManagementService.ClassifyLocalSource(FileSystemDropBehavior.GetSinglePath([zip])));
        Write(_root, "ordinary.txt", "not a repository");
        Write(_root, "shortcut.lnk", "not an actual directory");
        Assert.Throws<IOException>(() => PuloniaRepositoryManagementService.ClassifyLocalSource(Path.Combine(_root, "ordinary.txt")));
        Assert.Throws<IOException>(() => PuloniaRepositoryManagementService.ClassifyLocalSource(Path.Combine(_root, "shortcut.lnk")));
        Assert.Throws<IOException>(() => PuloniaRepositoryManagementService.ClassifyLocalSource(Path.Combine(_root, "missing.zip")));
        Assert.Throws<ArgumentException>(() => FileSystemDropBehavior.GetSinglePath([source, zip]));
    }

    /// <summary>The unified directory addition entry will not generate registration before the index verification is successful, and the true source identity will be returned after passing the index verification. </summary>
    [Fact]
    public async Task LocalDirectory_InvalidIndexDoesNotRegister()
    {
        var store = CreateStore();
        var service = new PuloniaRepositoryManagementService(store);
        var source = CreateSource("local-invalid", false);
        Write(source, "repo.json", "{}");
        await Assert.ThrowsAsync<IOException>(() => service.AddLocalSourceAsync(source));
        Assert.Empty((await store.GetRepositoriesAsync()).Where(repository => !repository.IsOfficial));
        Write(source, "repo.json", "{\"indexes\":[]}");
        var added = await service.AddLocalSourceAsync(source);
        Assert.Equal(source, added.Directory);
        Assert.Equal(added.Id, Assert.Single((await store.GetRepositoriesAsync()).Where(repository => !repository.IsOfficial)).Id);
    }

    /// <summary>Only two versions of files trigger updates; after other source files are changed, the old cache still retains the original content. </summary>
    [Theory]
    [InlineData("repo/js/示例/main.js", true)]
    [InlineData("repo/js/示例/manifest.json", true)]
    [InlineData("repo/js/示例/helper.js", false)]
    [InlineData("packages/shared.js", false)]
    [InlineData("repo/pathing/路线.json", false)]
    public async Task GitUpdates_OnlyVersionFilesNotify_AndDoNotReplaceApprovedContent(string file, bool notify)
    {
        var store = CreateStore();
        var source = CreateSource("official");
        var reference = await ReferenceAsync(store, source);
        await store.RetainAsync(reference, "javascript");
        string originalVersion;
        using (var approved = await store.OpenApprovedAsync(reference))
            originalVersion = PuloniaTaskResourceFingerprint.ComputeRepositoryVersion(approved, reference.RelativePath, "javascript");
        var task = new PuloniaTask { TaskType = "javascript", Resource = reference, ResourceVersion = originalVersion };
        var service = new PuloniaTaskResourceVersionService(new PuloniaTaskResourceCatalog(store));
        Assert.Equal(originalVersion, await service.ReadCurrentVersionAsync(task, []));

        Write(source, file, file.EndsWith("manifest.json") ? ScriptManifest.Replace("\"1\"", "\"2\"") : "// 新内容");
        Commit(source);
        var current = await service.ReadCurrentStateAsync(task, []);
        Assert.Equal(notify, originalVersion != current.CurrentContentVersion);
        if (file.EndsWith("manifest.json"))
        {
            Assert.Equal("1", current.ApprovedDeclaredVersion);
            Assert.Equal("2", current.CurrentDeclaredVersion);
        }
        Assert.Equal("// 旧模块", await ReadApprovedAsync(store, reference, "repo/js/示例/helper.js"));
        Assert.Equal("// 旧公共包", await ReadApprovedAsync(store, reference, "packages/shared.js"));
    }

    /// <summary>Re-cloning or removing the current source does not destroy the old version; the working directory is rebuilt from the archive, and the old host API queries the route from the confirmed version. </summary>
    [Fact]
    public async Task ApprovedSnapshot_SurvivesSourceDeletion_AndRebuildsWorkspace()
    {
        var store = CreateStore();
        var source = CreateSource("official");
        var reference = await ReferenceAsync(store, source);
        string workspacePath;
        using (var workspace = await store.AcquireWorkspaceAsync(reference))
            workspacePath = workspace.Path;
        DeleteTemporary(source);
        DeleteTemporary(workspacePath);
        using var restored = await store.AcquireWorkspaceAsync(reference);
        // The relative path of the working directory mirror warehouse allows users to directly find script data.
        Assert.Equal(Path.Combine(store.RootDirectory, "Workspaces", reference.RepositoryId, "js", "示例"), restored.Path);
        Assert.Equal("// 初始版本", File.ReadAllText(Path.Combine(restored.Path, "main.js")));
        Assert.Equal("// 旧公共包", File.ReadAllText(Path.Combine(restored.Path, "packages", "shared.js")));
        using var context = new ScriptRepositoryResourceContext(await store.OpenApprovedAsync(reference));
        var host = new AutoPathingScript(TestGameRuntime.Create(new FakeSystemInfo(new RECT(0, 0, 1920, 1080), 1)), new AllConfig(),
            restored.Path, null, CancellationToken.None, context);
        Assert.Equal("{\"route\":1}", host.ReadTextSync("路线.json"));
        Assert.True(host.IsFile("路线.json"));
        Assert.True(host.IsFolder("子目录"));
        Assert.Contains("子目录", host.ReadPathSync());
        Assert.Throws<FileNotFoundException>(() => host.ReadTextSync("缺失.json"));
    }

    /// <summary>Resources with the same name are grouped by warehouse, and index and plan references will not mix sources. </summary>
    [Fact]
    public async Task Catalog_SeparatesSameNamedSources_AndDoesNotUseSubscriptionDirectories()
    {
        var store = CreateStore();
        var first = CreateSource("official");
        var thirdParty = CreateSource("third-party");
        Write(thirdParty, "repo/pathing/路线.json", "{\"third_party\":true}");
        Commit(thirdParty);
        // The resource directory only lists explicitly registered repositories and does not automatically discover folders under Repos.
        await store.RegisterAsync(first);
        await store.RegisterAsync(thirdParty);
        var catalog = new PuloniaTaskResourceCatalog(store);
        var scripts = await catalog.GetIndexAsync(new PuloniaTaskDefinition { TaskType = "javascript" });
        Assert.Equal(2, scripts.Resources.Count);
        Assert.Equal(2, scripts.Resources.Select(r => r.Resource!.ScopeKey).Distinct().Count());
        var routes = await catalog.GetIndexAsync(new PuloniaTaskDefinition { TaskType = "pathing" });
        Assert.Equal(2, routes.Resources.Count(r => r.IsRootDirectory));
        var sameNames = routes.Resources.Where(r => r.DisplayName == "路线").ToArray();
        Assert.Equal(2, sameNames.Length);
        foreach (var item in sameNames) await store.RetainAsync(item.Resource!, "pathing");
        Assert.NotEqual(await ReadApprovedAsync(store, sameNames[0].Resource!, "repo/pathing/路线.json"),
            await ReadApprovedAsync(store, sameNames[1].Resource!, "repo/pathing/路线.json"));
    }

    /// <summary>Confirm that the entire new project is adopted, the working directory is written in isolation and the progress is shared according to the script. </summary>
    [Fact]
    public async Task ConfirmedUpdate_PreservesSharedSavedFiles_AndWorkspaceLockCancels()
    {
        var store = CreateStore();
        var source = CreateSource("official");
        var reference = await ReferenceAsync(store, source);
        using (var workspace = await store.AcquireWorkspaceAsync(reference))
        {
            File.WriteAllText(Path.Combine(workspace.Path, "progress.json"), "{\"done\":true}");
            using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(150));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.AcquireWorkspaceAsync(reference, cancellation.Token));
        }
        Write(source, "repo/js/示例/main.js", "// 更新入口");
        Write(source, "repo/js/示例/helper.js", "// 更新模块");
        Commit(source);
        var service = new PuloniaTaskResourceVersionService(new PuloniaTaskResourceCatalog(store));
        var task = new PuloniaTask { TaskType = "javascript", Resource = reference };
        var version = await service.ReadCurrentVersionAsync(task, []);
        var adopted = await service.PrepareUpdateAsync(task, version!);
        Assert.Same(reference, task.Resource);
        using var updatedWorkspace = await store.AcquireWorkspaceAsync(adopted!);
        Assert.Equal("{\"done\":true}", File.ReadAllText(Path.Combine(updatedWorkspace.Path, "progress.json")));
        Assert.Equal("// 更新模块", File.ReadAllText(Path.Combine(updatedWorkspace.Path, "helper.js")));
        Assert.Equal("// 旧模块", await ReadApprovedAsync(store, reference, "repo/js/示例/helper.js"));
    }

    /// <summary>Directory references maintain the old list during preparation and snapshot restoration, and source updates do not change this execution tree. </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DirectoryReference_FreezesJsonList_AndRoundTripsSnapshot(bool git)
    {
        var store = CreateStore();
        var source = CreateSource("official", git);
        var reference = await ReferenceAsync(store, source, "pathing");
        await store.RetainAsync(reference, "pathing");
        using var approved = await store.OpenApprovedAsync(reference);
        var version = PuloniaTaskResourceFingerprint.ComputeRepositoryVersion(approved, "pathing", "pathing", directory: true);
        var group = new PuloniaTask
        {
            TaskType = "group", Source = new PuloniaTaskSource { Kind = "directory", Resource = reference, TaskType = "pathing", Version = version }
        };
        var plan = new PuloniaTaskPlan();
        plan.RootTask.Children.Add(group);
        var builder = new PuloniaTaskBuilder(new PuloniaTaskStore(Path.Combine(_root, "plans")), store);
        var options = new PuloniaTaskBuildOptions { Definitions = [new() { TaskType = "pathing" }] };
        var first = await builder.BuildAsync(plan, options);
        Write(source, "repo/pathing/新增.json", "{}");
        if (git) Commit(source); else store.NotifyUpdated(source);
        var second = await builder.BuildAsync(plan, options);
        Assert.Equal(2, second.RootTask.Children.Single().Children.Count);
        Assert.Equal(first.RootTask.Children.Single().ResourceVersion, second.RootTask.Children.Single().ResourceVersion);
        var restored = PuloniaTaskJson.ReadSnapshot(second.ToJson());
        Assert.All(restored.RootTask.Children.Single().Children, child =>
        {
            Assert.Equal(reference.ApprovedRevision, child.Resource!.ApprovedRevision);
            // Snapshots do not record native cache paths, and expanded node IDs are short IDs derived from relative paths.
            Assert.Null(child.Path);
            Assert.Matches("^res_[0-9a-hjkmnp-tv-z]{16}$", child.TaskId);
        });
    }

    /// <summary>Version mismatch or extraction failure cannot change the reference that the task has approved. </summary>
    [Fact]
    public async Task FailedPreparation_DoesNotModifyPlanReference()
    {
        var store = CreateStore();
        var source = CreateSource("official");
        var reference = await ReferenceAsync(store, source);
        var task = new PuloniaTask { TaskType = "javascript", Resource = reference };
        var service = new PuloniaTaskResourceVersionService(new PuloniaTaskResourceCatalog(store));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.PrepareUpdateAsync(task, new string('0', 64)));
        Assert.Same(reference, task.Resource);
        Assert.Throws<ArgumentException>(() => reference.WithPath("../outside.json"));
    }

    /// <summary>When actually pulling only the index, the Git tree is still browsed directly, and repo/text is not required to exist on the disk. </summary>
    [Fact]
    public async Task SparseCheckout_BrowsesAndExtractsGitObjects()
    {
        var store = CreateStore();
        var source = CreateSource("sparse");
        DeleteTemporary(Path.Combine(source, "repo"));
        await store.RegisterAsync(source);
        var catalog = new PuloniaTaskResourceCatalog(store);
        var index = await catalog.GetIndexAsync(new PuloniaTaskDefinition { TaskType = "javascript" });
        var resource = Assert.Single(index.Resources).Resource!;
        await store.RetainAsync(resource, "javascript");
        Assert.Equal("// 初始版本", await ReadApprovedAsync(store, resource, "repo/js/示例/main.js"));
        Assert.True(index.Resources.Single().LastWriteTime > DateTime.UnixEpoch);
    }

    /// <summary>Corrupted items or routes cannot be published cached, approval references and old content remain unchanged. </summary>
    [Theory]
    [InlineData("javascript", "js/示例", "repo/js/示例/manifest.json")]
    [InlineData("pathing", "pathing/路线.json", "repo/pathing/路线.json")]
    public async Task InvalidContent_CannotBeApproved(string type, string relative, string file)
    {
        var store = CreateStore();
        var source = CreateSource("invalid");
        var reference = await ReferenceAsync(store, source, relative);
        await store.RetainAsync(reference, type);
        var task = new PuloniaTask { TaskType = type, Resource = reference };
        var service = new PuloniaTaskResourceVersionService(new PuloniaTaskResourceCatalog(store));
        Write(source, file, "{invalid-json");
        Commit(source);
        var current = await service.ReadCurrentStateAsync(task, []);
        await Assert.ThrowsAnyAsync<Exception>(() => service.PrepareUpdateAsync(task, current));
        Assert.Same(reference, task.Resource);
        // The new version that fails the verification will not register any archives, the old version can still be read, and no temporary files will remain in the resource area.
        var index = JObject.Parse(File.ReadAllText(Path.Combine(store.RootDirectory, "Snapshots", reference.RepositoryId, "retained.json")));
        Assert.Single(index.Value<JObject>("revisions")!.Properties());
        Assert.NotEmpty(await ReadApprovedAsync(store, reference, file));
        Assert.Empty(Directory.GetFileSystemEntries(store.RootDirectory, "~*", SearchOption.AllDirectories));
        Assert.False(Directory.Exists(Path.Combine(store.RootDirectory, "Cache")));
    }

    /// <summary>After review, if only the module changes, the submission must be rechecked, and the same fingerprint cannot be used to confirm unreviewed dependencies. </summary>
    [Fact]
    public async Task Confirmation_RejectsUnreviewedRevision_WithSameFingerprint()
    {
        var store = CreateStore();
        var source = CreateSource("revision");
        var reference = await ReferenceAsync(store, source);
        var task = new PuloniaTask { TaskType = "javascript", Resource = reference };
        var service = new PuloniaTaskResourceVersionService(new PuloniaTaskResourceCatalog(store));
        Write(source, "repo/js/示例/main.js", "// 待确认入口");
        Commit(source);
        var reviewed = await service.ReadCurrentStateAsync(task, []);
        Write(source, "repo/js/示例/helper.js", "// 未审阅模块");
        Commit(source);
        var changed = await service.ReadCurrentStateAsync(task, []);
        Assert.Equal(reviewed.CurrentContentVersion, changed.CurrentContentVersion);
        Assert.NotEqual(reviewed.CurrentRepositoryRevision, changed.CurrentRepositoryRevision);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.PrepareUpdateAsync(task, reviewed));
        Assert.Same(reference, task.Resource);
    }

    /// <summary>
    /// ZIP import rewrites repo_updated.json; even if the body is replaced with the same size and time, other instances get the new revision and discard the old hash cache.
    /// Notifications without content changes do not change revisions, events carry the exact version, and old versions can still be read.
    /// </summary>
    [Fact]
    public async Task FileRepository_ImportMarkerInvalidatesOtherInstance()
    {
        var reader = CreateStore();
        var writer = CreateStore();
        var source = CreateSource("offline", false);
        Write(source, "repo_updated.json", "{\"indexes\":[]}");
        var reference = await ReferenceAsync(reader, source, "pathing/路线.json");
        await reader.RetainAsync(reference, "pathing");
        writer.NotifyUpdated(source);
        using (var unchanged = await reader.OpenCurrentAsync(reference.RepositoryId))
            Assert.Equal(reference.ApprovedRevision, unchanged.Revision);

        // Simulate another instance of importing ZIP: the body is replaced with equal length and the time is restored, the importer then rewrites the update tag.
        var path = Path.Combine(source, "repo/pathing/路线.json");
        var timestamp = File.GetLastWriteTimeUtc(path);
        Write(source, "repo/pathing/路线.json", "{\"route\":3}");
        File.SetLastWriteTimeUtc(path, timestamp);
        var marker = Path.Combine(source, "repo_updated.json");
        Write(source, "repo_updated.json", "{\"indexes\":[]}");
        File.SetLastWriteTimeUtc(marker, File.GetLastWriteTimeUtc(marker).AddSeconds(5));
        ScriptRepositoryChangedEventArgs? notification = null;
        writer.RepositoryChanged += (_, args) => notification = args;
        writer.NotifyUpdated(source);

        using (var latest = await reader.OpenCurrentAsync(reference.RepositoryId))
        {
            Assert.NotEqual(reference.ApprovedRevision, latest.Revision);
            Assert.Equal(latest.Revision, notification?.Revision);
            Assert.Equal(reference.RepositoryId, notification?.RepositoryId);
            // The reader's old hash cache expires with the import tag, and the new text will not be misjudged as "source changed during reading".
            Assert.Equal("{\"route\":3}", latest.ReadText("repo/pathing/路线.json"));
        }
        using var old = await reader.OpenApprovedAsync(reference);
        Assert.Equal("{\"route\":1}", old.ReadText("repo/pathing/路线.json"));
    }

    /// <summary>Source locks are differentiated by warehouse directory: while one warehouse is being synchronized, another warehouse can still be opened for reading. </summary>
    [Fact]
    public async Task SourceLock_IsPerRepository()
    {
        var store = CreateStore();
        var syncing = await store.RegisterAsync(CreateSource("syncing", false));
        var browsing = await store.RegisterAsync(CreateSource("browsing", false));
        using (await store.EnterSourceAccessAsync(syncing.Directory))
        {
            using (var other = await store.OpenCurrentAsync(browsing.Id).WaitAsync(TimeSpan.FromSeconds(5)))
                Assert.True(other.FileExists("repo/pathing/路线.json"));
            using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(150));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.OpenCurrentAsync(syncing.Id, cancellation.Token));
        }
        using var released = await store.OpenCurrentAsync(syncing.Id).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(released.FileExists("repo/pathing/路线.json"));
    }

    /// <summary>Registration and selection of preferences do not take locks for reading: Browsing can still continue when another instance holds the registry write lock. </summary>
    [Fact]
    public async Task RegistryAndSelectionReads_DoNotWaitForWriterLock()
    {
        var store = CreateStore();
        var registration = await store.RegisterAsync(CreateSource("readers", false));
        await store.SelectRepositoryAsync("pathing", registration.Id);
        // After the official records have been added, the listed repository will only read the registration file.
        await store.EnsureOfficialRepositoryAsync();
        var locks = Path.Combine(store.RootDirectory, "Locks");
        Directory.CreateDirectory(locks);
        using (new FileStream(Path.Combine(locks, "registry.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Contains((await store.GetRepositoriesAsync().WaitAsync(TimeSpan.FromSeconds(5))), r => r.Id == registration.Id);
            Assert.Equal(registration.Id, await store.GetSelectedRepositoryIdAsync("pathing").WaitAsync(TimeSpan.FromSeconds(5)));
            using var snapshot = await store.OpenCurrentAsync(registration.Id).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(snapshot.FileExists("repo.json"));
        }
    }

    /// <summary>When the working directory of the same script is occupied, an error will be reported clearly after the waiting time is exceeded, instead of waiting indefinitely. </summary>
    [Fact]
    public async Task WorkspaceLock_TimesOutWithClearMessage()
    {
        var store = new ScriptRepositoryStore(Path.Combine(_root, "resources"), Path.Combine(_root, "repos"))
        { WorkspaceLockTimeout = TimeSpan.FromMilliseconds(300) };
        var reference = await ReferenceAsync(store, CreateSource("busy-script"));
        using (await store.AcquireWorkspaceAsync(reference))
        {
            var error = await Assert.ThrowsAsync<IOException>(() => store.AcquireWorkspaceAsync(reference))
                .WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Contains("另一个运行", error.Message);
            Assert.Contains(reference.RelativePath, error.Message);
        }
        using var released = await store.AcquireWorkspaceAsync(reference);
        Assert.True(File.Exists(Path.Combine(released.Path, "main.js")));
    }

    /// <summary>Batch inspection returns results by item: Missing resources in the same warehouse only affect itself, and the other results are consistent with the single item inspection. </summary>
    [Fact]
    public async Task BatchCheck_ReturnsPerTaskResults()
    {
        var store = CreateStore();
        var source = CreateSource("batch");
        var script = await ReferenceAsync(store, source);
        var route = script.WithPath("pathing/路线.json");
        var missing = script.WithPath("pathing/缺失.json");
        await store.RetainAsync(script, "javascript");
        var tasks = new[]
        {
            new PuloniaTask { TaskType = "javascript", Resource = script },
            new PuloniaTask { TaskType = "pathing", Resource = missing },
            new PuloniaTask { TaskType = "pathing", Resource = route }
        };
        var service = new PuloniaTaskResourceVersionService(new PuloniaTaskResourceCatalog(store));
        var results = await service.ReadCurrentStatesAsync(tasks, []);
        Assert.Equal(3, results.Count);
        Assert.Equal(await service.ReadCurrentVersionAsync(tasks[0], []), results[0].State!.CurrentContentVersion);
        Assert.Equal("1", results[0].State!.ApprovedDeclaredVersion);
        Assert.IsType<FileNotFoundException>(results[1].Error);
        Assert.Null(results[1].State);
        Assert.Equal(await service.ReadCurrentVersionAsync(tasks[2], []), results[2].State!.CurrentContentVersion);
    }

    /// <summary>The update check explicitly failed after the resource was deleted from the source, and the old approved resource can still be extracted and run. </summary>
    [Fact]
    public async Task RemovedSourceResource_KeepsApprovedContent()
    {
        var store = CreateStore();
        var source = CreateSource("removed");
        var reference = await ReferenceAsync(store, source, "pathing/路线.json");
        await store.RetainAsync(reference, "pathing");
        File.Delete(Path.Combine(source, "repo/pathing/路线.json"));
        Commit(source);
        var service = new PuloniaTaskResourceVersionService(new PuloniaTaskResourceCatalog(store));
        var task = new PuloniaTask { TaskType = "pathing", Resource = reference };
        await Assert.ThrowsAsync<FileNotFoundException>(() => service.ReadCurrentVersionAsync(task, []));
        Assert.Equal("{\"route\":1}", await ReadApprovedAsync(store, reference, "repo/pathing/路线.json"));
    }

    /// <summary>The route only retains the selected text; after deleting the source, it can still be read directly from the resource archive without generating an extraction cache. </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RouteArchive_RetainsOnlySelectedFile(bool git)
    {
        var store = CreateStore();
        var source = CreateSource("route-only", git);
        var reference = await ReferenceAsync(store, source, "pathing/路线.json");
        await store.RetainAsync(reference, "pathing");
        using (var snapshot = await store.OpenApprovedAsync(reference))
            Assert.Equal("repo/pathing/路线.json", Assert.Single(snapshot.EnumerateFiles("")).Path);
        var snapshotRoot = Path.Combine(store.RootDirectory, "Snapshots", reference.RepositoryId);
        var block = Assert.Single(Directory.GetFiles(snapshotRoot, "*.zip"));
        Assert.Matches("^blk_[0-9a-hjkmnp-tv-z]{16}$", Path.GetFileNameWithoutExtension(block));
        Assert.True(File.Exists(Path.Combine(snapshotRoot, "retained.json")));
        Assert.False(Directory.Exists(Path.Combine(store.RootDirectory, "Cache")));
        DeleteTemporary(source);
        Assert.Equal("{\"route\":1}", await ReadApprovedAsync(store, reference, "repo/pathing/路线.json"));
    }

    /// <summary>Only clean up the absolute temporary directory of this test, and first remove the read-only attribute of the Git object. </summary>
    private void DeleteTemporary(string path)
    {
        var absolute = Path.GetFullPath(path);
        if (!absolute.StartsWith(Path.GetFullPath(_root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            && absolute != Path.GetFullPath(_root)) throw new InvalidOperationException("拒绝删除测试目录外的位置。");
        if (!Directory.Exists(absolute)) return;
        foreach (var file in Directory.EnumerateFiles(absolute, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(absolute, true);
    }

    /// <summary>The test ends and all temporary resources are released without touching the real user directory. </summary>
    public void Dispose() => DeleteTemporary(_root);
}
