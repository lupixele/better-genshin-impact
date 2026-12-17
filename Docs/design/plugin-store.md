# Plug-in page revision and plug-in store

> Version 3, confirmed; Section 9 steps 1–6 implemented (2026-12-04; step 6 in `bettergi-plugins` warehouse, CNB warehouse and key need to be configured before first release). This article replaces the 13.1 "Browse" tag, 14.2 "Install from NuGet", 14.3 "Check for Updates" and Section 12 `PackageSources`, `IncludePrerelease`: Browsing and checking for updates that have not yet been implemented in [plugin-system.md](plugin-system.md) use JSON index instead, and NuGet is only used as one of the download sources for installation packages. The plug-in host, loading, installer, and pluggable mechanisms remain unchanged.
>
> Version 2 changes: Removed "Feature Selection" tag; indexed installation packages support pointing to NuGet (3.1); issue in Section 11 confirmed.
>
> Version 3 changes: The function selection is moved from the top of "Installed" to the plug-in details page, and only the capabilities provided by the plug-in are listed (2.3); the card status shows whether the plug-in is being used (2.2); the plug-in details page provided by the host is clearly distinguished from the settings provided by the plug-in itself (2.3).

## 1. Background and goals

The current plug-in page is a column of `CardExpander`: only name, version, and status text, no pictures, and it is impossible to see what the plug-in does; there is no online entrance to obtain the plug-in, and you can only install it from a file.

Target:

1. Plug-ins have covers and icons, and installed plug-ins and plug-ins in the store are displayed in a card grid.
2. New plug-in store: Pull store information (plug-in list, cover, description, version, download address) from a JSON index, support browsing, search, filter by category, view details, installation, update.
3. Support switching store sources: built-in official sources (one domestic and one foreign), users can add custom sources.
4. Not included in the first version: ratings and comments, download statistics, automatic updates, dependencies between plug-ins, recommendation banners (reserved fields in the index, see [Section 10](#10-以后)).

### Why use JSON index browsing instead of NuGet

Originally designed to be browsed using the NuGet v3 protocol. The reason for changing to JSON index browsing is as follows; the installation package itself can still be downloaded from NuGet (3.1):

| | JSON Index | NuGet |
| --- | --- | --- |
| Cover, screenshot, category, long description | Write directly in the index | nuspec has only one icon and no others |
| Domestic access | The index and installation package can be placed in any static hosting such as CNB. Changing the source means changing an address | nuget.org is slow in China and there are few v3 sources available in China |
| Server side | Static files, CI generation | Depend on NuGet service |
| Amount of implementation | One GET + deserialization | Three types of interfaces: service index, search, and version list |

The official plugin continues to release both zip and nupkg, and a version in the index can list multiple installation package sources (zip for GitHub/CNB Release, nupkg for nuget.org), tried in order. `.nupkg` It is also possible to install from a file ([plugin-system.md 14.1](plugin-system.md#141-从本地文件安装)).

## 2. Page structure

The plug-in page is changed to two tabs, and the title bar only retains common operations:

```text
插件                                                    [从文件安装] [打开插件目录]
[ 已安装 3 ]  [ 商店 ]
```

- "Installed" is opened by default; "Store" is opened by default when there is no plug-in.
- Do not set up a separate "Function Selection" label: it only has one or two lines, and it can only be selected if the plug-in is installed. A separate label is empty and easily ignored. Place it on the plug-in details page instead, and select it in the context of "Which plug-in to use", see 2.3.
- The permission prompt is no longer permanently located at the top of the page and has been moved to the installation confirmation box and the source selection of the store (displayed when using third-party sources) to reduce visual noise. When entering the plug-in page for the first time, a closeable prompt bar (`InfoBar`) is displayed at the top of "Installed".
- Sub-instance: Hide the "Store" label and install, update, and uninstall buttons (consistent with [plugin-system.md Section 16](plugin-system.md#16-多实例)).
- The "Refresh" button is moved inside each tab: "Installed" refreshes the scanned plug-in directory, and "Store" re-pulls the index.

### 2.1 Store

```text
商店源 [ 官方（CNB）        ▾ ] [⚙]       🔍 [ 搜索插件名称、作者、说明        ]   [⟳]
[全部] [OCR 模型] [传送] [界面语言] [工具]                       更新于 12-04 10:20

┌──────────────────┐ ┌──────────────────┐ ┌──────────────────┐
│                  │ │                  │ │                  │
│    封面 16:9     │ │    封面 16:9     │ │    封面 16:9     │
│ [官方]           │ │ [官方]   [已安装]│ │ [第三方]         │
├──────────────────┤ ├──────────────────┤ ├──────────────────┤
│ ▣ PaddleOCR V5   │ │ ▣ 实验传送       │ │ ▣ 某插件         │
│ BetterGI · 1.2.0 │ │ BetterGI · 1.0.0 │ │ 作者 · 0.3.0     │
│ PP-OCRv5 检测与… │ │ 来自 PR #3697 …  │ │ 一句话说明……     │
│ 两行截断         │ │                  │ │                  │
│          [安装]  │ │   [更新到 1.1.0] │ │ 需要 BetterGI ≥… │
└──────────────────┘ └──────────────────┘ └──────────────────┘
```

- The card width is fixed (about 260) and automatically wraps according to the page width (`WrapPanel`, the number of plug-ins is within a hundred, no virtualization is required).
- The status of the button in the lower right corner of the card changes: `安装` / `更新到 x.y.z` / `已安装` (disabled) / `下载中 42%` (with progress bar, can be canceled) / When incompatible, the reason text is displayed instead of the button.
- The upper left corner of the cover is the source mark: the built-in source displays "Official", the custom source displays "Third Party"; the upper right corner displays "Installed" and "Updatable".
- Click on other areas of the card to enter details (2.3).
- Status: The skeleton card is displayed during loading; the reason, "Retry" and "Switch store source" are displayed for failure; if there is a cache, the cache is displayed first and "Offline data, updated on..." is noted at the top.

### 2.2 Installed

```text
ⓘ 插件拥有与 BetterGI 相同的系统权限（管理员），请只安装可信来源的插件。      [✕]

[⟳ 刷新]                                                 1 个可更新  [检查更新]
┌──────────────────┐ ┌──────────────────┐
│    封面 16:9     │ │    封面 16:9     │
│           [可更新]│ │                  │
├──────────────────┤ ├──────────────────┤
│ ▣ PaddleOCR V5   │ │ ▣ 实验传送       │
│ 1.0.0 · BetterGI │ │ 1.0.0 · BetterGI │
│ ● 已启用·用于OCR │ │ ● 加载失败：…    │
│ [⚙] [⋯]    [开关] │ │ [⚙] [⋯]    [开关] │
└──────────────────┘ └──────────────────┘
```

- **The status line also indicates whether the plug-in is being used**, instead of the original function selection overview:
  - Enabled and an implementation is selected: "Enabled for OCR model" (use a comma to connect multiple items);
  - Enabled but not selected: "Enabled · Not used", using a secondary color to prompt the user for detailed selection;
  - Only plug-ins that provide interface language and game language: "Enabled", the language is selected on the settings page;
  - Problem status (loading failure, incompatibility) still uses warning colors.
- The card has the same size and cover as the store, and the bottom is replaced with: status (colored dots + text, warning color for problem status), settings button (when there is a settings interface), more menu (open directory, home page, update, uninstall), enable switch.
- When there is an update, the card corner is marked "Updatable", "Update to x.y.z" appears in the more menu; "N Updatable" is summarized at the top.
- Click on the card to enter the details; the details page is shared with the store (2.3).
- Cover source sequence: cover in the plug-in directory (list `cover`) → cover of the plug-in with the same logo in the current store source → generated placeholder cover.

### 2.3 Details

The details are switched in the plug-in page ("← Return" in the upper left corner), no new window is opened, and the store and installed ones share the same view:

```text
← 返回
┌────────────────────────────────────────────────────────────────────┐
│                         封面（宽屏，最高 240）                        │
└────────────────────────────────────────────────────────────────────┘
▣  PaddleOCR V5 中文                                  [更新到 1.2.0] [⋯]
   BetterGI · 官方 · OCR 模型                          已安装 1.0.0 · 已启用 [开关]

┌ 功能 ──────────────────────────────────────────────────────────────┐
│ OCR 模型   识别游戏界面文字使用的模型   [ PP-OCRv5 中文 · PaddleOCR V5 中文 ▾ ] │
│            （回退时：所选实现来自未启用的插件，当前使用 PP-OCRv6。）      │
├ 插件设置 ──────────────────────────────────────────────────────────┤
│ 由插件提供的设置界面，在单独的窗口中打开。          [⚙ 打开插件设置]   │
└────────────────────────────────────────────────────────────────────┘

[截图 1] [截图 2] [截图 3]  →（横向滚动，点击放大）

说明                                        │ 信息
（README，Markdown 渲染）                     │ 标识      ppocr_v5
                                            │ 最新版本  1.2.0（2026-11-30）
更新日志                                     │ 大小      38.4 MB
1.2.0  ……                                   │ 兼容      BetterGI 0.66.3 及以上
1.1.0  ……                                   │ 提供的功能 OCR 模型（PP-OCRv5 中文）
                                            │ 主页      github.com/…
                                            │ 来源      官方（CNB）
```

- **Two types of settings should be separated**:
  - "Function" and the enable switch, update, and uninstall at the top are BetterGI's management of plug-ins. The interface is provided by the main program and is the same for all plug-ins;
  - "Plug-in settings" are the plug-in's own parameters (`PluginSettingsView`, see [plugin-system.md 11.5](plugin-system.md#115-插件上下文与设置)), and the interface is provided by the plug-in. The details page only has a description and the "Open plug-in settings" button, which is still opened in the existing `PluginSettingsWindow` pop-up window and is not embedded in the details page to avoid mixing the plug-in interface and the main program interface, as well as inconsistent styles and saving methods. This area is hidden when the plug-in does not have a setting interface.
- **Function**: Lists every pluggable capability provided by the plug-in, each line is complete `PluggableItemViewModel` Selection box (same as the OCR selection on the settings page): Options include implementations of built-in and other plug-ins, so you can also change back to built-in or switch to other plug-ins here.
  - The implementation is obtained by scanning the assembly. Plug-ins that have never been enabled do not know what they provide. This section displays "After enabling the plug-in, you can select the functions it provides here";
  - Only plug-ins for interface language and game language are provided. This section is changed to a line stating "Select in Settings › Interface Language/Game Language";
  - The selection is saved in `PluginConfig.Selections`, which is the same as the OCR selection on the settings page. Any modification in one place will automatically refresh the other (existing mechanism).
- **Ask whether to use after enabling**: After turning on the switch on the card or details page, if the plug-in only provides one implementation for a capability and it is not currently selected, ask "Plug-in "X" provides the OCR model "PP-OCRv5 Chinese", do you want to use it immediately?". When multiple implementations are provided, no question is asked. The card displays "Enabled · Not used" and the user can select it on the details page.
- Only available in the store: Show "Install". Only available locally (manually copied, installed from a file, or not available from the current source): There are no screenshots and update logs, only manifest information is displayed.
- Instructions use existing `MarkdownView`, picture goes `IRemoteImageService`.
- "Provided functions" are only known by enabled plugins (the implementation is obtained by scanning the assembly), store plugins do not show this line; the index can be roughly stated with `categories`.

### 2.4 Store source management

Click [⚙] next to the source selection box to open the dialog box:

```text
商店源                                                         ✕
  ● 官方（CNB）        https://cnb.cool/…/store.json      内置
  ○ 官方（GitHub）     https://raw.githubusercontent…     内置
  ○ 我的源             https://example.com/store.json      [删除]
  名称 [        ]  地址 [                         ]  [添加]
  ⚠ 第三方源中的插件未经 BetterGI 审核，插件拥有管理员权限，请只添加可信的源。
                                                         [关闭]
```

- The address only accepts `https` (with the exception of `http://localhost` to facilitate local debugging indexing).
- When adding, first pull the index to verify the format. If it fails, it will not be added.
- Built-in sources cannot be deleted or modified.

## 3. Store index format store.json

The index is read with `Global.ManifestJsonOptions` (System.Text.Json, snake_case, unknown fields ignored), consistent with the plugin manifest.

```json
{
  "schema_version": 1,
  "name": "BetterGI 官方插件",
  "updated_at": "2026-12-04T02:20:00Z",
  "nuget_source": "https://api.nuget.org/v3/index.json",
  "categories": [
    { "id": "ocr", "name": "OCR 模型" },
    { "id": "teleport", "name": "传送" },
    { "id": "language", "name": "界面语言" }
  ],
  "plugins": [
    {
      "id": "ppocr_v5",
      "name": "PaddleOCR V5 中文",
      "summary": "PP-OCRv5 检测与中文识别模型，也能识别英文和日文。",
      "authors": ["BetterGI"],
      "categories": ["ocr"],
      "homepage": "https://github.com/babalae/bettergi-plugins",
      "icon": "ppocr_v5/icon.png",
      "cover": "ppocr_v5/cover.png",
      "screenshots": ["ppocr_v5/shot-1.png"],
      "readme": "ppocr_v5/README.md",
      "versions": [
        {
          "version": "1.2.0",
          "sdk_version": "0.66.3",
          "max_host_version": "",
          "released_at": "2026-11-30",
          "changelog": "- 修复……",
          "packages": [
            {
              "url": "https://cnb.cool/bettergi/bettergi-plugins/-/releases/download/v1.2.0/ppocr_v5-1.2.0.zip",
              "mirrors": ["https://github.com/babalae/bettergi-plugins/releases/download/v1.2.0/ppocr_v5-1.2.0.zip"],
              "size": 40265318,
              "sha256": "3f1c…"
            },
            {
              "nuget": { "id": "BetterGI.Plugin.PpOcrV5" },
              "size": 40281702,
              "sha256": "9a07…"
            }
          ]
        }
      ]
    }
  ]
}
```

| Field | Required | Rules |
| --- | --- | --- |
| `schema_version` | Yes | Currently 1. When the version is higher than the one supported by the program, it prompts "Please update BetterGI before using this store source" |
| `name`, `updated_at` | No | The display name of the source (the name filled in by the user in the source list takes precedence), index generation time |
| `categories` | No | Category label; ignore this category when the plugin references an undeclared category |
| `plugins[].id` | Yes | Same rules as plugin list `id`, unique within the index, only the first one is taken when repeated |
| `plugins[].name`, `summary` | Yes | `summary` One sentence, maximum two lines on the card |
| `icon`, `cover`, `screenshots`, `readme` | No | Icon 1:1 (recommended 128×128); Cover 16:9 (recommended 640×360); PNG or JPEG, each image should not exceed 1 MB |
| `nuget_source` | No | The default NuGet v3 service index address, the installation package source `nuget` is used when `source` is not written; when it is not written, it is `https://api.nuget.org/v3/index.json` |
| `versions` | Yes | Sort by version from high to low. It is recommended to keep only the most recent versions. `sdk_version`, `max_host_version` have the same meaning as the plug-in list. Only release the official version: versions with pre-release suffix (such as `1.2.0-beta.1`) will be ignored by the client |
| `versions[].packages` | Yes | Installation package source, at least one, try in order. If the previous download fails (network error, verification is inconsistent), try the next one. Each item is `url` or `nuget`, choose one, see 3.1 |
| `packages[].size`, `sha256` | Yes | The size and SHA256 of the file actually downloaded from this source are verified during downloading. If they are inconsistent, the download fails. You can also write `sha512` instead of `sha256` |
| `packages[].mirrors` | No | Only used for `url`: The backup address is exactly the same as the main address. After the main address fails, try in sequence |

- **Relative Address**: All addresses can be written as relative paths, relative to the address resolution of the index file itself. In this way, the mirror source only needs to synchronize the entire directory as it is without changing the index content.
- **Select version**: Ignore the pre-release version and take the first version compatible with the current BetterGI ([plugin-system.md 10.2](plugin-system.md#102-兼容性检查)) as the "installable version"; when there is no compatible version, the card displays "Requires BetterGI x.y.z and above" or "The current version is not supported".
- **Size limit**: The index cannot exceed 5 MB; a single installation package is still subject to the installer's 1 GB decompression limit.
- **The name and description are only in one language**: The first version does not have multi-language fields, and what is written in the index will be displayed.

### 3.1 Installation package source

A source is one of the following two:

| Writing method | Download address | File format |
| --- | --- | --- |
| `"url": "…/ppocr_v5-1.2.0.zip"` | Direct use, can bring `mirrors` | Judging by the extension of the address, `.zip` or `.nupkg` |
| `"nuget": { "id": "BetterGI.Plugin.PpOcrV5", "source": "…" }` | Parsed by NuGet service index, see below | `.nupkg` |

The source of `nuget` does not write the version number, use the `version` of the `versions[]` entry. Analysis of download address (`NuGetPackageResolver`):

1. GET service index (`source`, use index root `nuget_source` when not writing), take `PackageBaseAddress/3.0.0` resource address. The same service index is requested only once during this run.
2. Spell out `{PackageBaseAddress}/{包标识小写}/{版本小写}/{包标识小写}.{版本小写}.nupkg`. All v3 sources support this address and do not require a search service.
3. Hand over to `IDownloadService` to download, same source as `url`: check size and hash, save as `.nupkg` extension, `InspectPackage` press [plugin-system.md 9.3](plugin-system.md#93-安装包格式) to read from `plugin/` directory within the package.

Note: nuget.org will add a warehouse signature after receiving the package. The file downloaded by the user is different from the nupkg bytes printed locally by CI, and the hash is also different. So `size`, `sha256` for `nuget` sources must be calculated as per the documentation on nuget.org (3.3).

Additional checks during installation: In the `nuget` source, `package_id` and `nuget.id` in the package list are consistent (not case-sensitive).

### 3.2 Changes in plug-in list

`icon` of `plugin.json` is no longer ignored, and `cover` is added. They are all relative paths in the plug-in directory for "installed" offline display:

| Field | Required | Rules |
| --- | --- | --- |
| `icon` | No | The relative path in the plug-in directory cannot contain `..`. 1:1 PNG |
| `cover` | No | The relative path in the plug-in directory cannot contain `..`. 16:9 PNG or JPEG |

`manifest_version` Unchanged: These two fields are optional and will be ignored when reading by older versions of the program.

### 3.3 Index generation

The official index is generated by CI in the `bettergi-plugins` repository, and the author does not hand-write version entries:

```text
bettergi-plugins/
└─ store/
   ├─ store.base.json          源名称、分类、插件顺序（plugin_order）
   └─ ppocr_v5/
      ├─ store.json            summary、categories、screenshots 等商店专有信息
      ├─ icon.png、cover.png、shot-*.png
      ├─ README.md
      └─ CHANGELOG.md          每个版本一节（## 1.2.0），作为版本条目的 changelog
```

Implementation: `tools/store/store_index.py` and `.github/workflows/store.yml` of `bettergi-plugins`. When pushing main and PR, only a preview is generated. It is uploaded and pushed only when running manually on main and checking "Publish". Versions already in the index will not be uploaded repeatedly; each plug-in retains the latest 5 versions; for versions that wait for the nuget.org timeout (45 minutes), only the zip source will be written first, and `nuget` sources will be added next time it is released. Enter `icon.png` and `cover.png` at the same time into the plug-in directory and write `plugin.json`.

CI at time of release:

1. Build the plug-in and type zip and nupkg;
2. Publish zip to Release on CNB and GitHub, and push nupkg to nuget.org;
3. After nuget.org can be downloaded, download the pushed package once and calculate `size` and `sha256` (see the note in 3.1 for the reason);
4. Use the name, version of `plugin.json`, `sdk_version`, plus `store/<id>/store.json` to synthesize the version entry, and append it to the `versions` header. Source order: zip (CNB main address, GitHub as `mirrors`) first, `nuget` at the end. Pre-release versions are not indexed;
5. Push `store.json` and pictures to the `store` branch of the `bettergi-plugins` warehouse, one copy each for CNB and GitHub, with the same directory structure.

CNB raw has a single file size limit, so the installation package only contains Release and nuget.org, not git.

## 4. Store source and configuration

`PluginConfig` Remove the original planned `PackageSources` and `IncludePrerelease`, and add:

```csharp
/// <summary>用户添加的商店源。内置源写在代码中，不保存在配置里。</summary>
public ObservableCollection<PluginStoreSourceConfig> CustomStoreSources { get; set; } = [];

/// <summary>当前选中的商店源标识，为空或找不到时使用第一个内置源。</summary>
[ObservableProperty] private string _selectedStoreSourceId = string.Empty;
```

```csharp
/// <summary>用户添加的商店源。</summary>
public partial class PluginStoreSourceConfig : ObservableObject
{
    /// <summary>源标识，添加时生成（custom_ + 短 GUID）。</summary>
    [ObservableProperty] private string _id = string.Empty;

    /// <summary>显示名称。</summary>
    [ObservableProperty] private string _name = string.Empty;

    /// <summary>索引地址。</summary>
    [ObservableProperty] private string _url = string.Empty;
}
```

Built-in source (indexed on the `store` branch of the `bettergi-plugins` repository):

| Logo | Name | Address |
| --- | --- | --- |
| `official_cnb` | Official (CNB) | `https://cnb.cool/bettergi/bettergi-plugins/-/git/raw/store/store.json` |
| `official_github` | Official (GitHub) | `https://raw.githubusercontent.com/babalae/bettergi-plugins/store/store.json` |

- **Trust level is determined by the source, not by index declaration**: Plugins in built-in sources are marked "Official", and plugins in custom sources are marked "Third Party". Any "official" or "verified" fields written by the index itself will not be accepted.
- Default source: Use `official_cnb` when the interface language is Simplified Chinese, otherwise use `official_github`. Remember selection after user switch.
- Switching sources only affects browsing and checking for updates, and does not affect installed plug-ins.

## 5. Layering and classes

```text
Core/Plugins/Store/                         （宿主内部类型，不进开发包；模型与服务为 public 以便依赖注入，其余 internal）
├─ PluginStoreIndex.cs          索引模型：PluginStoreIndex、StoreCategory、StorePlugin、StorePluginVersion、StorePackageSource、StoreNuGetPackage
├─ PluginStoreSource.cs         源（标识、名称、地址、是否内置）、内置源列表、地址规则；PluginStoreException
├─ PluginStoreIndexParser.cs    解析并校验索引：格式版本、相对地址、过滤预发布与不合格条目、版本排序
├─ PluginStoreClient.cs         拉取一个源的索引，成功时写离线缓存，失败时退回缓存
├─ NuGetPackageResolver.cs      把 nuget 来源解析为 nupkg 下载地址；服务索引按地址缓存到本次运行结束
├─ PluginPackageDownloader.cs   按来源顺序下载安装包，失败换下一个来源；返回本地文件路径与实际使用的来源
└─ PluginStoreService.cs        源列表与切换、自定义源增删、当前索引与加载状态、选版本、可更新判断、README；IndexChanged 事件

ViewModel/Pages/Plugins/
├─ PluginsPageViewModel.cs      标签切换、详情的打开与返回、卸载、从文件安装、打开目录、可更新数量；关联已安装插件与商店条目
├─ PluginInstallFlow.cs         检查包 → 确认 → 安装 → 询问启用 → 询问是否使用，从文件和从商店共用
├─ PluginStoreViewModel.cs      源选择、搜索、分类筛选、加载与离线状态、商店卡片列表
├─ StorePluginItemViewModel.cs  商店卡片：标记、可安装版本、安装 / 更新 / 下载进度与取消
├─ InstalledPluginItemViewModel.cs  已安装卡片：状态（含“用于 …”）、启用开关、插件设置、更新、卸载
├─ PluginDetailViewModel.cs     详情：合并商店条目与已安装条目，README、截图、更新日志、信息；该插件相关的 PluggableItemViewModel 列表
├─ PluginArtwork.cs             封面与图标：本地文件优先、远程图片其次，以及占位底色与名称
├─ PluginStoreSourcesViewModel.cs、IPluginStoreSourcesDialog.cs  源管理对话框
└─ PluginText.cs                界面文字翻译的简写

View/Controls/Plugins/          （PluginsPage 只做标题、标签与详情的容器）
├─ InstalledPluginsView.xaml、PluginStoreView.xaml、PluginDetailView.xaml（含功能选择）
└─ PluginCardStyles.xaml        卡片样式、封面 / 横幅 / 图标模板、卡片网格面板，由各视图显式合并
View/Windows/PluginStoreSourcesWindow.xaml、PluginStoreSourcesDialog.cs
```

Dependency direction: View → ViewModel → `Core/Plugins/Store` + `Core/Plugins/Hosting` → `Infrastructure` (download, cache, HTTP). `Core/Plugins/Store` does not reference WPF types; the decoding of the cover is placed in the ViewModel layer (`IRemoteImageService` returns `ImageSource`).

### 5.1 PluginStoreClient

1. Client GET index with `HttpClientNames.Default`, following Network & Proxy settings; aborted if response exceeds 5 MB.
2. Verification after deserialization: `schema_version`, required fields, `id` rules, and addresses can only be http/https; unqualified plug-in entries are discarded and logged, without affecting other entries.
3. Use the index address as the basis to resolve all relative addresses into absolute addresses.
4. After success, write the original JSON to `Data/Cache/PluginStore/<源标识>.json`, and the file modification time is the pull time. Not placed in the partition of `FileCache` because it is offline data and not a cache that can be cleared at any time.
5. If it fails, the cache (marked as offline data) will be returned; if there is no cache, an error will be returned.

### 5.2 PluginStoreService (single case)

- `CurrentSource`, `Index`, `IsLoading`, `IsOffline`, `Error`, `LastUpdated`, used on the interface thread.
- `RefreshAsync()`: Called when entering the store tab, clicking refresh, or switching sources; only done once at the same time. It will also be called once in the background when entering the "Installed" tab (it was not actually requested until more than 1 hour ago) to show that it can be updated.
- `GetInstallable(StorePlugin)`: Select the version according to the 3-section rule. If there is no installable version, the reason for incompatibility will be given.
- `GetUpdate(manifest, pendingVersion)`: Return it when the installable version of the same-identified plug-in in the current source is higher than the installed version (and the installed version waiting to be restarted).

### 5.3 Install from the store

1. Click Install or Update to x.y.z.
2. Confirmation box: name, logo, version ("Current → New" when updating), size, author, source (source name, add "This plug-in comes from a third-party source and has not been reviewed by BetterGI" when customizing the source), permission prompt.
3. `PluginPackageDownloader` Download in order of `packages`: `nuget` The source first gets the address through `NuGetPackageResolver`; use `IDownloadService` to download each source, and add the download category "plug-in", `ExpectedSize`, `ExpectedHash`, `Mirrors` are taken from the source, `MaxBytes` 1 GB,`Origin = "插件商店"`. If one source fails (including parsing failure and verification inconsistency), replace it with the next one. If all sources fail, the reason for the failure of each source will be prompted. Cards show progress and can be canceled.
4. `PluginManager.InspectPackage`, then check that `id` and `version` of the list are consistent with the index entries. The source of `nuget` also needs to be checked with `package_id` (3.1). If they are inconsistent, the installation will be refused (to prevent the index from being mismatched with the installation package).
5. Continue from the installation steps of `PluginInstallFlow`: installation, when it is loaded, it will be prompted to take effect after restarting, and the new plug-in will ask whether to enable it immediately.
6. Delete the downloaded installation package.

## 6. Cover and pictures

- Remote images (store covers, icons, screenshots, README images) are moved to `IRemoteImageService`, and a new cache partition is added `plugin-store` ("Plug-in store images and descriptions", 30 days), and README is also cached here.
- Local images (list `icon`, `cover`) are read into memory once by `PluginArtwork` (the file is not locked, the directory can be deleted when uninstalling), limited to 5 MB and must be in the plug-in directory, decoded and frozen by `ImageSourceDecoder`.
- The picture is loaded asynchronously when the card is created, and a placeholder cover is displayed before loading and when it fails.
- **Placeholder cover**: Take a solid background color from a set of theme colors according to the hash of the plug-in logo, and put the name of the plug-in in the lower left corner (if there is no icon, put the first letter of the name in the icon position). The same plug-in has the same color every time, and plug-ins without covers can also be distinguished.
- The cover is cut uniformly according to 16:9 `UniformToFill`, and the top two corners are rounded to match the card.

## 7. Key points of interface implementation

- The card is implemented with `Border` + shared style (background `CardBackgroundFillColorDefaultBrush`, stroke `CardStrokeColorDefaultBrush`, hover `CardBackgroundFillColorSecondaryBrush`). The cover, name, and description area are removed from the appearance `Button`. It is bound to the open details command, which can be opened with keyboard focus and Enter, without writing code.
- The label uses WPF-UI's `TabControl` style, and a highlighted color indicator bar is added below the selected item (consistent with the account record page); the number of "Installed" label headers is bound with `Run`, `Mode=OneWay`.
- Explicit `Mode=OneWay` for all read-only bindings; switch `Mode=TwoWay`.
- The separated UserControl only uses itself or the explicitly merged resource dictionary, and does not rely on `PluginsPage.Resources` (subview resource rules of AGENTS.md); the card style is placed in `View/Controls/Plugins/PluginCardStyles.xaml` and merged by each view.
- The list is hidden by pressing `IsDetailOpen`. Details are only created when opening; the label and filter conditions of the list remain unchanged when returning.
- The interface text uses `{i18n:T ...}`; the plug-in name, description, and category name come from the list and index and are displayed as they are.

## 8. Security

Based on [plugin-system.md Section 15](plugin-system.md#15-安全):

- Official, third-party determined by whether the source is built-in (Section 4).
- Each installation package source in the store must have `size` and hash, which are verified when downloading; `nuget` sources are also verified and will not be relaxed just because they come from NuGet. Lists `id`, `version` must be consistent with the index.
- The address only accepts http/https; scripts are not executed when README is rendered (`MarkdownView` is not supported originally), and links only open http/https, which are opened with the system browser and do not open local files.
- No automatic downloads or updates, installation and updates require user clicks and confirmation.

## 9. Implementation steps

1. **Page revision (not connected to the Internet)**: list `icon`, `cover`; `PluginImageLoader` and placeholder cover; `PluginCard`; structure of two labels; function selection is moved to the details page, the card status shows "used for...", and asked whether to use it after enabling it; "Installed" card grid and details page (only local information); extracted `PluginInstallFlow`.
2. **Store Browsing**: Index model, `PluginStoreClient`, `PluginStoreService`, built-in sources; list, search, classification, loading and offline status of store tags; details page merges store information.
3. **Installation and Update**: Download category, `PluginPackageDownloader` (`url` source), install from store, updateable mark and update in "Installed".
4. **NuGet source**: `NuGetPackageResolver`, `nuget` source download and check with `package_id`.
5. **Source Management**: Add, delete, switch custom sources, third-party tags and prompts.
6. **Plug-in Warehouse**: `bettergi-plugins` Add `store/` directory and CI generated index (including hash calculation after pushing to nuget.org), and add covers and descriptions to the existing 6 OCR plug-ins, experimental transmission, and Italian plug-ins.

Each step is available individually after completion: Step 1 improves the existing page; the store tab does not appear until Step 2.

Implementation status (2026-12-04): Steps 1–5 have been completed in this warehouse, and the unit test can be found in `Test/BetterGenshinImpact.UnitTest/CoreTests/PluginTests/PluginStoreTests.cs`; Step 6 has been completed in the `bettergi-plugins` warehouse (store information, covers and icons of 9 plug-ins, build and release workflow), and the official source reading failed before the `store` branch was released for the first time, and the store displayed an error message.

## 10. Later

- Recommended banner: index increased by `featured: ["id", …]`, large cover carousel displayed at the top of the store.
- Sort by (recent updates, name), view only updates.
- The "Plug-ins" item in the navigation bar displays a small red dot when there is an update.
- Dependencies and automatic updates between plug-ins (the same as the scope of plugin-system.md, not done yet).

## 11. Confirmed decision

1. The official index is placed in the `store` branch of the `bettergi-plugins` warehouse, with one copy each in CNB and GitHub; the installation package is placed in Release on both sides, not in git (confirmed on 2026-12-04).
2. The official plug-in continues to release nupkg and is pushed to nuget.org; it is listed in the index as a `nuget` source after zip (3.1, 3.3). List `package_id` is used to check `nuget` sources.
3. The store does not provide pre-release versions of plug-ins: CI does not write pre-release versions into the index, and the client ignores versions with pre-release suffixes (Section 3).
4. The name and description of the first version of the index only support one language.
