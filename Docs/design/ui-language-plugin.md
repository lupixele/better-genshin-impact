# Interface language plug-in (including Italian migration)

Status: Version 1, implemented (2026-11-17), the main program and plug-ins have been compiled and passed, pending interface acceptance. See [8.1](#81-实施记录) for differences in implementation and design.
Related documents: [Plug-in system](plugin-system.md) · [I18nSync tool](../../Build/BetterGenshinImpact.I18nSync/README.md)

## 1. Goal

1. The plug-in can provide a language for the software interface: after the plug-in is enabled, the language will appear in the "Interface Language" drop-down box on the settings page. Select it to switch; it will fall back after deactivation, and no restart is required.
2. The plug-in can cover the translation of the built-in languages ​​of the main program (such as `en`, `ja`), and you do not have to wait for the release of the main program to update the translation in the future.
3. The Italian language was moved out of the main program and changed to plugin `lang_it` in the `bettergi-plugins` repository.

## 2. Confirmed decision

| Question | Decision |
| --- | --- |
| Plug-in form | Assembly + feature declaration. The plug-in brings the entry assembly as usual, uses the assembly feature `[assembly: UiLanguage("it", "Italiano")]` to declare the language, and translates JSON into the plug-in content file and places it in the plug-in directory. Inherit the existing manifest, compatibility checking, enablement, deactivation and packaging processes without modifying the manifest format |
| Old users who have selected Italian | Just go back without prompting. Keep `UiCultureInfoName = "it"`, the interface will fall back to Simplified Chinese; it will automatically restore Italian after installing and enabling the plug-in |
| Can plug-ins override built-in languages ​​| Allowed. When the language code provided by the plug-in is the same as the built-in language, the translation of the plug-in takes precedence, and the built-in translation will be used for missing entries |

Details that were determined incidentally during implementation and not asked separately (can be adjusted during review):

| Problem | Solution |
| --- | --- |
| Where is the attribute marked | Marked on the assembly, there is no need to create an empty class for the declarative language |
| Multiple plug-ins provide the same language code | The last enabled plug-in takes effect. Enable in the order of `EnabledPlugins` at startup. Disabling and enabling will move to the end of the list, so the results are consistent before and after restarting |
| Files in non-built-in languages ​​under `User/I18n` | will no longer be read. Now manually inserting `User/I18n/xx.json` and changing the configuration will also take effect. In the future, the plug-in will be unified. The remaining `User/I18n/it.json` from the old version are therefore ignored and will not take effect silently |
| "Game Language" on the settings page | is not affected. It shares the same `LanguageDict` with the interface language, and the game language still retains `it` after being disassembled |

## 3. Scope

Include:

- `UiLanguageAttribute` Features (stable interface for plug-ins);
- `I18nService` Changed to "Language Catalog": built-in language + plug-in language, supporting hot addition, subtraction and overwriting;
- `PluginManager` Handle language when loading, enabling, and deactivating plug-ins;
- The language drop-down box of the settings page interface is changed to read from the language directory; the plug-in page displays the language provided by the plug-in;
- `I18nSync` Synchronize language files in the plug-in repository;
- Create a new plug-in project `BetterGI.Plugin.LangIt`, migrate `it.json`, and delete it from the main program.

Does not include:

- Multilingualization of the plug-in’s own interface text ([Plug-in System Section 3](plugin-system.md#3-范围)excluded, unchanged);
- English, Japanese, and Russian are migrated as plug-ins;
- The plug-in covers Simplified Chinese `zh-Hans` and Traditional Chinese `zh-Hant`. Technically, it follows the same path as other languages ​​(see 5.3), without additional restrictions, but is not officially provided;
- "The selected language is not available" is prompted when starting or in the settings page;
- Texts calculated once in C# code (such as pop-up Toast and generated summary strings) are refreshed with language hot switching. This is the same as when switching languages ​​now.

## 4. Current situation

| Location | Current Situation |
| --- | --- |
| `Service/I18n/I18nService.cs` | Singleton. Simplified Chinese original text as Key and default copy; `zh-Hant` converted by OpenCC runtime; other languages ​​​​read `User/I18n/<代码>.json`. Any code can be loaded as long as the file exists. When the code is legal, set `CurrentUICulture` |
| `Service/I18n/TExtension.cs` | `{i18n:T 中文}` Bind `I18nService.Revision`, when the language changes, `Revision` increments, and the interface automatically refreshes |
| `User/I18n/{en,it,ja,ru}.json` | Copied with the main program to the output directory (`BetterGenshinImpact.csproj` of `User\I18n\**`) |
| `CommonSettingsPageViewModel.LanguageDict` | Hardcoded `zh-Hans, zh-Hant, en, ja, ru, it`, **simultaneously** for use by the two drop-down boxes of "Interface Language" and "Game Language" |
| `CultureInfoNameToKVPConverter` | Hard-code the display name of each code; `SelectedItem` of the two drop-down boxes are used to convert between code and `KeyValuePair` |
| `App.xaml.cs` `ConfigureServices` | 迁移旧代码（`zh-CN`→`zh-Hans` 等）后调用 `ChangeLanguage`，早于 `OnStartup` 中的 `PluginManager.Initialize()` |
| `PluginManager` | Loads the assembly and scans `[PluggableImpl]`, `[PluginSettingsView]` when first enabled; plug-ins can only provide implementations for pluggable capabilities. Pluggable capabilities are single-selected, while multiple languages ​​coexist and the user selects one, which is not suitable for making pluggable capabilities (every time `Translate` passes through the reflection proxy, it also violates the rule of "fine-grained methods do not make pluggable capabilities") |
| `Build/BetterGenshinImpact.I18nSync` | Scan the XAML of the main program and the marked C# copy, and synchronize the Key of `BetterGenshinImpact/User/I18n/*.json` |

## 5. Design

### 5.1 Overall

```mermaid
flowchart LR
    subgraph Plugin["插件 lang_it"]
        A["[assembly: UiLanguage(&quot;it&quot;, &quot;Italiano&quot;)]"]
        J["I18n/it.json"]
    end
    subgraph Host["主程序"]
        PM["PluginManager<br/>加载时读取特性与 JSON<br/>启用/停用时登记/移除"]
        I18N["I18nService<br/>语言目录：内置 + 插件<br/>保存的语言 → 实际语言"]
        T["TExtension / Translate"]
        VM["设置页 / 插件页 VM"]
    end
    A --> PM
    J --> PM
    PM -- AddPluginLanguages / RemovePluginLanguages --> I18N
    T --> I18N
    VM -- 读取语言列表、订阅变化 --> I18N
```

Dependency direction: The plug-in depends on the main program; `PluginManager` (`Core/Plugins/Hosting`) depends on `I18nService`, and gives it the read language, not the other way around; `I18nService` does not know the existence of the plug-in system, and only recognizes "source identification + language". The interface layer uses `I18nService` through ViewModel.

### 5.2 Features `UiLanguageAttribute`

Placed in `Core/Plugins/` (namespace `BetterGenshinImpact.Core.Plugins`, stable interface to plugins, alongside `PluggableImplAttribute`):

```csharp
/// <summary>
/// 声明插件提供的一种界面语言。标在插件入口程序集上，一个插件可以声明多个。
/// 语言代码与主程序内置语言相同时，覆盖内置翻译。
/// </summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class UiLanguageAttribute(string code, string displayName) : Attribute
{
    /// <summary>语言代码，保存在 OtherConfig.UiCultureInfoName 中，如 it、pt-BR。</summary>
    public string Code { get; } = code;

    /// <summary>下拉框中显示的名称，使用该语言的自称，如 Italiano。</summary>
    public string DisplayName { get; } = displayName;

    /// <summary>语言文件相对插件目录的路径，为空时为 I18n/&lt;语言代码&gt;.json。</summary>
    public string? File { get; init; }
}
```

Written in the plug-in:

```csharp
[assembly: UiLanguage("it", "Italiano")]
```

The language file format is exactly the same as the current `User/I18n/*.json`: Key is the original Simplified Chinese text, the value is the translation, and the empty string means not translated.

### 5.3 `I18nService`: Language directory

#### Built-in languages

The built-in language is changed to a fixed list, and the display name is moved from `CultureInfoNameToKVPConverter`:

| code | display name | translation source |
| --- | --- | --- |
| `zh-Hans` | Simplified Chinese | None, Key is the copy |
| `zh-Hant` | Traditional Chinese | OpenCC Conversion |
| `en` | English | `User/I18n/en.json` |
| `ja` | Japanese | `User/I18n/ja.json` |
| `ru` | Русский | `User/I18n/ru.json` |

#### Plug-in language

```csharp
/// <summary>插件提供的一种界面语言，翻译已读入内存。</summary>
public sealed record UiLanguagePack(string Code, string DisplayName, IReadOnlyDictionary<string, string> Translations);
```

Add new members:

| Members | Description |
| --- | --- |
| `Languages` | Currently available languages: built-in first (in the order of the above table), plug-in languages ​​are sorted by display name; built-in languages ​​covered by plug-ins are still in the original position, and the display name remains unchanged |
| `AddPluginLanguages(sourceId, packs)` | Register the language of a plug-in. If the same source is registered repeatedly, remove the old one first |
| `RemovePluginLanguages(sourceId)` | Remove all languages ​​for a plugin |
| `CurrentLanguage` | The saved selection (i.e. `UiCultureInfoName`), does not change due to rollback |
| `EffectiveLanguage` | The actual language used; `zh-Hans` if the saved selection is not available |
| `IsFallback` | Is the saved selection unavailable |
| `LanguagesChanged` Event | Triggered when the language list changes, the settings page refreshes the drop-down box accordingly |

Each language code corresponds to a "provider stack": the built-in language is at the bottom of the stack, plug-ins are pushed onto the stack in the order of registration, and the top of the stack takes effect. Language code comparisons are case-insensitive (consistent with how `zh-Hant` is now judged).

#### Translation search

When the actual language is L, `Translate(key)` takes the first non-null value in sequence:

1. The value of L in the effective plug-in translation;
2. When L is a built-in language, the value in the built-in file (`zh-Hans` no file, skip);
3. Fallback: Use OpenCC to convert Key when L is `zh-Hant`, and return Key in other cases.

The plug-in language is only superimposed on the top layer of the stack, and the translations of multiple plug-ins are not merged layer by layer, and the rules are kept simple. When the plug-in version lags behind the main program, the new copy will first take the built-in translation (when overriding the built-in language), otherwise it will display Chinese, which is consistent with the current behavior of "display Chinese when the translation value is empty".

#### Switch and refresh

- `ChangeLanguage(code)`: record `CurrentLanguage`, calculate `EffectiveLanguage`, set `CurrentUICulture` according to the actual language (skip if the code is not a legal cultural name, the same as now), increment `Revision`.
- `AddPluginLanguages` / `RemovePluginLanguages`: Update directory, trigger `LanguagesChanged`; when the effective provider of the current language or `EffectiveLanguage` changes accordingly, re-apply (`Revision` increment, interface refresh).
- Thread safety: `Translate` will be called in the background thread (such as splicing Toast text in ViewModel). The directory and the current translation table are made into immutable snapshots, and the references are replaced as a whole when they change, and the reader is not locked. Registration and removal only occur in the interface thread (the activation and deactivation of `PluginManager` are all in the interface thread).

#### Startup sequence

Call `ChangeLanguage(UiCultureInfoName)` as usual in `ConfigureServices`. At this time, the plug-in has not been loaded. If the saved selection is the plug-in language, it will first fall back to Simplified Chinese. `OnStartup` In `PluginManager.Initialize()`, the plug-in is enabled and the language is automatically re-applied after registering the language. Then the main window is created in `_host.StartAsync()`, so the first screen the user sees is already in the selected language.

If `IsFallback` at the end of `PluginManager.Initialize()` is still true, record an information log ("Interface language it is not available, use Simplified Chinese") without popping up a prompt.

### 5.4 `PluginManager`

| Timing | Processing |
| --- | --- |
| First load of assembly (`Load`) | After `RegisterSettingsView`, read `UiLanguageAttribute` on the assembly, verify and read into JSON, and store the result in `PluginRuntime.Languages`. If the verification fails, an exception is thrown, and the plug-in enters "loading failure", which is the same as the implementation of verification failure |
| Enable (`Enable`) | After successful transfer to the registry, call `I18nService.AddPluginLanguages(id, runtime.Languages)` and write `PluginEntry.Languages` for the plug-in page to display |
| Deactivate (`DisableAsync`) | First `RemovePluginLanguages(id)`, then remove the implementation. Automatic deactivation due to runtime binary incompatibility follows the same path |
| Enable again | Reuse the translation that has been read in, without re-reading the file. Upgrading a loaded plug-in inherently requires a restart (the file is placed in `.pending`) |

Verification rules:

| Check item | On failure |
| --- | --- |
| Language code matches `^[a-z]{2,3}(-[A-Za-z0-9]{2,8})*$` | Loading failed |
| Display name is not empty | Loading failed |
| Language codes are not repeated within the same plug-in | Loading failed |
| The file path is a relative path, does not contain `..`, and the file exists | Loading failed |
| File can be parsed as `Dictionary<string, string>` (Newtonsoft.Json, consistent with `I18nService`) | Loading failed |

Plugins that provide only the language and no implementation are legal: the registry does nothing when it receives zero implementations.

`PluginManager` injects `I18nService` (registered as a singleton) in the constructor.

### 5.5 Interface

#### Settings page

- `LanguageDict` split into two:
  - `GameLanguageDict`: Game language, keep the current 6 codes (including `it`), the "Game Language" drop-down box and `CultureInfoNameToKVPConverter` remain unchanged;
  - `UiLanguageOptions`: Interface language, `ObservableCollection<UiLanguageOption>` (`Code`, `DisplayName`), generated from `I18nService.Languages`, reconstructed after receiving `LanguagesChanged`.
- When the saved interface language is not in the list (the plug-in is not installed or enabled), add an item "`<名称>` (unavailable)" to the end of the list, and the name is `CultureInfo.GetCultureInfo(code).NativeName`. If it is not available, use the code itself. Otherwise the drop-down box will appear blank. This item is only a demonstration, not a prompt.
- The `SelectedItem` of the drop-down box is bidirectionally bound to the VM attribute `SelectedUiLanguage`. It no longer binds the configuration directly, and no longer uses the converter and `UiLanguageSelectionChangedCommand`. When the properties change (`OnSelectedUiLanguageChanged`), save the configuration and call `ChangeLanguage`.
- The flag bit is set during list reconstruction (when constructing, `LanguagesChanged`, and when entering the settings page): the null written back by the drop-down box when clearing the list, and the saved language is re-selected after reconstruction, will not write the configuration. Set `SelectedUiLanguage` to null before rebuilding, because the options are records with equal values, and reassigning the same value will not trigger change notification. If the selected value is null or the same as the configuration, it will not be processed.
- Rebuild once when entering the settings page. After the user changes to another language, the previous "(unavailable)" item disappears.
- `it` in `CultureInfoNameToKVPConverter.GetDisplayName` is reserved for game language use.

#### Plug-in page

`InstalledPluginItemViewModel.ImplementationsText` Add a language part, such as "Interface Language (Italiano)"; separate it with ";" when it exists at the same time as the implementation. "Show when enabled" is still displayed when there is neither implementation nor language. Notify refresh together with implementation when language changes.

### 5.6 `I18nSync`

After the Italian files are moved to the plug-in warehouse, the Key still needs to be synchronized with the main program copy:

- `I18nSync` Added repeatable parameter `--extra-i18n-dir <目录>`: The scan results (key collection of the main program) are also synchronized to `*.json` in these directories, and the rules are the same as the main program language files (including `--add-only`, `--check`).
- `Build/Scripts/i18n-sync.ps1`: When the `bettergi-plugins` warehouse at the same level exists, add the directories existing in `src/BetterGI.Plugin.*/I18n` to `--extra-i18n-dir` one by one, and output which directories have been added; if it does not exist, only the main program will be synchronized, and the behavior is the same as now.

## 6. Italian plugin

### 6.1 Plug-in project

```text
bettergi-plugins/src/BetterGI.Plugin.LangIt/
├─ BetterGI.Plugin.LangIt.csproj
├─ PluginInfo.cs            [assembly: UiLanguage("it", "Italiano")]
└─ I18n/it.json             从主程序迁移
```

```xml
<Project Sdk="Microsoft.NET.Sdk">

	<PropertyGroup>
		<!-- 插件标识与名称，写入 plugin.json -->
		<BgiPluginId>lang_it</BgiPluginId>
		<BgiPluginName>界面语言：意大利语</BgiPluginName>
		<Version>1.0.0</Version>
		<Description>为 BetterGI 界面提供意大利语（Italiano）。</Description>
		<!-- 不使用 OCR 共享源码 -->
		<BgiIncludeSharedSource>false</BgiIncludeSharedSource>
	</PropertyGroup>

	<!-- 语言文件按相同的相对路径放进插件目录 -->
	<ItemGroup>
		<BgiPluginContent Include="I18n\it.json" />
	</ItemGroup>

</Project>
```

- Plug-in identification convention: `lang_<语言代码>`, the code is converted to lowercase, and `-` is replaced by `_` (such as `pt-BR` → `lang_pt_br`). Plug-ins that cover built-in languages ​​​​are also named accordingly.
- `PackageId` The default project name is `BetterGI.Plugin.LangIt`, starting with `BetterGI.Plugin.`, which complies with the official plug-in convention.
- `sdk_version` takes the main program version from the build, that is, the version containing `UiLanguageAttribute`. Earlier BetterGI shows "incompatible" when installing this plug-in and no additional processing is required.
- Build products: `artifacts/plugins/lang_it/` (`plugin.json`, `BetterGI.Plugin.LangIt.dll`, `I18n/it.json`) and `artifacts/lang_it-1.0.0.zip`.
- `dotnet sln bettergi-plugins.sln add src/BetterGI.Plugin.LangIt/BetterGI.Plugin.LangIt.csproj --solution-folder src --include-references false`。

### 6.2 Plug-in Warehouse README

- Added "Interface Language" section to "Plug-in List":

  | Plugin ID | Name | Language |
  | --- | --- | --- |
  | `lang_it` | Interface language: Italian | Italiano (`it`) |

  Note: After enabling the plug-in page, go to "Settings → Interface Language" to select it.
- Added "Add a language plug-in" step: copy `BetterGI.Plugin.LangIt`; modify `BgiPluginId`, `BgiPluginName`, `Description` and `BgiPluginContent`; modify assembly characteristics; run `i18n-sync.ps1` in the main program repository to complete the Key; add the solution.
- The description of `src/Shared` in the directory structure remains unchanged.

### 6.3 Migration on the main program side

- Delete `BetterGenshinImpact/User/I18n/it.json` (the content is moved to the plug-in as it is, and the Git history description is retained: indicate each other in the commit information of the two warehouses).
- The list of built-in languages ​​does not contain `it`.
- Users who have selected `it`: The configuration will not change; when the plug-in is not installed, the interface is in Simplified Chinese, and the drop-down box displays "italiano (unavailable)"; Italian will be restored immediately after installing and enabling `lang_it`.
- `User/I18n/it.json` leftover from the old version is no longer read, nor cleaned (`LegacyDataCleaner` only handles directories, single files are not worth expanding for this).

## 7. Modify files

Main program warehouse:

| Documentation | Changes |
| --- | --- |
| `Core/Plugins/UiLanguageAttribute.cs` | New |
| `Service/I18n/UiLanguagePack.cs` | Newly added: plugin language record, and `UiLanguageOption` used by the settings page |
| `Service/I18n/I18nService.cs` | Built-in language list, provider stack, `CurrentLanguage`/`EffectiveLanguage`, `AddPluginLanguages`/`RemovePluginLanguages`, `LanguagesChanged`, immutable snapshots; updated class annotations |
| `Core/Plugins/Hosting/PluginManager.cs` | Inject `I18nService`; `Load` Read language; `Enable`/`DisableAsync` Registration and removal |
| `Core/Plugins/Hosting/PluginRuntime.cs` | New `Languages` |
| `Core/Plugins/Hosting/PluginEntry.cs` | Add `Languages` (for display) |
| `ViewModel/Pages/Plugins/InstalledPluginItemViewModel.cs` | `ImplementationsText` Contains languages ​​|
| `Core/Plugins/Hosting/PluginLanguageReader.cs` | New: read and verify `[UiLanguage]`, read language file |
| `ViewModel/Pages/CommonSettingsPageViewModel.cs` | Split `GameLanguageDict`, `UiLanguageOptions`, `SelectedUiLanguage`; Subscribe `LanguagesChanged`; Delete `UiLanguageSelectionChangedCommand` |
| `View/Pages/CommonSettingsPage.xaml` | The game language drop-down box has been changed to `GameLanguageDict`; the interface language drop-down box has been changed to `UiLanguageOptions`, `SelectedUiLanguage` |
| `User/I18n/it.json` | Delete |
| `Build/BetterGenshinImpact.I18nSync/*`、`README.md` | `--extra-i18n-dir` |
| `Build/Scripts/i18n-sync.ps1` | Automatically added to the language directory of the plug-in repository |
| `Docs/design/plugin-system.md` | Section 3 "Not Included" indicates that the interface language is supported and links to this article; 10.1, 11.2 Scanning, registration and removal of supplementary languages ​​|
| `Docs/design/README.md` | Document list added to this article |
| `CONTEXT.md` | Added new terms "interface language" and "language plug-in" |

`bettergi-plugins` Warehouse:

| Documentation | Changes |
| --- | --- |
| `src/BetterGI.Plugin.LangIt/*` | New project (6.1) |
| `bettergi-plugins.sln` | Join the project |
| `README.md` | 6.2 |
| `Directory.Build.props` | `BgiAssetsModelVersion` changed from 1.0.39 to 1.0.41, consistent with the main program (see 8.1) |

## 8. Implementation steps

1. Main program: `UiLanguageAttribute`, `I18nService` modified, built-in list removed `it`, deleted `it.json`; compiled and passed.
2. Main program: `PluginManager` Register the language, display the plug-in page; split and change the binding of the drop-down box on the settings page; pass the compilation.
3. `I18nSync` Support plugin language directory with scripts.
4. Plug-in warehouse: Create `BetterGI.Plugin.LangIt`, migrate `it.json`, update README; `dotnet build bettergi-plugins.sln -c Debug` generate plug-in and copy it to the main program Debug output.
5. Run `i18n-sync.ps1 -Check` and confirm that the language files of the main program and plug-in are the latest.
6. Interface acceptance (executed by the user, according to the project agreement, the harness does not start the main program):
   - The plug-in is not installed and the configuration is `it`: the interface is in Simplified Chinese, the drop-down box displays "italiano (unavailable)", and there is no pop-up window;
   - Install and enable `lang_it`: the interface immediately changes to Italian, and Italiano appears in the drop-down box;
   - Disable: Immediately fall back to Simplified Chinese, the configuration is still `it`; enable recovery again;
   -Keep after restart;
   - The game language drop-down box still has Italiano, and the selection is not affected;
   - Cover built-in languages: Temporarily make a `[assembly: UiLanguage("en", "English")]` test plug-in, only translate a small number of entries, confirm that these entries take effect, the remaining entries are still built-in English, and will be restored after deactivation.

### 8.1 Implementation records

Implemented on 2026-11-17, steps 1 to 5 have been completed, and step 6 awaits user acceptance. Differences from design:

- The setting page interface language drop-down box does not use "`SelectedValue` One-way binding + command", but is changed to `SelectedItem` Two-way binding VM property `SelectedUiLanguage`, which is explicitly re-selected by the VM after rebuilding the list (5.5). The original solution relies on ComboBox to automatically retrieve the selected item by pressing `SelectedValue` after the list is reset, which is an unreliable behavior.
- The rollback log is written at the end of `PluginManager.Initialize()`, and `App.xaml.cs` remains unchanged.
- Verification and reading of language files are placed in a separate `PluginLanguageReader` and executed before registering the setting interface: when the language declaration is illegal, the plug-in fails to load, leaving no registered setting template.
- `BgiAssetsModelVersion` of `bettergi-plugins` is still 1.0.39, and the main program has referenced 1.0.41. Any plug-in build will report a NU1605 package downgrade error. Has been changed to 1.0.41 (checked that 1.0.41 contains all model directories required by the OCR plug-in).

Verification results:

- Main program `dotnet msbuild BetterGenshinImpact.sln -restore -p:Configuration=Debug` passed;
- `BetterGI.Plugin.LangIt` build passed, product `artifacts/plugins/lang_it/` contains `plugin.json`, DLL (including `UiLanguageAttribute("it", "Italiano")`) and `I18n/it.json`, installation package `artifacts/lang_it-1.0.0.zip`;
- `i18n-sync.ps1 -Check` Recognized plugin directory. Before implementation, the four files `en`, `ja`, `ru`, and `it` were already out of sync with the main program (250 Keys missing and 77 obsolete Keys). Only `{0}（不可用）` was added this time. Synchronous writing has not yet been performed, and it is up to the maintainer to decide whether to delete the obsolete key.

## 9. Risks

| Risks | Processing |
| --- | --- |
| The plug-in language is not available in the early stage of startup, and the text before the main window is created displays Chinese | The main window is created after the plug-in is enabled; earlier, only the console and startup failure prompts are acceptable |
| `Translate` Directory is changing when reading across threads | Immutable snapshot overall replacement |
| Third-party plug-ins cover built-in languages ​​and display misleading text | Consistent with the overall trust model of plug-ins (Plug-in System Section 15: No sandboxing), users choose to enable plug-ins |
| Plug-in translation lags behind the main program | Missing entries fall back to the built-in translation or Chinese and will not be displayed blank; `i18n-sync.ps1` Publish a new version of the plug-in after synchronizing the plug-in repository |
| Write null back to the configuration when rebuilding the drop-down box list | The drop-down box is only bound to VM attributes, and the selection changes during the rebuild do not write the configuration (5.5) |

## 10. Issues to be confirmed

none. If adjustments are needed to Section 2 "Details determined incidentally", these will be raised during the review.
