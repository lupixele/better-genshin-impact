using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.ViewModel.Pages.Pulonia;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.UnitTest.Pulonia;

/// <summary>
/// Fixed the setting chain order, deep writing and source of shared settings, the propagation order of plan references, the error reporting of run preparation, and the interface preview is consistent with the run preparation.
/// </summary>
public sealed class PuloniaParameterResolutionTests : IDisposable
{
    /// <summary>Pure data capability type used for testing, no resource files or executors required. </summary>
    private const string EchoType = "sample.echo";

    /// <summary>The running address of the leaf covered by itself in the entry plan. </summary>
    private const string LeafAAddress = "pln-main/tsk-root/tsk-outer/tsk-inner/tsk-leaf-a";

    /// <summary>The running address of a leaf in the entry plan that does not have its own coverage. </summary>
    private const string LeafBAddress = "pln-main/tsk-root/tsk-outer/tsk-inner/tsk-leaf-b";

    /// <summary>The running address of the leaf in the referenced plan. </summary>
    private const string ChildLeafAddress = "pln-main/tsk-root/tsk-ref/@pln-child/tsk-child-root/tsk-child-group/tsk-child-leaf";

    /// <summary>Exclusive storage directory for the current test. </summary>
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "bgi-" + BetterGenshinImpact.Helpers.ShortId.Create(null, 8));

    /// <summary>
    /// Capability default value → Shared settings (from outside to inside, each layer first plans and then itself, written at the end of the parameter path) → Task parameters → Call override;
    /// Different children of the same object parameter come from different layers, and each source is recorded according to the settings chain.
    /// </summary>
    [Fact]
    public async Task Builder_AppliesSettingChainInFixedOrder()
    {
        using var store = await CreateStoreAsync();
        var snapshot = await new PuloniaTaskBuilder(store).BuildAsync(CreateMainPlan(), new PuloniaTaskBuildOptions
        {
            Definitions = CreateDefinitions(),
            ParameterOverrides = new Dictionary<string, JObject> { [LeafAAddress] = new() { ["note"] = "call" } }
        });

        // 1. Leaves with self-coverage: The scheme takes effect in the outer group, and the inner group is closer to the leaf itself. Calling override only changes the task parameters.
        var leafA = Find(snapshot.RootTask, LeafAAddress);
        AssertParameters(leafA, new JObject
        {
            ["note"] = "call", ["party_name"] = "profile-party", ["auto_run_enabled"] = false,
            ["fight"] = new JObject { ["StrategyName"] = "leaf-strategy", ["Timeout"] = 200 }
        });
        AssertSources(leafA.ParameterSources, new Dictionary<string, string>
        {
            ["note"] = "call/" + LeafAAddress, ["party_name"] = "settings", ["auto_run_enabled"] = "settings", ["fight"] = "settings"
        });
        AssertSources(leafA.SettingSources, new Dictionary<string, string>
        {
            ["party.party_name"] = "profile/prf-a@pln-main/tsk-root/tsk-outer",
            ["travel.auto_run"] = "node/pln-main/tsk-root/tsk-outer",
            ["fight.strategy_name"] = "node/" + LeafAAddress,
            ["fight.timeout"] = "node/pln-main/tsk-root/tsk-outer/tsk-inner"
        });

        // 2. Leaves that do not cover themselves: all inherit from the upper layer, and unset items have default values.
        var leafB = Find(snapshot.RootTask, LeafBAddress);
        AssertParameters(leafB, new JObject
        {
            ["note"] = "default", ["party_name"] = "profile-party", ["auto_run_enabled"] = false,
            ["fight"] = new JObject { ["StrategyName"] = "profile-strategy", ["Timeout"] = 200 }
        });
        Assert.Equal("default/" + EchoType, leafB.ParameterSources["note"]);

        // 3. Reference plan leaves: external ancestor → referenced plan root → reference node → internal node; the reference node replaces the plan-level settings of the referenced plan, and the internal settings still take precedence
        var child = Find(snapshot.RootTask, ChildLeafAddress);
        AssertParameters(child, new JObject
        {
            ["note"] = "child-node", ["party_name"] = "ref-party", ["auto_run_enabled"] = true,
            ["fight"] = new JObject { ["StrategyName"] = "child-group-strategy", ["Timeout"] = 90 }
        });
        AssertSources(child.SettingSources, new Dictionary<string, string>
        {
            ["party.party_name"] = "node/pln-main/tsk-root/tsk-ref",
            ["travel.auto_run"] = "node/pln-main/tsk-root/tsk-ref/@pln-child/tsk-child-root",
            ["fight.strategy_name"] = "node/pln-main/tsk-root/tsk-ref/@pln-child/tsk-child-root/tsk-child-group",
            ["fight.timeout"] = "node/pln-main/tsk-root/tsk-ref/@pln-child/tsk-child-root"
        });

        // 4. Disable nodes do not parse the setting chain and only retain their own parameters; snapshots fix the actual solution used
        var off = Find(snapshot.RootTask, "pln-main/tsk-root/tsk-off");
        AssertParameters(off, new JObject { ["note"] = "off" });
        Assert.Empty(off.SettingSources);
        Assert.Equal(new[] { "prf-a" }, snapshot.ProfileJsonById.Keys);
        Assert.Empty(snapshot.PresetJsonById);
    }

    /// <summary>
    /// When no override is called, the interface preview and run preparation get exactly the same effective parameters for the same node.
    /// </summary>
    [Fact]
    public async Task Preview_MatchesBuilder()
    {
        using var store = await CreateStoreAsync();
        var plan = CreateMainPlan();
        var snapshot = await new PuloniaTaskBuilder(store).BuildAsync(plan, new PuloniaTaskBuildOptions { Definitions = CreateDefinitions() });
        var document = CreateDocument(plan);

        foreach (var (taskId, address) in new[] { ("tsk-leaf-a", LeafAAddress), ("tsk-leaf-b", LeafBAddress) })
        {
            var node = document.EnumerateNodes().Single(item => item.Id == taskId);
            var preview = document.GetOneDragonParameters(node);
            Assert.True(JToken.DeepEquals(Find(snapshot.RootTask, address).Parameters, preview), $"{taskId} 预览：{preview}");
        }
    }

    /// <summary>
    /// The revision is incremented after the plan is saved; it is refused to be deleted when it is still used by the saved plan, and it can be deleted when it is no longer used.
    /// </summary>
    [Fact]
    public async Task Store_SavesAndGuardsProfiles()
    {
        using var store = await CreateStoreAsync();
        var list = await store.ListProfilesAsync();
        var profile = Assert.Single(list.Items);
        Assert.Equal(1, profile.Revision);

        var plan = CreateMainPlan();
        await store.SavePlanAsync(plan);
        var inUse = await Assert.ThrowsAsync<PuloniaTaskValidationException>(() => store.DeleteProfileAsync("prf-a", profile.Revision));
        Assert.Contains("参数层级", inUse.Message);

        var saved = await store.LoadPlanAsync("pln-main");
        FindTask(saved!.RootTask, "tsk-outer").ProfileId = null;
        await store.SavePlanAsync(saved);
        await store.DeleteProfileAsync("prf-a", profile.Revision);
        Assert.Empty((await store.ListProfilesAsync()).Items);
    }

    /// <summary>
    /// The default value of the capability binding must be consistent with the default value of the setting item, otherwise the registration will be rejected.
    /// </summary>
    [Fact]
    public void Validator_RejectsBindingWithDifferentDefault()
    {
        var definition = new PuloniaTaskDefinition
        {
            TaskType = EchoType,
            DefaultParameters = new JObject { ["party_name"] = "不同的默认值" },
            SettingBindings = new Dictionary<string, string> { ["party.party_name"] = "party_name" }
        };
        var error = Assert.Throws<PuloniaTaskValidationException>(() => PuloniaTaskValidator.ValidateDefinitions([definition]));
        Assert.Contains("默认值与能力默认值不一致", error.Message);
        PuloniaTaskValidator.ValidateDefinitions(CreateDefinitions());
    }

    /// <summary>Create a document with loaded test plans and capability descriptions. </summary>
    private static PuloniaTaskPlanDocumentViewModel CreateDocument(PuloniaTaskPlan plan)
    {
        var document = new PuloniaTaskPlanDocumentViewModel(plan, CreateProfiles(), new PuloniaTaskClipboardService(), false);
        document.SetDefinitions(CreateDefinitions());
        return document;
    }

    /// <summary>
    /// Create a separate store that holds scenarios and referenced plans.
    /// </summary>
    private async Task<PuloniaTaskStore> CreateStoreAsync()
    {
        var store = new PuloniaTaskStore(_directory);
        foreach (var profile in CreateProfiles())
            await store.SaveProfileAsync(profile);
        await store.SavePlanAsync(CreateChildPlan());
        return store;
    }

    /// <summary>
    /// Test capability: one task parameter note, plus four bound shared settings; two of which are written to different sub-items of the same object parameter fight.
    /// The default value is the same as the settings directory default value.
    /// </summary>
    private static List<PuloniaTaskDefinition> CreateDefinitions() =>
    [
        new()
        {
            TaskType = EchoType,
            DefaultParameters = new JObject
            {
                ["note"] = "default", ["party_name"] = "", ["auto_run_enabled"] = true,
                ["fight"] = new JObject { ["StrategyName"] = "根据队伍自动选择", ["Timeout"] = 120 }
            },
            SettingBindings = new Dictionary<string, string>
            {
                ["party.party_name"] = "party_name",
                ["travel.auto_run"] = "auto_run_enabled",
                ["fight.strategy_name"] = "fight.StrategyName",
                ["fight.timeout"] = "fight.Timeout"
            }
        }
    ];

    /// <summary>The setting scheme used by the outer group. </summary>
    private static List<PuloniaSettingsProfile> CreateProfiles() =>
    [
        new()
        {
            Id = "prf-a", Name = "方案A",
            Settings = new JObject { ["party.party_name"] = "profile-party", ["fight.strategy_name"] = "profile-strategy" }
        }
    ];

    /// <summary>
    /// Entrance plan: three-layer settings of root, outer layer (hanging scheme), inner layer, two leaves, one plan reference and one disabled leaf.
    /// </summary>
    private static PuloniaTaskPlan CreateMainPlan()
    {
        var plan = new PuloniaTaskPlan { Id = "pln-main", Name = "参数层级" };
        plan.RootTask.Id = "tsk-root";
        plan.RootTask.Settings = new JObject { ["party.party_name"] = "root-party", ["fight.timeout"] = 150 };
        var inner = new PuloniaTask
        {
            Id = "tsk-inner", Name = "内层", Settings = new JObject { ["fight.timeout"] = 200 },
            Children =
            [
                new PuloniaTask
                {
                    Id = "tsk-leaf-a", Name = "叶子A", TaskType = EchoType,
                    Settings = new JObject { ["fight.strategy_name"] = "leaf-strategy" },
                    Parameters = new JObject { ["note"] = "node" }
                },
                new PuloniaTask { Id = "tsk-leaf-b", Name = "叶子B", TaskType = EchoType }
            ]
        };
        plan.RootTask.Children.Add(new PuloniaTask
        {
            Id = "tsk-outer", Name = "外层", ProfileId = "prf-a", Settings = new JObject { ["travel.auto_run"] = false },
            Children = [inner]
        });
        plan.RootTask.Children.Add(new PuloniaTask
        {
            Id = "tsk-ref", Name = "引用", Source = new PuloniaTaskSource { Kind = "plan", PlanId = "pln-child" },
            Settings = new JObject { ["party.party_name"] = "ref-party", ["fight.strategy_name"] = "ref-strategy" }
        });
        plan.RootTask.Children.Add(new PuloniaTask
        {
            Id = "tsk-off", Name = "禁用叶子", TaskType = EchoType, IsEnabled = false,
            Parameters = new JObject { ["note"] = "off" }
        });
        return plan;
    }

    /// <summary>
    /// Referenced plan: The root provides plan-level settings, internal groups cover combat strategies, and leaves carry task parameters.
    /// </summary>
    private static PuloniaTaskPlan CreateChildPlan()
    {
        var plan = new PuloniaTaskPlan { Id = "pln-child", Name = "被引用" };
        plan.RootTask.Id = "tsk-child-root";
        plan.RootTask.Settings = new JObject
        {
            ["party.party_name"] = "child-root-party", ["fight.timeout"] = 90, ["travel.auto_run"] = true
        };
        plan.RootTask.Children.Add(new PuloniaTask
        {
            Id = "tsk-child-group", Name = "内部分组", Settings = new JObject { ["fight.strategy_name"] = "child-group-strategy" },
            Children = [new PuloniaTask { Id = "tsk-child-leaf", Name = "引用叶子", TaskType = EchoType, Parameters = new JObject { ["note"] = "child-node" } }]
        });
        return plan;
    }

    /// <summary>Find and expand nodes by running address. </summary>
    private static PuloniaTaskPreparedTask Find(PuloniaTaskPreparedTask task, string address)
        => TryFind(task, address) ?? throw new InvalidOperationException("未找到节点 " + address);

    /// <summary> Search the expanded node according to the running address, and return null if not found. </summary>
    private static PuloniaTaskPreparedTask? TryFind(PuloniaTaskPreparedTask task, string address)
        => task.TaskAddress == address
            ? task
            : task.Children.Select(child => TryFind(child, address)).FirstOrDefault(found => found is not null);

    /// <summary>Find edit tree nodes by node ID. </summary>
    private static PuloniaTask FindTask(PuloniaTask task, string id)
        => FindTaskOrNull(task, id) ?? throw new InvalidOperationException("未找到节点 " + id);

    /// <summary> Search the edit tree node by node ID, and return null if not found. </summary>
    private static PuloniaTask? FindTaskOrNull(PuloniaTask task, string id)
        => task.Id == id ? task : task.Children.Select(child => FindTaskOrNull(child, id)).FirstOrDefault(found => found is not null);

    /// <summary>Compare valid parameters (including field order). </summary>
    private static void AssertParameters(PuloniaTaskPreparedTask task, JObject parameters)
        => Assert.Equal(parameters.ToString(Newtonsoft.Json.Formatting.None), task.Parameters.ToString(Newtonsoft.Json.Formatting.None));

    /// <summary>Compare source dictionaries. </summary>
    private static void AssertSources(IReadOnlyDictionary<string, string> actual, Dictionary<string, string> expected)
        => Assert.Equal(expected.OrderBy(item => item.Key, StringComparer.Ordinal), actual.OrderBy(item => item.Key, StringComparer.Ordinal));

    /// <summary>Delete the exclusive temporary directory created by the current test. </summary>
    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, true);
    }
}
