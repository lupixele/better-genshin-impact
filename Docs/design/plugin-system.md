# BetterGI plug-in system design (including OCR model plug-in)

Status: Version 2, partially implemented. The pluggable mechanism, plug-in host, plug-in page, plug-in setting interface, OCR transformation and transmission transformation have been implemented. The OCR plug-in and experimental transmission plug-in are in the independent warehouse `bettergi-plugins`; they have been compiled and passed the temporary verification test, pending interface and in-game acceptance. See [第 19 节](#19-实施步骤) for differences between implementation and design.
Related documentation: [Infrastructure unification](infrastructure-foundation.md) (Downloads, temporary files, deferred cleanup) · [Configuration persistence](config-persistence.md) · [Independent task contract](task-contract.md) (Plug-in task identification format) · [Capability boundaries of three instances](instance-capability-boundaries.md)

Version Notes: Version 1 had handwritten declarations, configuration fields, and settings interfaces for each pluggable capability, and a separate switching agent for OCR. Version 2 changed to a general mechanism: pluggable capabilities are interfaces with characteristics, and implementations are classes with characteristics. Discovery, selection, hot switching, and rollback are all completed by the main program. To add pluggable capabilities, you only need to follow the steps of [Section 7](#7-可插拔能力改造配方) to extract the interface. OCR no longer migrates the old configuration, the plug-in is renamed `ppocr`, the plug-in can be published and installed through NuGet, and the loading method is adjusted according to single-file publishing. Revision of the 2nd edition: the code naming was changed from `ExtensionPoint`, `Extension` to `Pluggable`, `PluggableImpl`, the Chinese term "extension point" was changed to "pluggable capability", the reason is shown in [Section 4](#4-术语); the code directory was merged into `Core/Plugins/`, layered by user, see [Section 6](#6-总体思路). Adjustments during the implementation of version 2: The plug-in is developed in an independent warehouse `bettergi-plugins`; the OCR plug-in is changed to one for each "version + language", see [17.4](#174-ocr-插件).

## 1. Goal

1. The main program only has PP-OCRv6 built-in, and deletes the codes and model files of V4, V5 and multi-language models. After the upgrade all users are using V6.
2. Added new general plug-in system:
   - Plug-ins are .NET assemblies and rely on the main program for development;
   - The main program scans the plug-in directory to find plug-ins, enabling, deactivating, and switching implementations without restarting;
   - Plug-ins can provide their own setting interface;
   - Plug-ins can be packaged as zip or NuGet packages, and support installation from local files or downloading and installation from NuGet sources.
3. Provide a set of universal pluggable capability modification methods: When changing a certain capability in the main program (such as OCR, team switching, large map movement) to be replaceable by a plug-in, you only need to extract the interface and add features. There is no need to write registration, configuration and interface code for each pluggable capability.
4. Make PaddleOCR models other than V6 into official plug-ins, one plug-in for each "version + language" (6 in total). When enabled, the corresponding model appears in the OCR selection list on the plug-in page.
5. Add a new plug-in page, placed above "Settings" at the bottom of the navigation bar, for selecting the implementation of each pluggable capability, as well as installing, enabling, disabling, and uninstalling plug-ins.

## 2. Confirmed decision

| Question | Decision |
| --- | --- |
| Old OCR model configuration | Not migrated. After the upgrade, V6 will always be used, and the old fields will be ignored. Including users who originally selected Korean, Russian, and Latin language models |
| Models for other versions and languages ​​| The main program is no longer built-in, there is one plug-in for each "version + language": `ppocr_v4`, `ppocr_v4_en`, `ppocr_v5`, `ppocr_v5_latin`, `ppocr_v5_eslav`, `ppocr_v5_korean`. The original two options to automatically select by game language are no longer available |
| Is the OCR plug-in pre-installed in the complete installation package? | Not pre-installed |
| Plug-in page location | Bottom of the navigation bar, above "Settings" |
| Selection interface for pluggable capabilities | The "Function Selection" of the plug-in page lists all pluggable capabilities. The selection of the OCR model remains in its original position, that is, the "OCR Configuration" card ([13.2](#132-设置页的改动)) on the settings page; future pluggable capabilities such as team switching and large map movement are only provided on the plug-in page |
| Plug-in distribution | Supports zip and NuGet packages; later released through NuGet, users can directly download and install on the plug-in page |
| OCR plug-in identification | `ppocr_<版本>[_<语言>]`, each plug-in has one implementation, and the implementation identification is `<插件标识>.model` |
| Plug-in development directory | Independent warehouse `bettergi-plugins` (remote `babalae/bettergi-plugins`), placed in the same directory as the main program warehouse |
| Pluggable capability solution | It is not designed separately for team switching or large map movement. It provides a general transformation method. The two are only examples. This time only the OCR will be modified, the team switching and map modules will not be modified |
| Release form | The main program is a self-contained single-file release, and there is no `BetterGI.dll` | in the release directory.

## 3. Scope

Include:

- Pluggable mechanism: declaration, discovery, selection, hot switch, rollback, verification at startup;
- Universal pluggable capability modification method;
- Plug-in list, discovery, compatibility check, assembly loading, activation and deactivation;
- Plug-in setting interface and setting storage;
- Plug-in development kit `BetterGI.PluginSdk` and plug-in packaging method;
- Install from local zip or nupkg, browse, install, check for updates from NuGet sources; upgrade, uninstall;
- Plug-in page;
- OCR is transformed into the first pluggable capability, the main program only retains V6, and other models are used as 6 official plug-ins.

Does not include:

- Uninstall the assembly and release memory when deactivating (see [10.4](#104-加载方式对比) for the reason);
- Sandbox or permission isolation (see [Section 15](#15-安全));
- Dependencies between plug-ins and automatic plug-in updates;
- The plug-in adds pluggable capabilities, independent tasks, JS interfaces, navigation pages and other extension forms (except for interface language, which will later be supported through the assembly feature `[assembly: UiLanguage]`, see [Interface language plug-in](ui-language-plugin.md));
- Multilingualization of plug-in interface text;
- Specific modifications to team switching, large map movement and other pluggable capabilities will be carried out one by one in the future in accordance with Section 7.

## 4. Terminology

| Terminology | Meaning |
| --- | --- |
| Pluggable capability | A replaceable capability in the main program, represented by an interface with `[Pluggable]`, such as OCR’s `IOcrService` |
| Implementation | An implementation class of the pluggable capability interface, with `[PluggableImpl]`. The implementation in the main program is called a built-in implementation, and each pluggable capability has exactly one default implementation |
| Implementation identification | The built-in implementation is `builtin.<名称>`, the plug-in implementation is `<插件标识>.<名称>`, and the prefix is ​​​​automatically added by the main program |
| Select | A user-selected implementation ID for a pluggable capability |
| Fallback | When the selected implementation is unavailable (the plug-in is not installed, not enabled, or fails to load), the default implementation is used instead, and the saved selection remains unchanged |
| Agent | An interface object generated by the main program for each pluggable capability. The caller always gets a proxy, which forwards each call to the currently selected implementation |
| Plug-in | Directory with `plugin.json`, contains an entry assembly and its private dependencies and resources |
| Loaded | The plug-in assembly has been loaded into the current process. Assembly remains loaded after deactivation |

Naming explanation: Pluggable capabilities and plug-ins are two levels. Pluggable capabilities are replaceable capabilities in the main program. Its implementation can come from the main program (built-in implementation) or from plug-ins; plug-ins are units of packaging and distribution, and one plug-in can provide implementation for multiple pluggable capabilities. Therefore, `Pluggable` (pluggable) is used in the code instead of `Plugin` to avoid referring to the built-in PP-OCRv6 as a plug-in; `Extension` is also used to avoid confusion with C# extension method classes (such as `GameRuntimeExtensions`). Directories and namespaces `Core/Plugins/` are named by subsystems (i.e. the "plugin system"), and do not conflict with features and classes named by "what it is": built-in implementations refer to `Core.Plugins` namespaces, which does not mean it is a plug-in.

## 5. Current situation

### 5.1 OCR

- Business code uses OCR through static properties `OcrFactory.Paddle`, called in about 60 places. Autodubbed `QuestVoiceOcrEngine` injects `OcrFactory`, using `PaddleOcr` and `ActiveModelType`.
- Model selection is enum `PaddleOcrModelConfig` (9 values, default V4Auto), saved in `OtherConfig.OcrConfig.PaddleOcrModelConfig`. `OtherConfig.Ocr` There is only this field.
- `OcrFactory.ResolveModelType` maps the enum to a static instance of `PaddleOcrService.PaddleOcrModelType`. The two Auto files select models according to the game language, so the settings page will call `OcrFactory.Unload()` when switching the game language.
- `Unload` releases the old `PaddleOcrService` immediately. Some callers save instances in fields (such as `RewardResultRecognizer` and `ocrService ??= OcrFactory.Paddle`), and `ObjectDisposedException` will be thrown when switching models during task running.
- `MainWindowViewModel` Force the configuration to V6 after each upgrade to the alpha version.
- For OCR verification and speed measurement of `InferenceModelDiagnostics` press `ActiveModelType` directly to `new PaddleOcrService`.
- Model files from NuGet package `BetterGI.Assets.Model` 1.0.39. V4 and V5 related files total about 74 MB, of which the four Chinese Det and Rec models of V4 and V5 are about 37 MB; V6 is about 31 MB.
- The OCR CPU thread policy in hardware acceleration settings identifies PaddleOCR models by the model name prefix `PpOcrDet`, `PpOcrRec`.

### 5.2 Existing writing method of ability replacement

| Abilities | Existing writing methods | Problems |
| --- | --- | --- |
| OCR model | Enumeration + `switch` | Each time a model is added, the enumeration, factory, and interface must be changed |
| Map feature matching | String `"SIFT"` + `if` | Same as above |
| Running environment | `IEnumerable<IGameRuntimeProvider>` Press `Kind` to select | It is already an interface plus multiple implementations, but the selection logic is written in `GameRuntimeService`, which is not universal |
| Team switching, large map movement | Concrete class, the caller directly `new` | Cannot be replaced |

### 5.3 Release form

`FolderProfile.pubxml` Set `SelfContained=true`, `PublishSingleFile=true`. The release directory is only `BetterGI.exe`. The main assembly and dependencies are all in a single file package. There is no `BetterGI.dll` for plug-in compilation and reference.

### 5.4 Reusable foundation

- `Plugins/OnnxRuntime/`: The existing ONNX runtime installation directory under the program directory. It stores native DLL, not a plug-in in this design, and is skipped during scanning.
- `SoloTaskRegistry`: Scan and verify the features in the assembly at startup, and the identification format `{pluginId}.{name}` (regular `^[a-z][a-z0-9_]*(\.[a-z][a-z0-9_]*)?$`) has been reserved for plug-ins. The pluggable mechanism follows the "scanning characteristics, verification at startup" approach and identification format.
- `SoloTaskSettingsTemplates`: Press "VM Type → View Type" to register the implicit DataTemplate, and use the same method in the plug-in setting interface.
- `IDownloadService` (resumable download, proxy, verification), `ITempFileService`, `PendingCleanupStore` (delete at next startup), `Global.ManifestJsonOptions` (snake_case list), `Global.IsNewVersion` (Semver comparison).
- `ConfigChangeTracker` Track property changes and collection changes in the configuration object graph, and changes are automatically saved.

## 6. General idea

The entire mechanism has only four concepts, and the built-in implementation and plug-in implementation follow exactly the same path:

| Concept | Writing method | Things done automatically by the main program |
| --- | --- | --- |
| Pluggable capability | Add `[Pluggable("ocr", "OCR 模型")]` to the interface | Scan the main assembly at startup; register the interface in DI; a line will automatically appear in the "Function Selection" of the plug-in page |
| Implementation | Class implements the interface and adds `[PluggableImpl("v5", "PP-OCRv5")]` | Scans the main assembly and plug-in-enabled assemblies; prepends the identifier; appears in the selection list |
| Use | to inject an interface, or call `Pluggable.Get<IOcrService>()` | to return a proxy, forwarding each call to the currently selected implementation |
| Select | The user selects on the plug-in page | Save to the configuration; the next call after the switch takes effect; the old instance is released after the ongoing call ends; falls back to the default implementation when unavailable |

```mermaid
flowchart LR
    subgraph Caller["调用方"]
        C1["业务代码<br/>注入 IOcrService 或 Pluggable.Get"]
    end
    subgraph Host["主程序"]
        PX["代理<br/>每次调用取当前实现"]
        REG["PluggableRegistry<br/>可插拔能力、实现、选择、实例、租约"]
        B["内置实现<br/>[PluggableImpl(IsDefault = true)]"]
        PM["PluginManager<br/>发现、加载、启用、停用"]
        CFG["PluginConfig.Selections"]
    end
    subgraph Plugin["插件程序集"]
        P["插件实现<br/>[PluggableImpl]"]
    end
    C1 --> PX --> REG
    REG -- 创建并调用 --> B
    REG -- 创建并调用 --> P
    PM -- 扫描插件程序集，登记或移除实现 --> REG
    REG -- 读写 --> CFG
```

Depends on direction:

- Plug-ins depend on the main program, and the main program does not reference any plug-ins.
- The business code only relies on the pluggable capability interface, and we don’t know where the implementation comes from or whether the plug-in exists.
- `PluginManager` is only responsible for the discovery, loading, starting and stopping of plug-in assemblies, and hands over the found implementation to `PluggableRegistry` without directly calling any business code.
- The interface layer uses `PluginManager` and `PluggableRegistry` through ViewModel.

Code location:

The plug-in system in the main program is concentrated in `Core/Plugins/`, which is parallel to `Core/Script/` (JS script) that also runs user-provided code. There is no new directory at the top level. The directory is divided into three levels according to users:

```text
BetterGenshinImpact/Core/Plugins/   命名空间 BetterGenshinImpact.Core.Plugins：对插件的稳定接口
├─ Pluggable.cs                     静态入口：Get、Reset、CreateDetached
├─ PluggableAttribute.cs、PluggableImplAttribute.cs
├─ IPluginContext.cs、PluginManifest.cs
├─ IPluginSettingsStore.cs、PluginSettingsViewAttribute.cs   插件设置的读写与设置界面声明
│  （以后：IBgiPlugin.cs）
├─ Pluggables/                      可插拔机制内部
│  ├─ PluggableRegistry.cs          注册表
│  ├─ PluggableSlot.cs              槽：选择、回退、实例创建
│  ├─ PluggableInstance.cs          实例与租约
│  ├─ PluggableProxy.cs             DispatchProxy 代理
│  ├─ PluggableScanner.cs           扫描与启动校验
│  ├─ BinaryCompatibility.cs        二进制不兼容判断
│  └─ PluggableModels.cs            描述、选择状态、事件参数
└─ Hosting/                         插件宿主
   ├─ PluginManager.cs              发现、启用、停用、安装、卸载、启动流程
   ├─ PluginEntry.cs、PluginState.cs
   ├─ PluginCompatibility.cs        清单与版本检查
   ├─ PluginLoadContext.cs          加载上下文与 HostAssemblyResolver
   ├─ PluginRuntime.cs              运行时信息、PluginContext、插件服务容器
   ├─ PluginSettingsStore.cs        插件设置文件 settings.json
   ├─ PluginPackage.cs、PluginPackageReader.cs   安装包检查与解压
   （以后：NuGetPluginSource）
```

| Layers | Users | Visibility & Compatibility |
| --- | --- | --- |
| Root namespace `Core.Plugins` | Business code and plug-in author declaring pluggability | public, which is a stable interface to plug-ins. Incompatible modifications should be increased by `MinSdkVersion` ([10.2](#102-兼容性检查)) |
| `Core.Plugins.Pluggables`, `Core.Plugins.Hosting` | The main program itself: startup process, `OcrFactory`, plug-in page | Internal to the host, no compatibility is promised. The implementation of agents, slots and leases, startup verification, loading context, assembly resolution, installer, NuGet source, and settings storage are all `internal` and will not appear in the reference assembly of the development package ([9.4](#94-开发包-bettergipluginsdk)). Unit test projects already have `InternalsVisibleTo`(`AssemblyInfo.cs`) |

- `PluggableRegistry` and `PluginManager` remain public: the ViewModel of the plug-in page is a public class, and injecting the internal type into the public constructor will result in a compilation error (CS0051). They remain in the sub-namespace, and the development package documentation states "inside the host, not used by plug-ins".
- The operations required by the business code and plug-ins are all on the static entrance `Pluggable` (`Get`, `Reset`, `CreateDetached`), and there is no need to contact `PluggableRegistry`.
- Dependency direction: The root namespace depends on `Pluggables/`; `Hosting/` depends on the root namespace and `Pluggables/`; `Pluggables/` does not reference `Hosting/`. The pluggable mechanism still works without any plug-ins.
- No need to write using: `GlobalUsing.cs` of the main program is added to `global using BetterGenshinImpact.Core.Plugins;`. Business code that declares pluggable capabilities does not need to write using. The development package (9.4) will add the same implicit using to the plug-in project in the future; currently, official plug-ins explicitly write using in the source code.

Other locations:

| Location | Content |
| --- | --- |
| Catalog of functions | Pluggable capability interfaces and built-in implementations, such as OCR in `Core/Recognition/OCR/` |
| `Core/Config/PluginConfig.cs` | Plug-in and pluggable capability configuration ([Section 12](#12-配置)), placed together with other configurations |
| `View/Pages/PluginsPage.xaml`, `ViewModel/Pages/Plugins/` | Plug-in page, placed in the interface layer according to MVVM convention |
| Independent warehouse `bettergi-plugins` | Official plug-in project, see [9.6](#96-插件仓库-bettergi-plugins) |

## 7. Pluggable capability transformation recipe

To change a class method in the main program to be replaceable by a plug-in, follow the following four steps. Taking team switching as an example, the current situation is that the caller directly writes `new SwitchPartyTask(runtime).Start(partyName, ct)`.

### 7.1 Step 1: Determine the boundaries

Find out which complete action the caller really needs, and confirm that the same set of inputs and results can be shared between different implementations. The boundary of team switching is "switch to the team with the specified name and return to the main interface". Internal steps such as opening the interface and identifying the team name are not exposed.

### 7.2 Step 2: Extract the interface

Create a new interface in the function directory, add `[Pluggable]`, and press [7.5](#75-接口规则) Design method:

```csharp
/// <summary>队伍切换。实现无需线程安全，任务中不会并发调用。</summary>
[Pluggable("party_switch", "队伍切换")]
public interface IPartySwitcher
{
    /// <summary>
    /// 切换到名称与 partyName（正则）匹配的队伍。可以从任意界面开始，结束时回到主界面。
    /// 已经是目标队伍时直接返回 true。无法打开队伍界面时抛出 PartySetupFailedException。
    /// </summary>
    Task<bool> SwitchAsync(GameRuntime runtime, string partyName, CancellationToken ct);
}
```

### 7.3 Step 3: Turn existing code into default implementation

When the constructor of an existing class relies only on long-term services, let it directly implement the interface and add attributes. When there is a calling context in the constructor (`SwitchPartyTask` requires `GameRuntime`), add an adaptation class and the existing class remains unchanged:

```csharp
/// <summary>内置队伍切换：沿用 SwitchPartyTask 的识别与操作流程。</summary>
[PluggableImpl("default", "内置", IsDefault = true)]
internal sealed class BuiltinPartySwitcher : IPartySwitcher
{
    /// <inheritdoc />
    public Task<bool> SwitchAsync(GameRuntime runtime, string partyName, CancellationToken ct)
        => new SwitchPartyTask(runtime).Start(partyName, ct);
}
```

### 7.4 Step 4: Replace the call point

- DI created classes: constructor injection `IPartySwitcher`.
- Other codes (most of the existing tasks came out of `new`): `await Pluggable.Get<IPartySwitcher>().SwitchAsync(runtime, partyName, ct)`.
- Search the original `new SwitchPartyTask(` globally to confirm that nothing is missing except the adaptation class.
- Static facades that have been called a lot (such as `OcrFactory.Paddle`) remain unchanged, and only the interior of the facade is changed to return `Pluggable.Get<T>()`.

After completion, compile and confirm that the behavior of the built-in implementation remains unchanged. There is no need to write registration code, configuration fields or interfaces: the "Team Switching" line automatically appears in the "Function Selection" of the plug-in page; as long as the plug-in provides the implementation of `IPartySwitcher` with `[PluggableImpl]`, it will appear in the selection list.

### 7.5 Interface rules

The agent needs to know when each call ends so it can safely release the old instance after the switch. The following rules are verified at startup ([8.6](#86-启动校验)). If violated, the development version will directly report an error:

1. The interface must be `public`, which only contains methods and cannot have properties and events.
2. The method returns `void`, normal value, `Task` or `Task<T>`. Cannot return `ValueTask`, `IAsyncEnumerable<T>`.
3. The calling context (`GameRuntime`, `CancellationToken`, business parameters) is passed in through method parameters. The implemented constructor only injects long-lived services (`AllConfig`, `BgiOnnxSessionFactory`, `ILogger<T>`, plugin's `IPluginContext`, etc.).
4. The return value cannot rely on the implementation instance to continue working after the call is completed (for example, returning a session object that needs to be kept alive by the implementation).
5. The annotations of the interface clearly state the preconditions, end status, exception conventions and thread requirements. OCR will be called by real-time triggers and tasks at the same time, and the implementation must be thread-safe; team switching is only called in tasks, and thread safety is not required.
6. The granularity should be coarse: one method corresponds to a complete action, and internal steps should not be split into multiple methods, otherwise it will be difficult for different implementations to share interfaces.
7. Allow a delay between internal keyboard and mouse operations and screenshots according to the project agreement (the game response is about 30~60 ms, and input too fast at 30 fps will be lost). This is reminded to the plug-in author in the interface comments.

### 7.6 Special circumstances

| Situation | Practice |
| --- | --- |
| A certain call should use the specified implementation (such as the map matching method specified separately in the path file) | `Pluggable.Get<T>("builtin.sift")`, return the agent bound to the implementation; fall back to the default implementation when the implementation is unavailable |
| The implementation needs to be rebuilt after configuration changes (for example, the implementation reads a certain configuration during construction) | Call `Pluggable.Reset<T>()`, the current instance is released after the ongoing call ends, and will be recreated on the next call |
| Diagnosis and speed testing require an independent instance that does not affect the global situation | `Pluggable.CreateDetached<T>(params object[] args)`, create a new instance according to the currently selected implementation, `args` Supplement the construction parameters, the caller is responsible for releasing |
| The existing implementation is a static method or static class | Create a new default implementation class and call the original static method in the method |
| The interface really needs to be changed | It is considered an incompatible modification and needs to be increased by `MinSdkVersion` ([10.2](#102-兼容性检查)). When a pluggable capability can be added to solve the problem, the new one will be given priority and the existing interface will not be modified |

### 7.7 Checklist

- [ ] `[Pluggable]` is added to the interface, the identifier is lowercase snake_case, and the display name is in Chinese;
- [ ] The interface meets the rules of 7.5, and the comments clearly state the preconditions, end status, exceptions and thread requirements;
- [ ] Exactly one built-in implementation with `IsDefault = true`, the behavior is the same as before the transformation;
- [ ] The original direct creation (`new`) is all replaced by injection or `Pluggable.Get<T>()`;
- [ ] The caller does not leave the maintenance of the business state (such as `RunnerContext.PartyName`) to the implementation, and the state is still maintained by the caller.

## 8. Pluggable mechanism

### 8.1 Features

```csharp
/// <summary>把接口声明为可插拔能力。只在主程序中使用，插件不能新增可插拔能力。</summary>
[AttributeUsage(AttributeTargets.Interface)]
public sealed class PluggableAttribute(string id, string displayName) : Attribute
{
    /// <summary>可插拔能力标识，小写 snake_case，如 ocr、party_switch。</summary>
    public string Id { get; } = id;

    /// <summary>插件页“功能选择”中显示的名称。</summary>
    public string DisplayName { get; } = displayName;

    /// <summary>显示在名称下方的说明，可为空。</summary>
    public string? Description { get; init; }
}

/// <summary>把类声明为某个可插拔能力的实现。类必须且只能实现一个可插拔能力接口。</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class PluggableImplAttribute(string name, string displayName) : Attribute
{
    /// <summary>实现名称，小写 snake_case。完整标识由主程序加上 builtin. 或 插件标识. 前缀。</summary>
    public string Name { get; } = name;

    /// <summary>选择列表中显示的名称。</summary>
    public string DisplayName { get; } = displayName;

    /// <summary>选择列表中的说明，可为空。</summary>
    public string? Description { get; init; }

    /// <summary>是否为默认实现。只允许主程序中的实现设置，每个可插拔能力恰好一个。</summary>
    public bool IsDefault { get; init; }
}
```

Implementation names are not prefixed, the prefix is ​​​​determined by the source: `builtin.` for implementations in the main program, `<插件标识>.` for implementations in plugins. Plug-in authors cannot write identifiers that pretend to be built-in implementations or other plug-ins.

### 8.2 Registry

`PluggableRegistry` is created in `ConfigureServices` of `App.xaml.cs` (same as `SoloTaskRegistry`, passed in the main assembly during construction):

```csharp
// 可插拔机制：扫描主程序集中的可插拔能力和内置实现，并把每个可插拔能力接口注册为代理
var pluggables = new PluggableRegistry([typeof(App).Assembly], all.PluginConfig);
services.AddSingleton(pluggables);
pluggables.RegisterProxies(services);
```

`RegisterProxies` executes `services.AddSingleton(contractType, _ => pluggables.GetProxy(contractType))` for each pluggable capability, and classes in DI can be directly injected into the pluggable capability interface.

| Members | Description |
| --- | --- |
| `All` | Description of all pluggable capabilities (identification, name, description, interface type) |
| `GetImplementations(pluggableId)` | Currently available implementations, built-in first, plug-in implementations sorted by plug-in name |
| `GetSelection(pluggableId)` | Saved selection, actual implementation, whether to roll back, for interface display |
| `Select(pluggableId, implementationId)` | Saves the selection and releases the current instance after the ongoing call ends |
| `GetProxy<T>()`, `GetProxy<T>(implementationId)` | Agent, see 8.3 |
| `Reset<T>()`, `CreateDetached<T>(args)` | See [7.6](#76-特殊情况) |
| `Changed` Event | Triggered when adding or subtracting, selecting changes, or instance rebuilding, and the parameters have pluggable capability flags |
| Internal: `AddPluginAssembly`, `RemovePluginAsync`, `Incompatible` events | For use by `PluginManager` |

Static entry `Pluggable` provides `Get<T>()`, `Get<T>(implementationId)`, `Reset<T>()`, `CreateDetached<T>(args)` and forwards internally to `App.GetService<PluggableRegistry>()`. Business codes and plug-ins that have not been created through DI only operate pluggable capabilities through it. Static class `Pluggable` and attribute class `PluggableAttribute` can coexist: C# only selects types derived from `Attribute` when parsing `[Pluggable]`, and static classes do not participate.

### 8.3 Agents, Instances and Leases

What the caller gets is the proxy object generated by `DispatchProxy`, which implements the pluggable capability interface, one for each pluggable capability, and remains unchanged for a long time. It will not expire even if the caller saves it in the field.

Each pluggable capability has a "slot" that records the current implementation, the current instance, and the number of calls (leases) in progress on the instance. The process of a call:

1. The agent applies for a lease from the slot: the slot is implemented according to the selection; an instance is created if there is no instance yet; the lease count is increased by 1.
2. The agent uses reflection to call the method of the same name on the instance.
3. When the method returns a normal value, the lease is returned in `finally`; when it returns `Task`, the lease is returned after the task is completed.
4. The reflection-wrapped `TargetInvocationException` is unpacked and the original exception is thrown. The exception seen by the caller is the same as when the implementation is called directly.

When switching (selection changes, plug-in enabled or disabled, `Reset<T>()`), the slot marks the current instance as "retired" and clears it. New calls create new instances; retired instances are released when the lease reaches zero (when `IAsyncDisposable` or `IDisposable` is implemented). In-progress calls are always completed on the original instance and will not encounter released objects.

The life cycle of the instance is therefore: created on the first call after selection, reused until switched, and then released after the last call. Implementations can load heavyweight resources such as models in the constructor.

Performance: Each proxy call requires one more reflection call and one count addition and subtraction, which is about microseconds. A single OCR recognition takes milliseconds, and team switching takes seconds, so the impact is negligible. Don’t make fine-grained methods that are called thousands of times per frame pluggable (Rule 6).

### 8.4 Instance creation

The instance is created with `ActivatorUtilities.CreateInstance(provider, type, args)` and the constructor parameters are resolved from the service container:

- Built-in implementation of the service container using the main program;
- The plug-in implementation uses the plug-in service container: first provide the plug-in’s logs of `IPluginContext`, `IPluginSettingsStore` and category name `Plugin.<插件标识>`, and the rest are transferred to the service container of the main program.

There is no compatibility commitment for the main program's internal services, and the main program type injected in the plug-in constructor may change between versions, see [10.2](#102-兼容性检查).

The registry is created before the DI container is built, and the service container is used only when the instance is created for the first time (then take `App.ServiceProvider`). Instances are created synchronously on the thread of the first call: the first use of OCR and the first recognition after each switch wait for the model to load, the same behavior as now after calling `Unload`.

### 8.5 Selection, rollback and configuration

Select to save in `PluginConfig.Selections` ([Section 12](#12-配置)), one item for each pluggable capability. Unsaved pluggable capabilities use the default implementation. Select centralized saving, and there is no need to add new configuration fields when adding pluggable capabilities; when the function's own setting interface (such as the OCR configuration on the setting page) displays the selection, the same record will be read and written, and it will be consistent everywhere.

- Fallback to the default implementation if the selected implementation is unavailable, but does not overwrite the saved selection. When the plug-in is re-enabled, the original selection is automatically restored.
- When the saved implementation ID does not belong to any known plug-in (the plug-in may have been uninstalled), the same fallback process is performed.
- When rolling back, the plug-in page displays a prompt, such as "The selected implementation comes from an unenabled plug-in, currently using PP-OCRv6.", and an item "ppocr_v5.model (plug-in not enabled)" is retained in the drop-down box.
- The plug-in implementation logs when it fails to create an instance, and the pluggable capability temporarily falls back to the default implementation until the user reselects or re-enables the plug-in. The default implementation will throw an exception as usual when creation fails, the same as before the transformation.

### 8.6 Start verification

`PluggableRegistry` The main assembly is verified when constructed, and the plug-in assembly is verified when enabled. Refer to `SoloTaskRegistry`, if the main assembly verification fails, an exception will be thrown directly, which can be found during the first startup during development; if the plug-in verification fails, the plug-in will only enter the "loading failure" state.

| Check item | Applicable |
| --- | --- |
| The pluggable capability identifier and implementation name conform to lowercase snake_case, and the complete implementation identifier conforms to `^[a-z][a-z0-9_]*\.[a-z][a-z0-9_]*$` | All |
| No duplication of pluggable capability identifiers; no duplication of identifiers under the same pluggable capability | All |
| The interface satisfies the rules 1 and 2 of [7.5](#75-接口规则) | Main program |
| Exactly one `IsDefault` implementation for each pluggable capability | Main program |
| The class with `[PluggableImpl]` is a non-abstract class and happens to implement a pluggable capability interface | All |
| Plug-in implementation cannot be set `IsDefault` | Plug-in |

### 8.7 Binary incompatibility

Plug-ins depend on the entire main program. When the main program deletes or modifies the public members used by the plug-in, `TypeLoadException`, `MissingMethodException`, `MissingFieldException`, `MissingMemberException`, `FileNotFoundException` or `FileLoadException` will be thrown when loading, creating an instance or calling. The JIT resolves members only when the method is first called, so this type of exception may not occur until the method is called.

Unified handling by the agent: If this type of exception occurs when calling the plug-in implementation, this call will be thrown as usual and the `Incompatible` event will be triggered at the same time. `PluginManager` After receiving it, deactivate the plug-in, the status will change to "Loading failed: incompatible with the current version", and a prompt will pop up. Subsequent calls fall back to the default implementation.

## 9. Plug-in package

### 9.1 Table of Contents

```text
<程序目录>/
├─ BetterGI.exe
├─ Plugins/
│  ├─ OnnxRuntime/                 现有 ONNX 运行库目录，没有 plugin.json，扫描时跳过
│  ├─ .pending/<插件标识>/          等待下次启动替换的升级文件
│  └─ ppocr_v5/
│     ├─ plugin.json
│     ├─ BetterGI.Plugin.PpOcrV5.dll
│     ├─ BetterGI.Plugin.PpOcrV5.deps.json
│     ├─ BetterGI.Plugin.PpOcrV5.pdb
│     └─ Models/PaddleOCR/...
└─ User/
   └─ PluginData/
      └─ ppocr_v5/
         └─ settings.json         插件设置，见 11.5
```

- The plug-in file is placed under `Plugins/` in the program directory, parallel to `OnnxRuntime`. Plug-ins are program extensions and are not included in `User/` to prevent users from copying `User/` and taking away the binary files when migrating the version.
- Plug-in settings belong to user data and are placed in `User/PluginData/<插件标识>/`. It is retained when uninstalling the plug-in, and the settings are restored after reinstalling.
- Subdirectories starting with `.` and subdirectories without `plugin.json` are not included in the scan.
- The install function always uses the plugin ID as the directory name. Manually copied directories with different names can also be loaded; when the identifiers are duplicated, only the one scanned first will be loaded, and "duplicate identifiers" will be displayed for the others.

### 9.2 Manifest plugin.json

The manifest is generated at build time (the official plugin is generated by `Directory.Build.targets` of `bettergi-plugins`, and later by development package 9.4), and the plugin author does not need to write it by hand. `ppocr_v5` Actual generated list:

```json
{
  "manifest_version": 1,
  "id": "ppocr_v5",
  "name": "PaddleOCR V5 中文",
  "version": "1.0.0",
  "authors": ["BetterGI"],
  "description": "PP-OCRv5 检测与中文识别模型，也能识别英文和日文。",
  "entry": "BetterGI.Plugin.PpOcrV5.dll",
  "sdk_version": "0.66.3-alpha.1",
  "max_host_version": "",
  "package_id": "BetterGI.Plugin.PpOcrV5",
  "homepage": "https://github.com/babalae/bettergi-plugins"
}
```

| Field | Required | Rules |
| --- | --- | --- |
| `manifest_version` | Yes | Currently 1 |
| `id` | Yes | Starts with a lowercase letter, contains only lowercase letters, numbers, and underscores, and can be up to 32 characters long. `builtin`, `bgi`, `onnxruntime` Reserved |
| `name`, `version` | is | `version` for Semver |
| `entry` | Yes | Entry assembly, relative path in the plug-in directory, cannot contain `..` |
| `sdk_version` | Yes | The development package version used when compiling, that is, the corresponding BetterGI version, and the minimum BetterGI version supported by the plug-in |
| `max_host_version` | No | The highest supported BetterGI version, empty string means unlimited |
| `package_id` | No | The corresponding NuGet package ID, used to check for updates |
| `authors`, `description`, `homepage` | No | `homepage` Only accept http, https addresses |
| `icon` | No | Relative path within the plugin directory. Currently, the icon is not displayed on the plug-in page and is ignored when reading |

The manifest is read with `Global.ManifestJsonOptions` (System.Text.Json, snake_case), which is consistent with the JS script manifest, and unknown fields are ignored. The implementation provided by the plug-in is not listed in the manifest and is obtained by scanning the assembly.

### 9.3 Installation package format

Both zip and nupkg are zip compressed packages, and the content convention is as follows:

| Format | Location of plug-in files | Purpose |
| --- | --- | --- |
| `.zip` | There are `plugin.json` in the root directory or the only top-level directory | Publish attachments, manual distribution |
| `.nupkg` | `plugin/` directory inside package, which contains `plugin.json` | Publish to NuGet source |

Metadata for nupkg:

- Package type `BetterGIPlugin` (nuspec's `packageTypes`), used to filter plugins in NuGet sources;
- Does not declare any dependencies. BetterGI does not perform NuGet dependency resolution, and the private dependencies of the plug-in must be placed in `plugin/`;
- The package ID of official plugins starts with `BetterGI.Plugin.`.

### 9.4 Development Kit BetterGI.PluginSdk

The main program is released as a single file. There is no `BetterGI.dll` in the release directory, and third-party plug-ins cannot be directly referenced. Therefore, every time BetterGI is released, NuGet package `BetterGI.PluginSdk` is also released, with the same version number as BetterGI:

| Content | Description |
| --- | --- |
| `ref/net10.0-windows10.0.22621.0/BetterGI.dll` etc. | The main program and the reference assembly of `Fischless.*` (generated by `ProduceReferenceAssembly`, only containing the signatures of public members), only used for compilation |
| Dependencies | NuGet packages used by the main program (OpenCvSharp, WPF-UI, CommunityToolkit.Mvvm, Microsoft.Extensions.*, etc.), declared as `exclude="Runtime,Native,ContentFiles"`, are available when the plug-in is compiled, but will not be copied to the plug-in output |
| `build/BetterGI.PluginSdk.targets` | See below |

The function of `BetterGI.PluginSdk.targets`:

1. Set `EnableDynamicLoading=true` to generate deps.json for plug-in loading context to parse private dependencies;
2. `plugin.json` is generated according to the project properties during construction: `BgiPluginId` → `id`, `BgiPluginName` → `name`, `Version`, `Authors`, `Description`, `PackageId` corresponding to the field with the same name, `sdk_version` takes the development package version;
3. When `dotnet pack`, type the entire output directory into `plugin/`, set the package type `BetterGIPlugin`, and do not output dependencies (`IncludeBuildOutput=false`, `SuppressDependenciesWhenPacking=true`);
4. Add implicit using `<Using Include="BetterGenshinImpact.Core.Plugins" />`, plug-in author does not need to write using for `[PluggableImpl]`, `IPluginContext`, etc.

The reference assembly only contains public members, which is exactly what the plug-in can use: the plug-in depends on the entire main program, but can only use the `public` part. The internal types of the pluggable mechanism and the plug-in host are `internal` ([Section 6](#6-总体思路)), which are not in the referenced assembly and plug-ins cannot rely on them.

### 9.5 Plug-in project example

Project files for third-party plug-ins:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0-windows10.0.22621.0</TargetFramework>
    <UseWPF>true</UseWPF>
    <Nullable>enable</Nullable>
    <BgiPluginId>my_party_switch</BgiPluginId>
    <BgiPluginName>示例队伍切换</BgiPluginName>
    <Version>1.0.0</Version>
    <PackageId>MyName.BetterGI.PartySwitch</PackageId>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="BetterGI.PluginSdk" Version="0.67.0" />
  </ItemGroup>
</Project>
```

Plug-ins that only provide implementation do not need an entry class, just write the implementation. `PluggableImpl`, `IPluginContext` come from the implicit using added by the development package, and main program types such as `IPartySwitcher` and `GameRuntime` are referenced according to their respective namespaces:

```csharp
/// <summary>示例：先尝试快捷切换，失败时使用内置流程。</summary>
[PluggableImpl("fast", "快速切换")]
public sealed class FastPartySwitcher(IPluginContext plugin) : IPartySwitcher
{
    /// <inheritdoc />
    public async Task<bool> SwitchAsync(GameRuntime runtime, string partyName, CancellationToken ct)
    {
        plugin.Logger.LogInformation("快速切换至 {Name}", partyName);
        // ...
    }
}
```

`dotnet build` generates a directory that can be copied directly to `Plugins/`, and `dotnet pack` generates a package that can be published to NuGet. The complete implementation is identified as `my_party_switch.fast`.

The development package has not yet been implemented ([第 19 节](#19-实施步骤)). During implementation, the project is placed in the main program warehouse `Build/BetterGI.PluginSdk/`: the main program project is referenced, and the reference assembly and `BetterGI.PluginSdk.targets` are packaged and executed by CI when publishing. The manifest generation and packaging steps in `bettergi-plugins` of `Directory.Build.targets` can be moved directly into this targets.

### 9.6 Plug-in warehouse bettergi-plugins

The official plug-in is developed in an independent warehouse `bettergi-plugins` and placed in the same directory as the main program warehouse:

```text
MainProject/
├─ better-genshin-impact/              主程序仓库
└─ bettergi-plugins/                   插件仓库（远程 babalae/bettergi-plugins）
   ├─ Directory.Build.props            目标框架、主程序仓库位置（BetterGIRepoDir）、资源包版本
   ├─ Directory.Build.targets          公共构建步骤，见下
   ├─ bettergi-plugins.sln             插件工程，以及用于编译和调试的主程序工程
   └─ src/
      ├─ Shared/PpOcrModels.cs         OCR 插件共用的模型组合代码，以链接方式编入 OCR 插件
      ├─ BetterGI.Plugin.PpOcr*/       每个 OCR 插件一个工程：工程文件 + 一个实现类
      └─ BetterGI.Plugin.ExperimentalTeleport/   实验传送插件（第 18 节），带素材和设置界面
```

`Directory.Build.targets` Completed for projects with `BgiPluginId` set:

1. Use `ProjectReference` to reference the main program project (`Private=false`, compiled according to x64). The main program and its dependencies do not enter the plug-in directory; the source code of `src/Shared` is compiled by default, and `BgiIncludeSharedSource=false` is skipped;
2. Reference `BetterGI.Assets.Model` (`ExcludeAssets=all`, `GeneratePathProperty=true`), and only take the model directories and files declared with `BgiPaddleOcrModel` and `BgiPaddleOcrFile` for the project; put the built-in resources (path relative to the project directory) declared with the project `BgiPluginContent` into the plug-in directory according to the same relative path;
3. After building, the plug-in directory `artifacts/plugins/<插件标识>/` (entry assembly, pdb, deps.json, model and resources, `plugin.json`) and installation package `artifacts/<插件标识>-<版本>.zip` are generated. `sdk_version` Take `Version` of the main program project;
4. When building Debug, copy the plug-in directory to `Plugins/` output by the main program Debug to facilitate local debugging. The plug-in still needs to be manually enabled on the plug-in page; `-p:BgiCopyToHost=false` is closed;
5. `dotnet pack` Put the plug-in directory into the package `plugin/`, package type `BetterGIPlugin`, do not declare dependencies, and output to `artifacts/`.

When changes to the main program cause plug-in compilation to fail, it can be directly discovered in the plug-in repository. When building the plug-in, the main program will be compiled at the same time. While the main program is running, its output directory is occupied and needs to be exited first.

## 10. Discovery and loading

### 10.1 Discovery

- Timing: when starting, when entering the plug-in page, when clicking "Refresh", after the installation is completed. Not using `FileSystemWatcher`: Half of the directories copied will be misjudged, and manual refresh is enough.
- Scans read-only manifests, does not load assemblies. Newly discovered plugins are not enabled by default.
- Each plug-in gets a `PluginEntry`: manifest, directory, status, error message, whether it has been loaded, provided implementation, and setting interface.
- Load the entry assembly when enabled, scan the classes with `[PluggableImpl]` (there will also be classes with `[PluginSettingsView]` in the future), and hand them over to `PluggableRegistry` after 8.6 verification. `[UiLanguage]` on the assembly reads and reads the language file when first loaded, handed to `I18nService` when enabled, see [Interface language plug-in](ui-language-plugin.md#54-pluginmanager).

### 10.2 Compatibility check

Check in sequence before enabling. If any item is not satisfied, the status will be "incompatible" and the assembly will not be loaded:

1. `manifest_version` is 1;
2. `sdk_version` Not higher than the current BetterGI version (the functions required by the plug-in may not exist yet);
3. `sdk_version` is not lower than the main program constant `PluginCompatibility.MinSdkVersion`. When the main program makes incompatible modifications to the public type, increase this constant to the current version, and plug-ins compiled with the old development package will uniformly display "plug-in update required";
4. When `max_host_version` is filled in, the current version is not higher than it;
5. The entry assembly exists.

The above checks cannot cover all situations, and binary incompatibilities at runtime are handled by [8.7](#87-二进制不兼容).

### 10.3 Assembly loading

Each plugin uses a separate, non-recyclable `AssemblyLoadContext`:

```csharp
/// <summary>单个插件的程序集加载上下文。主程序能提供的程序集一律交给默认上下文，保证类型一致。</summary>
internal sealed class PluginLoadContext(string pluginId, string entryPath, HostAssemblyResolver host)
    : AssemblyLoadContext($"plugin:{pluginId}", isCollectible: false)
{
    /// <summary>按插件的 deps.json 解析私有依赖。</summary>
    private readonly AssemblyDependencyResolver _resolver = new(entryPath);

    protected override Assembly? Load(AssemblyName name)
    {
        // BetterGI、OpenCvSharp、WPF-UI 等返回 null，由默认上下文从单文件包中加载
        if (host.CanResolve(name)) return null;
        var path = _resolver.ResolveAssemblyToPath(name);
        return path is null ? null : LoadFromAssemblyPath(path);
    }

    protected override IntPtr LoadUnmanagedDll(string name)
    {
        var path = _resolver.ResolveUnmanagedDllToPath(name);
        return path is null ? IntPtr.Zero : LoadUnmanagedDllFromPath(path);
    }
}
```

- When publishing a single file, the main assembly and dependencies are in a single file package and have no corresponding disk files. `HostAssemblyResolver.CanResolve` does not depend on the file path: first check whether there is an assembly with the same name in `AssemblyLoadContext.Default.Assemblies`, and then try `AssemblyLoadContext.Default.LoadFromAssemblyName`. The result is cached by the assembly name.
- The assembly that the main program can provide always uses the version of the main program, ensuring that types such as `IOcrService`, `Mat`, `ObservableObject` are the same type between the plug-in and the main program. Even if there is an assembly with the same name in the plug-in directory, it will not be loaded.
- Packages that are not included in the main program are loaded from the plug-in directory, and each plug-in does not affect each other.
- The main program is self-contained and the plug-in uses the .NET runtime that comes with the main program. The target framework must be consistent with the main program.
- Using `LoadFromAssemblyPath`, PDB can be loaded during debugging. The cost is that the DLL is occupied until the process exits, and upgrading and uninstalling loaded plug-ins require a restart ([Section 14](#14-安装升级卸载)).
- The plug-in's XAML view is loaded via the pack URI `/<程序集名>;component/...` and WPF looks for it by name in the loaded assembly. Requires actual verification of view instantiation and layout in a single-file release; fall back to option C when this is not feasible.

### 10.4 Comparison of loading methods

| Dimensions | A. Independent, non-recyclable context for each plug-in (adopted) | B. Recyclable context, uninstalled when deactivated | C. All loaded into the default context | D. Plug-ins run in independent processes |
| --- | --- | --- | --- | --- |
| Release memory after deactivation | No | Theoretically possible, but in practice it is difficult to guarantee (see below) | No | Yes |
| Replace DLL after deactivation | Restart required | OK when uninstalled successfully | Restart required | OK |
| Plug-in private dependency conflict | Isolation | Isolation | The version loaded first takes effect | Isolation |
| The plug-in provides a WPF interface | Yes, verification is required | Yes, but the interface object will prevent uninstallation | Yes | Cannot be directly embedded in the main window |
| Call OCR, keyboard and mouse, screenshot | Direct call | Direct call | Direct call | Need to transfer images and instructions across processes, high latency |
| Implementation complexity | Low | High, all residual references need to be checked | Minimum | Very high |

Not taking B: The context cannot be unloaded as long as the plugin type is referenced by any static cache, which WPF and common libraries have. After creating the WPF control in the plug-in, the plug-in assembly will not be recycled ([dotnet/runtime#13226](https://github.com/dotnet/runtime/issues/13226)); when Newtonsoft.Json serializes the plug-in type, it will write to the static cache of `TypeDescriptor`, which also prevents uninstallation ([dotnet/runtime#13283](https://github.com/dotnet/runtime/issues/13283)). Dependency property registrations, static events of the main program, and ONNX Runtime sessions also hold references. No error is reported when uninstallation fails, but the memory is not released. Taking this as a feature promise will mislead users.

Therefore, "hot enable and hot shut down" in this design means that the plug-in function can be enabled or disabled without restarting. The assembly remains in memory after deactivation and is reused when it is enabled again.

## 11. Plug-in life cycle

### 11.1 Status

| Status | Meaning | Plug-in page display |
| --- | --- | --- |
| Not enabled | Found, not enabled (may have been loaded) | Switch off |
| Enabled | Implementation has been handed over to the registry | Switch on |
| Deactivated | Waiting for the end of an ongoing call on this plug-in implementation | Switch is unavailable, showing "Waiting for an ongoing call to end" |
| Incompatible | Check for [10.2](#102-兼容性检查) failed | Display reason, switch is not available |
| Loading failed | Loading, verification, `OnEnable` failed, or the runtime binary is incompatible | Exception information is displayed, you can try to enable it again |
| Duplicate ID | Same as the first scanned plug-in ID | Display conflicting directory, switch is unavailable |
| Valid after restart | Upgrade file to be replaced, or registered for uninstallation | Display prompt |

### 11.2 Operation

| Action | Restart required | Procedure |
| --- | --- | --- |
| Enable | No | Compatibility check → Load assembly and verify (first time) → `OnEnable` (when there is an entry class) → Transfer the implementation to the registry → Transfer the interface language to `I18nService` → Write the enablement list. When the saved selection points to this plug-in, the next call will switch to it |
| Deactivate | No | `I18nService` Remove the interface language of the plug-in → Remove the plug-in implementation from the registry → Roll back the affected pluggability → Wait for all calls on the plug-in instance to end and release the instance → `OnDisable` → Remove from the enabled list |
| Enable again | No | Reuse loaded assemblies |
| Install new plugin | No | See [14.1](#141-从本地文件安装) |
| Upgrade unloaded plug-ins | No | Replace directory directly |
| Upgrade loaded plug-ins | Yes | Place new files in `Plugins/.pending/<id>/` and replace them at next startup |
| Uninstall unloaded plug-ins | No | Delete the directory directly |
| Uninstall loaded plug-ins | Postpone file deletion only | Deactivate immediately, directory registered to `PendingCleanupStore`, delete at next startup |
| Option to toggle pluggability | No | The next call takes effect and the old instance is released after the ongoing call ends |

The lease mechanism ensures that activation, deactivation, and switching are safe at any time, so these operations are not restricted during task running. If a call takes a long time when deactivating, the plug-in status will stay in "Deactivating" until the call is completed.

### 11.3 Startup sequence

In `App.OnStartup`, call `PluginManager.Initialize()` (synchronous method) after `InferenceRuntimeService.InitializeAsync()` and before `_host.StartAsync()`:

1. The main instance applies the upgrade file in `Plugins/.pending/`. When the target directory is occupied, it will be retained until next time, and the remaining `Plugins/.staging/` will be cleaned up;
2. Scan `Plugins/`;
3. Press `PluginConfig.EnabledPlugins` to enable them one by one. The failure of a single plug-in only affects itself; plug-ins not found in the enable list are skipped, records are retained, and plug-ins are automatically restored after they are put back.

This step is executed in the interface thread, and the DataTemplate of the plug-in setting interface must be written to `Application.Resources`. Deletions deferred until this launch (`PendingCleanupStore`, for unloading loaded plugins) are performed in the earlier `TryExecutePendingCleanup`. OCR warm-up is performed after the main window is loaded, when the OCR implementation provided by the plug-in is already available. Instances are created on demand, enabling the plug-in itself does not load the model.

### 11.4 Optional entry class

Not implemented yet, not required by the OCR plugin.

Plug-ins that only provide implementation do not require an entry class. Plug-ins that need to do extra work when enabling or deactivating (such as starting background services) can provide a class that implements `IBgiPlugin`, with at most one in the entry assembly:

```csharp
/// <summary>可选的插件入口，用于启用、停用时的额外工作。</summary>
public interface IBgiPlugin
{
    /// <summary>插件启用时调用，在界面线程执行，不要做耗时操作。</summary>
    void OnEnable(IPluginContext context);

    /// <summary>插件停用时调用，此时该插件的实现实例已全部释放。</summary>
    void OnDisable();
}
```

A plug-in may be activated and deactivated multiple times in the same process. The entry object is only created once. The plug-in must ensure that it can be `OnEnable` again after `OnDisable`.

### 11.5 Plug-in context and settings

`IPluginContext`’s `Manifest`, `PluginDirectory`, `DataDirectory`, `Logger`, `Settings` and the plug-in setting interface have been implemented. The plug-in implementation and setting VM can be injected into the constructor `IPluginContext` (the plug-in service container also directly provides `IPluginSettingsStore`). `Settings` is added after the OCR plug-in and does not affect existing plug-ins: the plug-in only uses this interface and does not implement it. The first one to use the settings interface is the Experimental Teleportation plugin ([Section 18](#18-传送改造)).

```csharp
/// <summary>主程序提供给插件的上下文，每个插件一个，可注入实现、设置 VM 和入口类的构造函数。</summary>
public interface IPluginContext
{
    /// <summary>插件清单。</summary>
    PluginManifest Manifest { get; }

    /// <summary>插件安装目录，即 Plugins/&lt;插件标识&gt;，插件资源（如模型）从这里读取。</summary>
    string PluginDirectory { get; }

    /// <summary>插件数据目录，即 User/PluginData/&lt;插件标识&gt;，首次访问时创建。</summary>
    string DataDirectory { get; }

    /// <summary>分类名为 Plugin.&lt;插件标识&gt; 的日志。</summary>
    ILogger Logger { get; }

    /// <summary>插件设置的读写。</summary>
    IPluginSettingsStore Settings { get; }
}

/// <summary>插件设置的读写，文件为 User/PluginData/&lt;插件标识&gt;/settings.json。</summary>
public interface IPluginSettingsStore
{
    /// <summary>读取设置。文件不存在时返回新对象；文件损坏时备份为 .bak 并返回新对象。</summary>
    T Load<T>() where T : class, new();

    /// <summary>立即写入设置，使用临时文件加原子替换。</summary>
    void Save<T>(T settings) where T : class;
}
```

The plug-in setting interface is declared with attributes, marked on the setup VM, with a maximum of one for each plug-in:

```csharp
/// <summary>示例：插件设置 VM，设置弹窗按 VM 类型匹配 MySettingsView。</summary>
[PluginSettingsView(typeof(MySettingsView))]
public partial class MySettingsViewModel(IPluginContext plugin) : ObservableObject
{
    // 属性变化时调用 plugin.Settings.Save(...) 保存
}
```

- The main program registers it with an implicit DataTemplate keyed by the VM type (same as `SoloTaskSettingsTemplates`). The plug-in page displays the "Settings" button for the plug-in that declares the setting interface. After clicking, a new VM is created using the plug-in service container, which is displayed in a separate modal window `PluginSettingsWindow`; the view is created with a no-argument constructor, and `DataContext` is set to VM by `ContentControl` in the window. The template will be retained after deactivation and will not affect use.
- Implementation: `PluginManager` scans `[PluginSettingsView]` when loading the plug-in assembly for the first time, registers the template in `Application.Resources`, and the VM type is recorded in `PluginRuntime.SettingsViewModelType`. Plug-in loading fails when multiple setting interfaces are declared, the VM is an abstract class, and the view does not have a parameterless constructor `FrameworkElement`.
- Pop-up window: `InstalledPluginItemViewModel.OpenSettingsCommand` Every time you create a new VM (`ActivatorUtilities`), you will always read the saved settings; when the creation fails, use `ThemedMessageBox` to prompt the reason, which does not affect the plug-in itself. The window is created by `IPluginSettingsDialogs` (implementation `PluginSettingsDialogs`, singleton registration) of the view layer, and the ViewModel does not reference the window type. The window has a theme enabled, with a width of 640 and a height according to the content (up to 800, scrolling when exceeded). There is only a "Close" button at the bottom: the settings are saved when modified, and there is no confirmation or cancellation. The VM implementing `IDisposable` is released after the window is closed.
- The "Settings" button is only displayed after the plug-in assembly is loaded (after being enabled for the first time): unloaded plug-ins have no way of knowing whether there is a settings interface. Settings can still be opened after the plug-in is deactivated, and plug-ins that have been uninstalled (waiting to be deleted after restarting) will not be displayed.
- `PluginSettingsStore`: When reading, the file does not exist and a new object is returned; when `JsonException`, the file is copied to `settings.json.bak` and the new object is returned; when writing, a temporary file with process number and GUID is first written, and then replaced with `File.Move(..., overwrite: true)`. UTF-8 has no BOM. Read and write serial for the same plugin.
- The plug-in view can only use its own merged resource dictionary and application-level resources (WPF-UI themes, etc.), and cannot rely on the resources of the plug-in page. Local styles inherit WPF-UI default styles through `BasedOn`.
- Set serialization to use `ConfigService.JsonOptions` (System.Text.Json), consistent with the main configuration.
- The selection of pluggable capabilities does not belong to the plug-in settings and is the responsibility of the "Function Selection" on the plug-in page. The plug-in setting interface only displays the plug-in's own parameters.
- The timing of reading the plug-in settings is determined by the plug-in; when the instance needs to be rebuilt after the settings change, the plug-in calls `Pluggable.Reset<T>()`.

## 12. Configuration

`AllConfig` New node:

```csharp
/// <summary>插件与可插拔能力配置</summary>
public PluginConfig PluginConfig { get; set; } = new();
```

```csharp
/// <summary>插件与可插拔能力配置。插件自己的设置存放在 User/PluginData。</summary>
public partial class PluginConfig : ObservableObject
{
    /// <summary>已启用的插件标识。</summary>
    public ObservableCollection<string> EnabledPlugins { get; set; } = [];

    /// <summary>各可插拔能力选中的实现，没有记录的可插拔能力使用默认实现。</summary>
    public ObservableCollection<PluggableSelection> Selections { get; set; } = [];

    // 以下两项随 NuGet 浏览（14.2）一起加入，目前未实现

    /// <summary>NuGet 源的服务索引地址，按顺序查询。</summary>
    public ObservableCollection<string> PackageSources { get; set; } = ["https://api.nuget.org/v3/index.json"];

    /// <summary>浏览和检查更新时是否包含预发布版本。</summary>
    [ObservableProperty] private bool _includePrerelease;
}

/// <summary>一个可插拔能力的选择。</summary>
public partial class PluggableSelection : ObservableObject
{
    /// <summary>可插拔能力标识，如 ocr。</summary>
    [ObservableProperty] private string _pluggableId = string.Empty;

    /// <summary>实现标识，如 ppocr_v5.model。</summary>
    [ObservableProperty] private string _implementationId = string.Empty;
}
```

Choose to save using collections and observable objects. `ConfigChangeTracker` can track additions, deletions and modifications, and there is no need to manually trigger the save.

## 13. Interface

### 13.1 Plug-in page

A new "Plug-in" item is added above "Settings" at the bottom of the navigation bar, the icon is `PuzzlePiece24`, and the page is `PluginsPage`.

> The page has been revised according to [plugin-store.md](plugin-store.md): the two tabs of "Installed" and "Store", the card grid and the plug-in details page, and the function selection has been moved to the details page. The following content in this section records the page before revision and is for reference only.

The implemented page has no labels, from top to bottom: title and "Install from file", "Open plug-in directory", "Refresh" buttons, permission prompts, function selection, and installed plug-ins. Plug-in settings are opened in a separate pop-up window through the "Settings" button in the card title (11.5); the card does not display the plug-in directory, click "Open Directory" when needed. "Browse", source tagging, and checking for updates are implemented with NuGet browsing. What the implemented part looks like:

```text
插件                                       [从文件安装] [打开插件目录] [刷新]
插件可以替换 BetterGI 的部分功能，例如 OCR 模型。启用、停用和切换都不需要重启。
ⓘ 插件拥有与 BetterGI 相同的系统权限（管理员），请只安装可信来源的插件。

功能选择
  OCR 模型                       [ PP-OCRv5 中文 · PaddleOCR V5 中文  ▾ ]
    识别游戏界面文字使用的模型。
    所选实现来自未启用的插件，当前使用 PP-OCRv6。              （回退时显示）
  传送                           [ 实验传送 · 实验传送                 ▾ ]
    大地图传送，以及打开大地图、切换区域、移动和缩放地图等大地图操作。

已安装插件
  ▾ 实验传送
    1.0.0 · BetterGI
    已启用                                              [⚙ 设置]   [开关]
      来自 PR #3697 的实验性传送：……
      提供的功能：传送（实验传送）
      标识：experimental_teleport
      [打开目录]  [主页]  [卸载]

点击“设置”后弹出：
  ┌ ⚙ 实验传送 设置 ─────────────────────────────── ✕ ┐
  │ （插件提供的视图：高级参数开关、参数输入框……）      │
  │ 修改后自动保存。                          [关闭]   │
  └────────────────────────────────────────────────────┘
```

The complete design is divided into three tabs:

```text
插件                                       [从文件安装] [打开插件目录] [刷新]
ⓘ 插件拥有与 BetterGI 相同的系统权限（管理员），请只安装可信来源的插件。

[ 功能选择 ]  [ 已安装 ]  [ 浏览 ]

功能选择
  OCR 模型              [ PP-OCRv5 中文 · PaddleOCR V5 中文         ▾ ]
    识别游戏界面文字使用的模型。
  队伍切换              [ 内置                                       ▾ ]   （改造后自动出现）

已安装
  ▸ [图标] PaddleOCR V5 中文   1.0.0 · BetterGI · 官方      已启用      [开关]
      PP-OCRv5 检测与中文识别模型，也能识别英文和日文。
      提供的功能：OCR 模型（PP-OCRv5 中文）
      [检查更新]  [打开目录]  [主页]  [卸载]
  ▸ [图标] 实验传送            1.0.0 · BetterGI · 官方      已启用  [⚙ 设置]  [开关]

浏览
  [搜索框]                                         [ ] 包含预发布版本
  PaddleOCR V5 中文  BetterGI.Plugin.PpOcrV5  1.0.0  官方  下载 1.2 万   [安装]
  按包标识安装：[                         ]                             [安装]
```

- **Feature Selection**: Generate one row for each pluggable capability in `PluggableRegistry.All`: name, description, select box. Adding new pluggable capabilities does not require page changes.
  - The option text is "Display name · Source", and the source is "built-in" or plug-in name; the description of the selected item is displayed below the selection box.
  - When the saved selection is currently unavailable, an item "<实现标识> (plug-in not enabled)" will be retained in the list and selected, and a fallback prompt will be displayed below. The original selection will not be lost until the user actively changes the selection.
  - When the selected implementation comes from a plug-in with a settings interface, the "Plug-in Settings" button is displayed next to it to open the plug-in's settings pop-up window.
- **Installed**: One `ui:CardExpander` per plugin.
  - Title: icon, name, version, author, source tag (official or third party, see 14.2), status text, "Settings" button (displayed when the plug-in declares the settings interface, opens the settings pop-up window, see 11.5), enable switch;
  - Expand content: Description; Functions provided (implementation names listed by pluggability); Identity; "Check for Updates", "Open Directory", "Home" and "Uninstall" buttons. Do not display the path to the plug-in directory;
  - When there is no plug-in, it displays: "The plug-in has not been installed. You can install it in Browse, or install it from a file."
- **Browse**: Search for plugins from NuGet sources and install them, see [14.2](#142-从-nuget-安装).
- Read-only display bindings explicitly use `Mode=OneWay`. Switches and selection boxes use `Mode=TwoWay` and are executed through commands. If they fail, they will be restored to their original state and the reason will be prompted.
- The interface text provided by the main program uses `{i18n:T ...}`; the name and description provided by the plug-in are displayed as they are.
- Hide the install, update, uninstall buttons and "Browse" tab ([Section 16](#16-多实例)) in child instances.

| ViewModel | Responsibilities |
| --- | --- |
| `PluginsPageViewModel` | Two lists of function selection and installed plug-ins, from file installation, uninstallation, refresh, open directory commands; rescan when entering the page |
| `PluggableItemViewModel` | Single pluggable capability option, current selection, rollback prompt; subscribe to `PluggableRegistry.Changed` yourself, switch back to interface thread refresh. The OCR configuration of the settings page also uses it (13.2) |
| `InstalledPluginItemViewModel` | Display data, status, and enable switch of a single installed plug-in (prompt and restore when failure occurs); `HasSettings` and `OpenSettingsCommand`: Create a new plug-in setting VM and hand it over to `IPluginSettingsDialogs` for pop-up display; check for updates later |
| `PackageSearchViewModel` | NuGet search, installation by package ID, installation progress (to be implemented later) |

### 13.2 Changes to the settings page

The selection of the OCR model remains in its original position: the "OCR Configuration" card of `CommonSettingsPage`.

- Card titles and descriptions remain unchanged. The original "PaddleOCR Model" item was changed to "OCR Model", and the description was changed to "PP-OCRv6 is built into the main program. If you need models in other versions or languages, please install and enable the corresponding OCR plug-in on the plug-in page."
- The drop-down box is replaced with a pluggable selection control: `CommonSettingsPageViewModel.OcrModel` is a `PluggableItemViewModel` (same as each row of the "Function Selection" on the plug-in page), the option is "Display Name · Source", and a prompt is displayed below when going back. The "Manage Plugins" button next to it opens the plugins page.
- The same selection is displayed in both places: the selection is saved in `PluginConfig.Selections`, and `PluggableItemViewModel` subscribes to the `Changed` event of the registry. After any change is made or the plug-in is enabled or disabled, the other one is automatically refreshed; it is also refreshed when entering the settings page.
- Delete `PaddleOcrModelConfigs`, `SelectedPaddleOcrModelConfig`, `PaddleOcrModelConfigChangedCommand` in `CommonSettingsPageViewModel`.
- Removed `GameLangSelectionChangedCommand` from the game language selection box. It is only used to reconstruct OCR when switching languages, now the OCR model is independent of the game language.

Other pluggable capabilities are determined by [Section 2](#2-已确认的决定) and are only provided on the plug-in page. In the future, when a certain pluggable capability also needs to be displayed in its own settings card, just use `PluggableRegistry.GetDescriptor<T>()` to create a `PluggableItemViewModel`. The writing method is the same as OCR.

## 14. Install, upgrade, uninstall

### 14.1 Install from local files

1. Select the `.zip` or `.nupkg` file.
2. Check the compressed package: the total size after decompression does not exceed 1 GB; the entry path cannot be an absolute path and cannot contain `..` to prevent decompression outside the target directory; press [9.3](#93-安装包格式) to find `plugin.json`.
3. Read the manifest and check the compatibility of the identification rules and [10.2](#102-兼容性检查). If incompatible, the reason will be prompted and the process will end.
4. Confirm with `ThemedMessageBox`: Name, logo, version, author, source and permission prompt are displayed. If a plug-in with the same logo already exists, "Current version → New version" will be displayed. If the new version is lower, an additional prompt for downgrade will be displayed.
5. Unzip to `Plugins/.staging/<随机名>/` (on the same disk as the plug-in directory and can be moved directly; clean up the residue when starting), then:
   - New plug-ins or plug-ins that have not been loaded: replace `Plugins/<id>/` and rescan;
   - Loaded plug-ins: moved to `Plugins/.pending/<id>/`, status changed to "effective after restart".
6. After the new plug-in is installed, you will be asked whether to enable it immediately.

### 14.2 Installing from NuGet

> Browsing and checking for updates has been replaced by [plugin-store.md](plugin-store.md)’s JSON index store. This section and 14.3 are only for records; NuGet has been changed to one of the download sources for installation packages in the store index (plugin-store.md 3.1).

Not yet implemented. Currently `.nupkg` can be downloaded and installed from a file (14.1).

Using the NuGet v3 protocol, access sources in `PluginConfig.PackageSources` order:

| Steps | Request | Instructions |
| --- | --- | --- |
| Read service index | `GET {源地址}` | Get the two resource addresses `SearchQueryService` and `PackageBaseAddress/3.0.0`, and the results will be cached in this run |
| Search | `GET {SearchQueryService}?q=…&packageType=BetterGIPlugin&prerelease=…&semVerLevel=2.0.0` | Only return packages with package type `BetterGIPlugin` |
| List versions | `GET {PackageBaseAddress}/{包标识小写}/index.json` | Supported by all v3 sources |
| Download | `GET {PackageBaseAddress}/{包标识小写}/{版本小写}/{包标识小写}.{版本小写}.nupkg` | Downloaded by `IDownloadService`, supports resume and proxy, visible in the download center |

- The latest version is installed by default (only see the official version when `IncludePrerelease` is closed). After downloading continue from 14.1 Step 2. Prompt the reason when the latest version is incompatible, and let the user select another version from the version list.
- Sources without search services (some private sources) can only be "installed by package ID".
- Source tag: nuget.org returns `verified: true` for packages with reserved prefixes. Package IDs starting with `BetterGI.Plugin.` and verified will show "Official", and the rest will show "Third Party". Maintainers are required to apply for prefix reservation ([pending issue 2](#21-待确认问题)) for `BetterGI.` at nuget.org.
- BetterGI does not read dependencies in nupkg and does not install dependent packages ([9.3](#93-安装包格式)).
- JSON requests use the `HttpClientNames.Default` client, following the Network & Proxy settings.

### 14.3 Check for updates

Not implemented yet, implemented with NuGet browsing.

"Check for Updates" in "Installed" will query the version list according to `package_id` in the list. If there is a higher compatible version, "Update to x.y.z" will be displayed. Plugins without `package_id` (such as third-party plugins installed from zip) do not display this button. No automatic updates.

### 14.4 Uninstall

After confirmation, disable the plug-in first. Plug-ins that have not been loaded will delete the directory directly; plug-ins that have been loaded will register the directory to `PendingCleanupStore` and delete it the next time it is started. `User/PluginData/<id>/` Reserved, the confirmation box indicates its location.

### 14.5 Manual installation

Copy the plug-in directory to `Plugins/` and click "Refresh". Manually copied plug-ins are also not enabled by default.

## 15. Security

Plugins are plain .NET code that run with administrator privileges in the BetterGI process and can do anything the main program can do. .NET does not have an in-process sandbox available. This design does not attempt isolation, but rather lets users know what they are running:

- Newly discovered and newly installed plug-ins are not enabled by default and must be turned on by the user. There is a permanent permission prompt on the plug-in page, and there is also a permission prompt in the installation confirmation box. The "display permission prompt again when enabled for the first time" in the original design has not yet been implemented.
- Check the compressed package path during installation and refuse to decompress outside the target directory; verify again when decompressing.
- The plug-in page distinguishes between "official" and "third-party" (14.2). Third-party plug-ins will additionally prompt "This plug-in is not officially released by BetterGI" in the installation confirmation box. Implemented with NuGet browsing.
- The plug-in code is not automatically downloaded or updated, and installation and updates require user clicks and confirmation.
- Record the plug-in ID, version, entry assembly path and SHA256 in the log when loading to facilitate troubleshooting.

## 16. Multiple instances

- Each instance process individually scans and loads plugins, enabling the list and selecting from the configuration used by that instance.
- Installation, update, and uninstallation are only provided on the plug-in page of the main instance. Other instances may be using the plug-in file, so the upgrade and uninstallation of the loaded plug-in are postponed until the next startup of the main instance; the file is still occupied until the next time.
- `Plugins/.pending/` is only handled by the master instance on startup.

## 17. OCR Transformation

OCR is the first pluggable capability to be retrofitted with [Section 7](#7-可插拔能力改造配方).

### 17.1 Plugability and default implementation

`IOcrService` is already an interface. All methods return ordinary values ​​and meet the rules of 7.5. Add features directly:

```csharp
/// <summary>OCR 服务。实时触发器和任务会同时调用，实现必须线程安全。</summary>
[Pluggable("ocr", "OCR 模型", Description = "识别游戏界面文字使用的模型。")]
public interface IOcrService
{
    // 现有的 Ocr、OcrWithoutDetector、OcrResult 不变
}
```

```csharp
/// <summary>内置的 PP-OCRv6 模型，是 OCR 可插拔能力的默认实现。</summary>
[PluggableImpl("ppocr_v6", "PP-OCRv6", IsDefault = true, Description = "主程序内置的模型。")]
public sealed class PpOcrV6Service(BgiOnnxSessionFactory sessions)
    : PaddleOcrService(sessions, PaddleOcrService.PaddleOcrModelType.V6);
```

to this end:

- The `PaddleOcrService(BgiOnnxSessionFactory, PaddleOcrModelType)` constructor is changed from `internal` to `public`, and the `PaddleOcrModelType.Create` is changed from `private` to `public`. The plug-in uses them to assemble its own model;
- `App.xaml.cs` registers `services.AddTransient(sp => sp.GetRequiredService<BgiOnnxFactory>().ForCurrentRuntime())`, and the implementation can directly inject `BgiOnnxSessionFactory` that binds the current inference runtime.

### 17.2 OcrFactory

`OcrFactory` Reserved as DI singleton and static facade, about 60 `OcrFactory.Paddle` calls do not need to be changed:

| Members | After transformation |
| --- | --- |
| `static Paddle` | `Pluggable.Get<IOcrService>()` |
| `PaddleOcr` | The `IOcrService` proxy injected by the constructor is the same object as `Pluggable.Get<IOcrService>()` |
| `ActiveModelType` | Changed to `ActiveModelName`, which is the display name of the currently used implementation |
| Added `CreateDetached(BgiOnnxSessionFactory)` | `PluggableRegistry.CreateDetached<IOcrService>([sessions])` for diagnostics to create independent instances. `OcrFactory` Originally needs to be injected into the registry to read `ActiveModelName`. It is used directly here without going through the static entry |
| `Unload`, `ResolveModelType`, Game Language Read, `Dispose` and Terminator | Removed. Instances are created and released by the registry |

The OCR object saved by the caller is now a proxy, and the released instance ([8.3](#83-代理实例与租约)) will no longer be obtained when switching models.

User changes:

- `InferenceModelDiagnostics`: The verification is changed to `ocr.CreateDetached(factory.ForOcrValidation())`, the speed test is changed to `ocr.CreateDetached(factory)`, the test pictures are uniformly used `PaddleOcrModelType.TestImagePath`, and the speed test description is used `ActiveModelName`;
- `QuestVoiceOcrEngine.Describe`: The model name is changed to `ActiveModelName`, and the "Follow Settings → OCR Configuration → PaddleOCR Model and Game Language" in the class annotation is changed to "Follow Settings → OCR Configuration → OCR Model".

### 17.3 Delete

| Delete | Description |
| --- | --- |
| `PaddleOcrModelType.V4`, `V4En`, `V5`, `V5Latin`, `V5Eslav`, `V5Korean`, `FromCultureInfo`, `FromCultureInfoV4`, `TestNumberImagePath` | Each model has been moved into the corresponding plug-in; automatic selection according to the game language is no longer available |
| 8 V4, V5 models in `BgiOnnxModel` | Same as above |
| `OcrVersionConfig.PpOcrV3`, `PpOcrV4`, `PpOcrV5` | The plug-in is defined by itself, and the parameters are the same as V6 |
| `PaddleOcrModelConfig` enums, `OtherConfig.Ocr` classes, `OtherConfig.OcrConfig` properties | Not migrated. The old `ocrConfig` field in the configuration file is ignored when reading and disappears when saving next time; all users use V6 |
| The logic of forced switching to V6 in the alpha version in `MainWindowViewModel` | The default is V6 |
| The model drop-down box and game language switching command listed by enumeration in the settings page OCR card | The card is retained, and the drop-down box is replaced with a pluggable selection control, see [13.2](#132-设置页的改动) |

`PaddleFixture` in the unit test is changed to always return V6, and the two parameters of `Get` are retained only for compatibility with existing use cases; the use cases are not deleted.

### 17.4 OCR plug-in

One plugin per "version + language", in the `bettergi-plugins` repository ([9.6](#96-插件仓库-bettergi-plugins)). Each plug-in has only one implementation, and the implementation name is unified as `model`. There is no entry class and setting interface:

| Plug-in ID | Project | Name | Detection model | Recognition model | Warm-up map | Installation package size |
| --- | --- | --- | --- | --- | --- | --- |
| `ppocr_v4` | `BetterGI.Plugin.PpOcrV4` | PaddleOCR V4 Chinese | `Det/V4/PP-OCRv4_mobile_det_infer` | `Rec/V4/PP-OCRv4_mobile_rec_infer` | Main program comes with | 14.4 MB |
| `ppocr_v4_en` | `BetterGI.Plugin.PpOcrV4En` | PaddleOCR V4 English | Same as above | `Rec/V4/en_PP-OCRv4_mobile_rec_infer` | Plug-in comes with `test_pp_ocr_number.png` | 11.5 MB |
| `ppocr_v5` | `BetterGI.Plugin.PpOcrV5` | PaddleOCR V5 Chinese | `Det/V5/PP-OCRv5_mobile_det_infer` | `Rec/V5/PP-OCRv5_mobile_rec_infer` | Main program comes with | 18.7 MB |
| `ppocr_v5_latin` | `BetterGI.Plugin.PpOcrV5Latin` | PaddleOCR V5 Latin | Same as above | `Rec/V5/latin_PP-OCRv5_mobile_rec_infer` | Main program comes with | 11.8 MB |
| `ppocr_v5_eslav` | `BetterGI.Plugin.PpOcrV5Eslav` | PaddleOCR V5 Cyrillic | Same as above | `Rec/V5/eslav_PP-OCRv5_mobile_rec_infer` | Main program comes with | 11.9 MB |
| `ppocr_v5_korean` | `BetterGI.Plugin.PpOcrV5Korean` | PaddleOCR V5 Korean | Same as above | `Rec/V5/korean_PP-OCRv5_mobile_rec_infer` | Main program comes with | 12.9 MB |

The model and warm-up map correspond one-to-one with `PaddleOcrModelType.V4`, `V4En`, `V5`, `V5Latin`, `V5Eslav`, and `V5Korean` before transformation.

Implement writing method (taking Korean as an example):

```csharp
/// <summary>PP-OCRv5 检测与韩文识别模型。实现标识为 ppocr_v5_korean.model。</summary>
[PluggableImpl("model", "PP-OCRv5 韩文", Description = "PP-OCRv5 检测与韩文识别模型。")]
public sealed class PpOcrV5KoreanService(BgiOnnxSessionFactory sessions, IPluginContext plugin)
    : PaddleOcrService(sessions, PpOcrModels.Create(plugin, "PP-OCRv5",
        "PpOcrDetV5", @"Det\V5\PP-OCRv5_mobile_det_infer",
        "PpOcrRecV5Korean", @"Rec\V5\korean_PP-OCRv5_mobile_rec_infer"));
```

- `PpOcrModels` (`src/Shared/PpOcrModels.cs`) uses `PaddleOcrModelType.Create` to combine the detection and recognition models under the plug-in directory `Models/PaddleOCR/`, and define the version parameters of V4 and V5 (the same as V6). The public constructor of `BgiOnnxModel` can directly receive the absolute path (`ModalPath` uses `Path.Combine` and returns it directly when the second parameter is an absolute path).
- Only when the model name follows `PpOcrDetV4`, `PpOcrRecV4En`, `PpOcrRecV5Korean`, etc., can the OCR CPU thread strategy in the hardware acceleration settings be used (identified by the `PpOcrDet`, `PpOcrRec` prefix).
- The project file uses `BgiPaddleOcrModel` to declare the required model directory, `BgiPaddleOcrFile` to declare a single file, and `Directory.Build.targets` copied from the `BetterGI.Assets.Model` 1.0.39 package. The model directory in C# must be consistent with the project file. There is no need to create a new resource package or add a new `BetterGenshinImpact/Assets` directory.

### 17.5 Resource Package and Release

- The main program is upgraded to the new version `BetterGI.Assets.Model` which removes all V4 and V5 files. The main program is reduced by about 74 MB. According to the warehouse agreement, the resource package is manually modified and released by the maintainer; before the new package is released, these files are still in the main program output, but they are no longer used.
- Plug-ins are built and released in the `bettergi-plugins` repository, version independent, and are only improved when the plug-in is changed. The CI of the plug-in repository has not been configured yet. When publishing in the future:
  1. Build all plug-ins and use `artifacts/*.zip` as a release attachment;
  2. `dotnet pack` and push `BetterGI.Plugin.PpOcr*` to NuGet.
- `publish.yml` of the main program will be packaged and pushed to `BetterGI.PluginSdk` in the future (the version is the same as BetterGI) and will not be changed this time.
- The complete installation package does not pre-install plug-ins.

### 17.6 Modify files

| Documentation | Changes |
| --- | --- |
| `Core/Recognition/OCR/IOcrService.cs` | Add `[Pluggable]`, comment to indicate thread requirements |
| `Core/Recognition/OCR/PpOcrV6Service.cs`(new) | Default implementation |
| `Core/Recognition/OCR/OcrFactory.cs` | Changed to facade (17.2) |
| `Core/Recognition/OCR/Paddle/PaddleOcrService.cs` | Remove V4, V5 and language selection, expose constructors and `Create` |
| `Core/Recognition/ONNX/BgiOnnxModel.cs`, `Core/Recognition/OCR/Engine/OcrVersionConfig.cs` | Delete V3, V4, V5 |
| `Core/Recognition/PaddleOcrModelConfig.cs` | Delete |
| `Core/Config/OtherConfig.cs` | Delete `Ocr` class and `OcrConfig` attribute |
| `Core/Config/AllConfig.cs`, `Core/Config/PluginConfig.cs` (new) | Plug-in configuration node |
| `Core/Recognition/ONNX/InferenceModelDiagnostics.cs`, `GameTask/QuestVoice/Features/Ocr/QuestVoiceOcrEngine.cs` | See 17.2 |
| `View/Pages/CommonSettingsPage.xaml`, `ViewModel/Pages/CommonSettingsPageViewModel.cs` | See 13.2 |
| `ViewModel/MainWindowViewModel.cs` | Delete alpha version and force switch to V6 |
| `App.xaml.cs` | Create a registry and register the agent, `PluginManager`, plug-in page, `BgiOnnxSessionFactory`; called at startup `PluginManager.Initialize()` |
| `View/MainWindow.xaml` | Add the “Plugins” navigation item above “Settings” |
| `GlobalUsing.cs` | `global using BetterGenshinImpact.Core.Plugins;` |
| `Test/BetterGenshinImpact.UnitTest/.../OCRTests/PaddleFixture.cs` | Changed to V6 |
| `BetterGenshinImpact.csproj` | Later: Enable `ProduceReferenceAssembly` (required for development package); upgrade after new resource package is released `BetterGI.Assets.Model` |

## 18. Teleport transformation

Teleportation is the second pluggable capability after OCR and is used to make [PR #3697](https://github.com/babalae/better-genshin-impact/pull/3697)'s experimental teleportation a plug-in. The method is to replace it as a whole: put all the public methods of `TpTask` into interface `ITpTask`, and the plug-in copies the entire `TpTask.cs` and rewrites it into its own implementation.

### 18.1 Interface

| Type | Location | Function |
| --- | --- | --- |
| `ITpTask` (normal interface, not pluggable) | `GameTask/AutoTrackPath/ITpTask.cs` | `TpTask` All public methods of: `Tp`, `TpToStatueOfTheSeven`, `OpenBigMapUi`, `CheckInBigMapUi`, `MoveMapTo`, `ClickMapPoint`, `MouseClickAndMove`, `AdjustMapZoomLevel` , `GetPositionFromBigMap`, `GetPositionFromBigMapNullable`, `GetBigMapRect`, `GetBigMapCenterPoint`, `GetNearestNTpPoints`, `SwitchRecentlyCountryMap`, `SwitchArea`, `GetBigMapZoomLevel`. Marked obsolete `AdjustMapZoomLevel(int)` remains in `TpTask` and is not put into the interface |
| `ITpTaskFactory` (pluggable capability, identification `teleport`, display name "Transfer") | `GameTask/AutoTrackPath/ITpTaskFactory.cs` | `ITpTask Create(GameRuntime runtime, AllConfig config, CancellationToken ct)` |
| `BuiltinTpTaskFactory` (`builtin.standard`, "Built-in teleport", default) | `GameTask/AutoTrackPath/BuiltinTpTaskFactory.cs` | Return `new TpTask(runtime, config, ct)` |

Pluggable capabilities are factories and not `ITpTask` itself: `TpTask` has instance state (bound runtime and cancellation tokens, country center remembered after switching regions, scaling calibration), and the caller will hold the instance for successive calls (Leyline Flower stores it in a field, path tracing passes it to the next step). The agent with pluggable capabilities exists for a long time, and the calling context must be passed in through method parameters (7.5 Rule 3). To directly make `ITpTask` pluggable, a running environment and a cancellation token must be added to each method, and the instance state is nowhere to be saved.

Relation to Section 7 Recipes:

- Rule 4: `Create` The returned instance only depends on the passed parameters and does not depend on the factory instance. Plug-in assemblies are not uninstalled (10.4). Instances created after the plug-in is deactivated can still be used until the end of the task. After that, newly created instances use the default implementation.
- Rule 6 (the granularity should be coarse): The method of `ITpTask` is very fine, but it is not pluggable. All calls in a task fall on the same implementation, and there will be no mixed combination of built-in and plug-ins.
- The call to `ITpTask` does not go through a proxy, has no lease, and binary incompatibility exceptions occurring in the call will not trigger `Incompatible` (8.7). `ITpTask` When a new method is added but the plug-in is not implemented, the first time `Create` loads the plug-in type will throw `TypeLoadException`. This step goes through the proxy and the plug-in is deactivated as incompatible.

Solution not adopted: Open replaceable steps in `TpTask` (open map, switch areas, drag, zoom, confirm transfer, etc.), and the plug-in only rewrites the steps and reuses the original process. There are few changes to the plug-in, but `TpTask` A large number of internal capabilities need to be opened up for the plug-in, and the timing, caching, and click correction changed in the PR cannot be completely migrated. The wholesale replacement leaves `TpTask` of the main program almost unchanged, at the cost of manually synchronizing the copy in the plugin.

### 18.2 TpTask and call site

- `TpTask` has only changed three things: the implementation of `ITpTask`; the constructor is changed to `internal`, and all the main programs are created by the factory; `SwitchArea` is changed from `internal` to `public` (interface method). Built-in teleportation behaves the same as before the revamp.
- Call points: 29 `new TpTask(runtime, config, ct)` in 12 files were changed to `Pluggable.Get<ITpTaskFactory>().Create(runtime, config, ct)`; fields and parameters of saved instances were changed to `ITpTask` type (parameters of `AutoLeyLineOutcropTask._tpTask`, `PathExecutor.TryGetExpeditionRewardsDispatch`). Involving scripts `Genshin`, path tracing `PathExecutor`, `AutoTrackPathTask`, automatic secret realm, BOSS, leyline flower, dust song pot, receiving rewards, stamina plan, switching characters, `Avatar` health recovery and shortcut key page.
- `TpTask.Tp` is newly created internally for timeout. `TpTask` does not go through the factory and is still a built-in implementation.

### 18.3 Experimental teleportation plug-in

Plug-in is in `src/BetterGI.Plugin.ExperimentalTeleport/` of repository `bettergi-plugins`, plug-in ID `experimental_teleport`, implements `experimental_teleport.state_machine` ("Experimental Delivery").

- `ExperimentalTpTaskFactory`: Read the plug-in settings each time `Create`, calculate the parameters according to the settings and the main program "Transfer Operation Speed", load the plug-in material, and return the new `ExperimentalTpTask`.
- `ExperimentalTpTask`: A complete copy of `TpTask.cs` in the PR, changed to the current running environment of the main program, removing the experimental mode switch, fixedly using experimental mode, and deleting code that is only used in non-experimental mode. `OpenBigMapUi`, `SwitchArea`, `AdjustMapZoomLevel`, etc. that are directly called by other tasks also use experimental behavior. Timeout estimates and "undeliverable" retries in PR `ExperimentalTeleportTask` were merged into `Tp`.
- The page state machine, drag and zoom sliders are in `ExperimentalTeleportUiStateMachine` and `MapDragger` respectively, copied from PR’s class of the same name and `ExperimentalTeleportDrag`.
- Setting interface `ExperimentalTeleportSettingsView`: Advanced parameter switch, 10 parameters, detailed log, restore to default; when advanced parameters are not enabled, the value automatically calculated according to the operating speed is displayed.
- Materials (transfer unavailable prompts, area list templates) come from PR and are placed in the plugin directory `Assets/1920x1080/`. Build with `BgiPluginContent` copy (9.6).

Which capabilities have been migrated, which have not been migrated, and the behavioral differences with PR, see `README.md` in the plug-in directory.

### 18.4 Modify files

| Documentation | Changes |
| --- | --- |
| `GameTask/AutoTrackPath/ITpTask.cs`, `ITpTaskFactory.cs`, `BuiltinTpTaskFactory.cs` (new) | Transfer task interface, pluggable capability and built-in implementation |
| `GameTask/AutoTrackPath/TpTask.cs` | Implement `ITpTask`, the constructor is changed to `internal`, `SwitchArea` is changed to `public` |
| `Core/Script/Dependence/Genshin.cs`, `GameTask/AutoPathing/PathExecutor.cs`, `GameTask/AutoTrackPath/AutoTrackPathTask.cs`, `GameTask/AutoDomain/AutoDomainTask.cs`, `GameTask/AutoBoss/AutoBossTask.cs`, `GameTask/AutoLeyLineOutcrop/AutoLeyLineOutcropTask.cs`, `GameTask/AutoFight/Model/Avatar.cs`, `GameTask/Common/Job/CheckRewardsTask.cs`, `GoToSereniteaPotTask.cs`, `SwitchCharacterStateMachineTask.cs`, `GameTask/ResinPlan/ResinPlanTask.cs`, `ViewModel/Pages/HotKeyPageViewModel.cs` | Sutra `ITpTaskFactory` Creating a Teleport Mission (18.2) |
| `Core/Plugins/IPluginContext.cs`, `IPluginSettingsStore.cs`, `PluginSettingsViewAttribute.cs` | Plug-in settings |
| `Core/Plugins/Hosting/PluginRuntime.cs`, `PluginSettingsStore.cs`, `PluginManager.cs` | Setting storage, setting interface registration (11.5) |
| `ViewModel/Pages/Plugins/InstalledPluginItemViewModel.cs`, `PluginsPageViewModel.cs`, `IPluginSettingsDialogs.cs` (new), `View/Pages/PluginsPage.xaml` | The "Settings" button in the card title no longer displays the plug-in directory (13.1) |
| `View/Windows/PluginSettingsWindow.xaml`, `PluginSettingsDialogs.cs` (new), `App.xaml.cs` | Plug-in setting pop-up window and registration (11.5) |

## 19. Implementation steps

| Steps | Content | Acceptance | Status |
| --- | --- | --- | --- |
| 1. Pluggable mechanism and OCR transformation | `Core/Plugins/` Root namespace `Pluggable` and two features, `Core/Plugins/Pluggables/` registry, agent and lease, startup verification, `PluginConfig`, `GlobalUsing.cs`; OCR transformation according to Section 17, the main program only retains V6 | Compiled and passed; the temporary test covers the rules of startup verification, the lease is released after zeroing, the lease is returned after the `Task` method is completed, rolled back and restored, and deleted after verification; OCR is normal and V6 is used; the old configuration file is read normally; `Reset<IOcrService>()` does not appear repeatedly during real-time triggering and running; `ObjectDisposedException` is normal; OCR verification and speed measurement of the hardware acceleration page are normal | Implemented, pending in-program acceptance |
| 2. Plug-in loading | `Core/Plugins/` The plug-in interface of the root namespace, `PluginManager`, `PluginLoadContext` under `Core/Plugins/Hosting/`, plug-in service container, setting interface registration, optional entry class, and startup process. Verify with a temporary sample plug-in and delete it after verification | The sample plug-in can be enabled, disabled, and enabled again without restarting; it is incompatible, fails to load, and the logo is repeatedly displayed in the correct state; the sample setting interface can be instantiated, and the theme style and layout are normal; when it comes with an assembly with the same name as the main program, use the version of the main program; the above is manually verified once in a single-file release version | Partial implementation: the entry class is not implemented; the setting interface and setting storage are implemented (verified by the experimental transmission plug-in) |
| 3. Plug-in page | Navigation items, three tabs, install from file (zip, nupkg), uninstall, refresh, open directory, `.pending` upgrade and delayed deletion | Appear in the list after installation and can be enabled; Reject when compressing a path containing `..`; Uninstall the loaded plug-in, and the directory will be deleted after restart; Upgrade the loaded plug-in, it will take effect after restart; After adding a temporary pluggable capability, the "Function Selection" automatically appears with a corresponding line | Partially implemented: no tags and "browse", the rest is implemented |
| 4. Development kits and OCR plug-ins | `BetterGI.PluginSdk` Projects and targets; `bettergi-plugins` 6 OCR plug-ins in the warehouse | The model names in the logs after the implementation of 6 plug-ins are selected are correct, and the recognition results are consistent with the corresponding models before the transformation; after deactivating the plug-in, it will roll back to V6 and prompt, and the original selection will be restored after enabling it again; `dotnet pack` The generated nupkg can be installed from the file; only reference the development package nupkg The sample project can be compiled and loaded | OCR plug-in has been implemented; the development package has not been implemented |
| 5. NuGet installation | Browse, install by package ID, check for updates; CI pushes development packages and plug-ins, and additional plug-in installation packages | Can search, install, and update OCR plug-ins from nuget.org; download is interrupted and then uploaded; incompatible versions are prompted and other versions can be selected | Not implemented |
| 6. Resource package | The maintainer released the removal of `BetterGI.Assets.Model` for V4 and V5, and the main program upgrade reference | The main program output no longer has V4 and V5 models; the plug-in model file is complete | The maintainer will release a new resource package |
| 7. Subsequent pluggable capabilities | Transform one by one according to Section 7, and submit each pluggable capability separately. Teleportation has been revamped (section 18), and the script's large map movements (`moveMapTo`, `clickMapPoint`) have been replaced with `ITpTask`. The remaining candidates: team switching (10 calls in 7 files), map feature matching (`"SIFT"`, `"TemplateMatch"` changed to built-in implementation), automatic text picking up recognition (Paddle, Yap) | The built-in implementation behavior is consistent with that before the transformation; the corresponding pluggable capabilities will automatically appear on the plug-in page | The transfer has been implemented and is pending in-game acceptance; the rest will not be done |

Steps 1 to 6 complete the OCR requirements and plug-in system, and step 7 continues as needed.

### 19.1 Implementation records

The first time, the parts required for OCR plug-in were implemented, and the second time, the plug-in setting interface and transmission transformation were implemented (Section 18). Differences from the above design:

| Item | Implementation |
| --- | --- |
| Plug-in development location | Independent warehouse `bettergi-plugins`, not under `Plugins/` of the main program warehouse (9.6) |
| OCR plugin | 6, one for each "version + language", replacing the single `ppocr` plugin of the original design (17.4) |
| Plug-in setting interface, `IPluginSettingsStore` | Implemented in the second implementation (11.5), the "Settings" button in the plug-in card title opens a separate pop-up window; the "Plug-in Settings" button in "Function Selection" is not implemented |
| Plug-in directory | The installed plug-in card does not display the directory path, and the "Open directory" button is retained (13.1) |
| `IBgiPlugin` Entry class | Not implemented, not needed for existing plug-ins (11.4) |
| Transfer pluggable capabilities | Pluggable capabilities are factory `ITpTaskFactory`, `ITpTask` contains all exposed methods of `TpTask`; experimental transfer plugin copies entire `TpTask.cs` rewrite (section 18), in `bettergi-plugins` |
| Resource files that come with the plug-in | New build items in the plug-in repository `BgiPluginContent`; `BgiIncludeSharedSource` allow plug-ins that do not require OCR shared source code to skip it; plug-ins that do not declare a model no longer reference empty entries for model batch processing (9.6) |
| Development package `BetterGI.PluginSdk`, NuGet browsing, checking for updates, source tags | Not implemented (9.4, 14.2, 14.3); `PackageSources`, `IncludePrerelease` not added in `PluginConfig` |
| Plug-in page | No labels, function selection and installed plug-ins are arranged up and down (13.1); plug-in icons are not displayed |
| Selection of OCR model | Remain in the original "OCR Configuration" card on the settings page, and the "Function Selection" on the plug-in page displays the same selection (13.2) |
| Permission prompt when enabled for the first time | Not implemented, rely on resident prompt and installation confirmation box (Section 15) |
| Temporary directory during installation | Use `Plugins/.staging/`, do not use `ITempFileService`: It is on the same disk as the plug-in directory and can be moved directly |
| Replacement points for testing | `PluggableRegistry.Logger` and `PluggableRegistry.Services` are internal writable attributes. By default, the log and service container of the main program are taken. There is no need to start the main program after replacement during testing |
| `OcrFactory.CreateDetached` | Directly call the injected `PluggableRegistry` without going through static entry (17.2) |

Verification status:

- 主程序解决方案编译通过，插件仓库 6 个插件编译通过，生成插件目录、zip 安装包，`dotnet pack` 生成的 nupkg 结构正确。运行中的 BetterGI 占用了主程序 Debug 输出目录，验证时把输出放到临时目录。
- Temporary verification test (deleted after running) passed:
  - After switching implementation, the asynchronous call in progress is completed on the old instance, and the old instance is released after completion; select write `PluginConfig.Selections`;
  - The 6 plug-ins are read from the zip and pass the compatibility check. After decompression, they are loaded by independent loading context, and the registration is `<插件标识>.model`. After selection, OCR is completed by the agent; after deactivation, it rolls back and the saved selection remains unchanged, and is restored after re-registration;
  - The plug-in page is actually instantiated and laid out: the OCR line appears for function selection, and the plug-in name and switch appear for installed plug-ins.
- Among the existing use cases using the OCR fixture, `PaddleOcrServiceTests` all passed after switching to V6 (including French, Italian, Traditional Chinese, and English use cases). `ResinStatusTests`, `GridScreenTests`, `BehavioursTests` Use the relative path `..\..\..\Assets` to read the test image. When the output is placed in the temporary directory, it reads an empty image and fails. It needs to be rerun in the normal output directory. Among them, `ResinStatusTests` has a use case marked V4. It originally verified the V4 model. The result after switching to V6 must be confirmed during the rerun. `AutoArtifactSalvageTaskTests` Originally marked as skipped.
- The second implemented temporary verification test (which was deleted after running) passed:
  - "Transfer" appears in the main program registry, the interface is `ITpTaskFactory`, the only built-in implementation is the default `builtin.standard`, and `BuiltinTpTaskFactory` is created; `TpTask` implements all the methods of `ITpTask` by itself;
  - The experimental transmission plug-in is loaded through the independent loading context and registered as `experimental_teleport.state_machine`. After selection, `ExperimentalTpTaskFactory` is created; `ExperimentalTpTask` implements all the methods of `ITpTask`; when calling `Create`, the plug-in settings, parameters and plug-in materials are loaded successfully. There is no service container of the main program in the unit test. The construction of `TpTask` and `ExperimentalTpTask` stops at `TpTaskParam` where the localizer is taken. The construction of the state machine and drag object is not executed in the test;
  - Parameter calculation is consistent with PR: the default speed is 3, 50, 100, 500, 5000, 2000, 25, 150 ms, doubled at the operating speed of 40 ms, and lowered at 2 ms; non-positive numbers in advanced parameters return to the default value;
  - Drag the geometry only for calculation without moving the mouse: drag once to reach the judgment, safe click area, upper left corner menu and the danger zone of the bottom button;
  - Setting storage: read and write round trip, UTF-8 no BOM, no residual temporary files, damaged file backup is `.bak`;
  - The plug-in page is actually instantiated and laid out: the XAML view of the plug-in is instantiated from the plug-in loading context, the DataContext is the setting VM, and the content is stretched horizontally; after opening the advanced parameters, 10 numeric input boxes are displayed, the modifications are saved immediately, the VM is re-created and the saved values ​​are read, and "restore default parameters" takes effect.
  - After changing to a pop-up window: the "Settings" button appears in the card title, there is a logo, no directory, and the settings view is no longer embedded in the expanded content; every time you click "Settings" to create a new VM, it will be handed over to the pop-up window; it can still be opened after deactivation and hidden after uninstalling; `PluginSettingsWindow` After instantiation, the plug-in view is stretched horizontally by 640 in the window, the title and close button are normal, and the content becomes taller after turning on the advanced parameters. The display of the window (theme background, height adjustment according to the content) depends on the configuration of the main program. In the test, only the content layout was done, and there was no actual pop-up.
- The teleportation only verified the compilation and the above offline logic, and did not run in the game; the built-in teleportation only changed the declaration and two visibility of `TpTask`, and the call point was changed to factory creation, which needs to be returned once in the game.
- Without starting the main program: interaction, activation and deactivation of the plug-in page, installation and uninstallation from files, upgrade and deletion after restart, OCR verification and speed measurement of the hardware acceleration page, plug-in loading (including plug-in XAML) in the single-file release version, and in-game performance of experimental transfers all require manual acceptance.

## 20. Risks

| Risk | Impact | Response |
| --- | --- | --- |
| WPF has problems loading plug-in XAML in single-file publishing and custom loading context | The plug-in setting interface cannot be displayed | Step 2 is verified in the release version; when this is not feasible, load to the default context ([10.4](#104-加载方式对比) Option C), only losing private dependency isolation |
| Assemblies in single-file packages cannot be parsed correctly by the plugin context | Plug-in loading fails or types are inconsistent | `HostAssemblyResolver` Does not rely on file paths (10.3), step 2 to verify in release version |
| Changes in public members of the main program cause plug-ins to become invalid | Third-party plug-ins fail to load or call in new versions | The reference assembly limits plug-ins to only use public members; `MinSdkVersion` check; runtime incompatibility automatically deactivates and prompts; official plug-ins are compiled with the main program |
| `DispatchProxy` Depends on runtime code generation | The agent is unavailable after enabling clipping or AOT | The main program currently does not enable clipping and AOT; when enabled in the future, it needs to be changed to the source generator to generate the agent |
| Plug-in code runs with administrator privileges | Malicious plug-ins can control the entire computer | Not enabled by default, permanent prompts and installation prompts, distinguish between official and third-party in the future, no automatic updates (Section 15) |
| Whether the updater retains `Plugins/` Table of Contents | Plugins are lost after upgrading BetterGI | `Plugins/OnnxRuntime` Already rely on this; check the coverage and cleanup rules of the updater when implementing |
| Access to nuget.org is slow for some users | Online installation fails | The download service supports resume downloads and proxies; other sources can be added; the plug-in nupkg also serves as a release attachment |
| Users who originally chose V4, V5 and language models will be upgraded to V6 | Changes in recognition effects | Confirmed decision; Prompt to install the corresponding OCR plug-in in the release notes |
| Building the plug-in will compile the main program at the same time | The output directory is occupied when the main program is running, and the plug-in build fails | Exit the main program first; when a development package is available later, the plug-in will reference the development package and no longer compile the main program |

## 21. Issues to be confirmed

1. The default NuGet source is only nuget.org. Is it necessary to add a domestically accessible alternative source (such as CNB's product library)?
2. Do you want to reserve the prefix `BetterGI.` on nuget.org for marking official plugins? Which account should be used to release development packages and official plug-ins?
3. Is the alpha version also released `BetterGI.PluginSdk` (version number with alpha suffix)? If released, third-party plug-ins can be adapted in advance, but plug-ins compiled with the alpha development package can only run on this alpha version and higher.
