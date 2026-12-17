# Game text multi-language (GameText) transformation design

## 1. Background

BetterGI currently has two sets of multi-language mechanisms, serving two **mutually independent** dimensions:

| | UI copywriting | In-game text recognition |
|---|---|---|
| Purpose | Interface text for the user | The target text to be matched with the OCR result must be exactly the same as the game client display |
| Language source | `OtherConfig.UiCultureInfoName` | `OtherConfig.GameCultureInfoName` |
| Implementation | `I18nService` + `{i18n:T 简体原文}` | `.resx` + `IStringLocalizer<T>` + `CultureHelper.WithCultureGet` |
| Resources | `User/I18n/{en,it,ja,ru}.json`, key is the original simplified text; traditional Chinese is converted by OpenCC runtime | 10 groups `.resx`, each group `en/fr/it/zh-Hans/zh-Hant`, key is also the original simplified text |

The interface language and the game language can be different (Chinese interface + English client is very common), and the game text requires verbatim accuracy (the words converted by OpenCC may not be consistent with the game), so the two dimensions should be retained. However, the implementation of the game side has the following problems.

### 1.1 The game language can be selected to an unsupported language, and the recognition silently fails.

The game language drop-down box and UI language in `CommonSettingsPage.xaml` share `LanguageDict` (`zh-Hans, zh-Hant, en, ja, ru, it`), while resx only has `en/fr/it/zh-Hans/zh-Hant`, and there is no default resx without language suffix.

After selecting `ja`/`ru`, `IStringLocalizer` cannot find the resource and directly returns the Simplified Chinese key (such as `"复苏"`). Use it to match the Japanese/Russian OCR results. All judgments such as recovery, reward, secret realm, and teleportation fail, and there is no log. Conversely, `fr` has full resx, but is not in the dropdown.

### 1.2 The value acquisition method is cumbersome and the thread Culture will be temporarily modified.

Three steps are repeated for each call point (about 45 in total):

```csharp
CultureInfo cultureInfo = new CultureInfo(TaskContext.Instance().Config.OtherConfig.GameCultureInfoName);
IStringLocalizer stringLocalizer = App.GetService<IStringLocalizer<BvResxHelper>>() ?? throw new Exception();
string revival = stringLocalizer.WithCultureGet(cultureInfo, "复苏");
```

`IStringLocalizer` does not support passing culture, `CultureHelper.Use` can only be temporarily rewritten `CultureInfo.CurrentCulture/CurrentUICulture` and then changed back. This is an implicit thread state side effect. At the same time, `I18nService.ChangeLanguage` can also write `DefaultThreadCurrentUICulture`, and the two mechanisms are coupled to each other at the point of Culture.

There are also some scattered forms:
- `BvResxHelper` is an empty abstract class, just for the static class `Bv` to serve as the generic parameter of `IStringLocalizer<T>`.
- `BaseTaskParam<T>`, fishing `Behaviours`, etc. pass `IStringLocalizer` along as construction parameters.

### 1.3 Using simplified original text as key is not suitable for game text

It is reasonable to use the original Simplified text as the key on the UI side: Simplified Chinese is the source language of the UI. If the translation is missing, the original Chinese text will be displayed and users can still understand it. The game side is different:

- **Simplified Chinese is just one of many client languages. ** The value of the simplified client is not always equal to the original text. For example, the simplified value of `挑战达成` is regular `(挑战|达成)`, and `自动退出` is `(自动|退出)`. Key and value look the same but have different meanings, making them easy to correct.
- ** values ​​​​are always OCR matching patterns, not translations. ** For example, `en` in `石化古树 → etrified`, `复苏 → revival`, `1星圣遗物 → 1-Star.*Artifacts`. It makes no sense to understand key as "original text". Key only needs to express "what is being recognized."
- **Reverting to the original Chinese text has no meaning. ** If a non-Chinese client gets a Chinese key, it will inevitably fail to match; instead of covering it up as "like it has a value", it is better to clearly record it as a missing item.
- **Chinese key cannot be checked at compile time in the code. ** If you write a wrong word, you will be silently regressed without any prompt.

### 1.4 Resources are scattered and no one notices the missing items

Statistics on existing resx (10 groups of 63 keys in total, 62 after deduplication; another 6 keys are used in the code but do not have any resx entries):

- `AutoDomainTask`: `en/fr/zh-Hant` is missing `快速编队`, `限时全部开放`, `限时开放`; `it` is missing 12 items. `匹配挑战` Used in code, all languages ​​​​have no entries.
- `TpTask`: `it` is missing `至冬`; `CheckRewardsTask`: `it` is missing `委托`, `每日委托奖励`.
- `GoToSereniteaPotTask` calls `IStringLocalizer<GoToSereniteaPotTask>` (`阿圆`, `壶灵`, `<壶灵>`, `信任`, `洞天百宝`), but there is no corresponding resx at all. You can only get the simplified original text in any game language.
- The key that is repeated across groups is only `委托` (`CheckRewardsTask` and `ClaimEncounterPointsRewardsTask`), which have been translated consistently, but `it` has `Incarichi` in the latter, but is missing in the former. Group storage results in multiple copies of the same word being maintained.
- `View/Converters/CultureInfoNameToKVPConverter.*.resx` has only one key `简体中文`, and `CultureInfoNameToKVPConverter.GetDisplayName` has been changed to hard-coded `switch`. These 5 files have no references.

The complete list can be found in the "Missing Languages" column of Appendix A.

## 2. Goals and non-goals

**Target**
1. The game language drop-down box only lists the languages ​​actually supported by the game text table.
2. Add `GameTextService`, replace resx with JSON table, change the key to English semantic identifier, and the value will no longer modify the thread Culture.
3. Delete resx, `BvResxHelper`, `CultureHelper` and other codes and resources that are no longer needed.

**Non-Target**
- The two dimensions of UI copywriting and game text are not merged, and the UI side continues to use the original simplified text as the key.
- The semantics of "taking the text once during construction and unchanged during execution" of each task will not be changed. Switching the game language during running still requires restarting the task to take effect, which is consistent with the current situation.
- Missing translations will not be completed in this article. Missing items are listed by the test baseline and filled in by someone familiar with the corresponding client to avoid writing incorrect text based on guesswork.

## 3. Design

### 3.1 File layout

```
BetterGenshinImpact/GameTask/I18n/
├── zh-Hans.json
├── zh-Hant.json
├── en.json
├── fr.json
└── it.json
```

- Like `User/I18n`, copy it to the output directory in the `None` + `CopyToOutputDirectory` method, so that you can directly hot-repair JSON after the game updates the text without having to recompile.
- Do not place it under `User/I18n`, because that is where the UI copy and user-editable area are, and mixing them will blur the boundary between them again.
- Do not add `BetterGenshinImpact/Assets` directories (comply with `AGENTS.md` convention).

### 3.2 key rules

The key is an **English semantic identifier**, not the original text in any language:

- The format is `<模块>.<名称>`, which can be multi-level, each PascalCase segment, such as `Domain.ChallengeCompleted`, `Artifact.Affix.CRITRate`.
- Modules are divided by **game interface/function**, not by C# class. Text shared by multiple tasks is placed in common modules such as `Common` and `Resin` to avoid repeated maintenance like `委托`.
- The name describes "what is recognized" and does not describe the matching writing method. For example `Domain.RetryPrompt` instead of `Domain.StillChallengeDomainRegex`.
- If you can reuse English terms in the game, just reuse them directly (`Map.Area.Fontaine`, `Resin.Condensed`, `Artifact.Affix.CRITDMG`) to facilitate comparison with the English client.
- All keys are defined in `GameTextKeys` as constants in the code, and the caller does not write string literals:

```csharp
namespace BetterGenshinImpact.GameTask.I18n;

public static class GameTextKeys
{
    public static class Common
    {
        public const string Revive = "Common.Revive";
        public const string Commissions = "Common.Commissions";
        // ...
    }

    public static class Domain
    {
        public const string ChallengeCompleted = "Domain.ChallengeCompleted";
        public const string RetryPrompt = "Domain.RetryPrompt";
        // ...
    }
}
```

For a comparison of all 68 keys with the original Chinese keys, see Appendix A.

### 3.3 Table format and examples

One flat JSON object per language: key is the semantic identifier of 3.2, and value is the actual text or matching pattern in the language client (possibly regex, whether to use regex is up to the caller, as is the status quo).

**zh-Hans is also a complete table**, there is no longer the convention of "missing items equal to the key itself"; it is a baseline language, and every key used in the code must exist in zh-Hans.

The JSON expected to be generated after migration (excerpt, all values ​​are from existing resx, no translations are added):

`zh-Hans.json`
```json
{
  "Common.Revive": "复苏",
  "Common.Commissions": "委托",
  "Resin.Original": "原粹树脂",
  "Domain.ChallengeCompleted": "(挑战|达成)",
  "Domain.AutoLeaving": "(自动|退出)",
  "Domain.RetryPrompt": "是否仍要.*挑战.*秘境",
  "Domain.QuickSetup": "快速编队",
  "Artifact.Star1": "1星圣遗物",
  "Artifact.Affix.CRITRate": "暴击率",
  "Map.Area.Fontaine": "枫丹",
  "SereniteaPot.Ayuan": "阿圆"
}
```

`en.json`
```json
{
  "Common.Revive": "revival",
  "Common.Commissions": "Commissions",
  "Resin.Original": "Original Resin",
  "Domain.ChallengeCompleted": "(Challenge|Completed)",
  "Domain.AutoLeaving": "Leaving",
  "Domain.RetryPrompt": "still.*[Dd]omain",
  "Artifact.Star1": "1-Star.*Artifacts",
  "Artifact.Affix.CRITRate": "CRIT Rate",
  "Map.Area.Fontaine": "Fontaine"
}
```

`zh-Hant.json`
```json
{
  "Common.Revive": "復甦",
  "Common.Commissions": "委[託話]",
  "Resin.Original": "原粹樹脂",
  "Domain.ChallengeCompleted": "(挑戰|達成)",
  "Domain.RetryPrompt": "是否仍要.*挑戰.*秘境",
  "Artifact.Star1": "一星聖遺物",
  "Map.Area.Fontaine": "楓丹"
}
```

`it.json`
```json
{
  "Common.Revive": "Rianima",
  "Common.Commissions": "Incarichi",
  "Domain.ChallengeCompleted": "(Sfida|completata)",
  "Domain.QuickSetup": "Configurazione rapida",
  "Artifact.Star1": "Manufatti.*da.*1★?",
  "Map.Area.Fontaine": "Fontaine"
}
```

illustrate:
- There are no `Domain.QuickSetup` and `SereniteaPot.Ayuan` in `en.json`, and there are no `Resin.Original` and `Domain.RetryPrompt` in `it.json`. They are all missing items in the original resx. They will remain missing during migration and will be handed over to the test baseline for tracking (see Section 5).
- The value of `Common.Commissions` in `it.json` comes from `ClaimEncounterPointsRewardsTask.it.resx`. After the merge, `CheckRewardsTask` can also be used, fixing the inconsistency in 1.4.
- Traditional Chinese does not perform OpenCC fallback and must explicitly write the table. The wording used in the Traditional Chinese client should be consistent with the game, the results of automatic conversion are unreliable, and missing items should be exposed instead of being covered up by the "looks like right" conversion results.

### 3.4 GameTextService

```csharp
namespace BetterGenshinImpact.GameTask.I18n;

/// <summary>
/// 游戏内识别文本服务。key 见 GameTextKeys，value 为对应游戏客户端语言的实际显示文本（可能是正则）。
/// 与界面语言（I18nService）相互独立，不读写任何线程 Culture。
/// </summary>
public sealed class GameTextService
{
    public const string BaseLanguage = "zh-Hans";

    /// <summary>游戏文本表支持的语言，也是游戏语言下拉框的数据源。</summary>
    public static IReadOnlyList<string> SupportedLanguages { get; } = ["zh-Hans", "zh-Hant", "en", "fr", "it"];

    public static GameTextService Instance { get; }

    /// <summary>按当前游戏语言（OtherConfig.GameCultureInfoName）取值。</summary>
    public string Get(string key);

    /// <summary>按指定游戏语言取值，主要供单元测试和需要显式语言的调用方使用。</summary>
    public string Get(string key, string language);

    public bool TryGet(string key, string language, [NotNullWhen(true)] out string? value);
}
```

Value rules (**Missing text is expected, silent rollback, no logs**):

| situation | return value |
|---|---|
| The key exists in the target language table | The value of the target language |
| The target language is missing, zh-Hans has | The value of zh-Hans (consistent with the current "fallback to the original simplified text" behavior, to avoid regression introduced by transformation) |
| zh-Hans does not have | the key itself (indicating that an unregistered key is used in the code, which is blocked by unit testing) |
| `language` is not in `SupportedLanguages` | Process as zh-Hans |
| The language file does not exist | Treated as an empty table, fallback according to the above rules |

Missing items are not reported at runtime, but are instead tracked by the missing item baseline test in Section 5.

Implementation points:
- **Loading**: Lazy loading when each language is used for the first time, parsed to `FrozenDictionary<string, string>`, cached in `ConcurrentDictionary<string, Lazy<FrozenDictionary<string, string>>>`. The table is immutable after loading, and multi-threaded reading does not require locking. In a multi-instance scenario, each process is loaded independently and there is no shared state.
- **File Corruption**: JSON parsing failure is the only log record (`Error`, each language is only loaded once, so there is a maximum of one). It is then regarded as an empty table and rolled back according to the above table without throwing an exception. This ensures that the task startup will not crash due to a file being damaged.
- **Serialization**: Use Newtonsoft.Json (consistent with `I18nService`, adheres to `AGENTS.md` convention).
- **Injection**: Same as `I18nService`, providing `Instance` singleton, while `services.AddSingleton(GameTextService.Instance)` is in `App.xaml.cs`. Static classes `Bv` and other places where it is inconvenient to inject directly use `Instance`. Injectable task classes use constructor injection first.

Comparison before and after the call point transformation:

```csharp
// 改造前
CultureInfo cultureInfo = new CultureInfo(TaskContext.Instance().Config.OtherConfig.GameCultureInfoName);
IStringLocalizer stringLocalizer = App.GetService<IStringLocalizer<BvResxHelper>>() ?? throw new Exception();
string revival = stringLocalizer.WithCultureGet(cultureInfo, "复苏");

// 改造后
string revival = GameTextService.Instance.Get(GameTextKeys.Common.Revive);
```

### 3.5 Dynamic key: Mapping of Chinese business values ​​to keys

There are three places where the caller passes in Chinese business values ​​at runtime instead of fixed strings:

| Caller | Source of runtime value | Processing method |
|---|---|---|
| `TpTask.TrySwitchArea(areaName)` | `Country`, `MapTypes`, `Description`, `GoToSereniteaPotTask` and incoming `"尘歌壶"` are all Chinese region names | `TpTask` maintain static mapping `{"蒙德" → GameTextKeys.Map.Area.Mondstadt, ...}` |
| `AutoDomainTask.ResolveResinNamePattern(resinName)` | Resin name in user configuration, Chinese | `AutoDomainTask` Maintain static mapping within `{"原粹树脂" → GameTextKeys.Resin.Original, ...}` |
| `ArtifactAffix.DefaultStrDic` | Entry type enumeration → Chinese name | changed to enumeration → key, `ATK/ATKPercent` are mapped to `Artifact.Affix.ATK`, and the rest are the same |

The Chinese business value itself (transmission point data, user configuration) is not within the scope of this change. When the mapping table cannot be found, the original value is used directly as the matching text, which is consistent with the current situation and no logs are recorded (for example, the names of sub-maps such as `TpTask` Middle Rock Abyss and Yuanxia Palace do not have game text).

### 3.6 Game language drop-down box (GameLanguageDict)

- `CommonSettingsPageViewModel` Added `GameLanguageDict`, the data comes from `GameTextService.SupportedLanguages`; `ItemsSource` of the game language drop-down box in `CommonSettingsPage.xaml` is changed to bind it. The UI language continues to use `LanguageDict`.
- `CultureInfoNameToKVPConverter.GetDisplayName` supplemented by `"fr" => "Français"`.
- **Configuration Migration**: If `GameCultureInfoName` is not in `SupportedLanguages` at startup (Historically optional `ja`/`ru`), reset to `zh-Hans`, save the configuration, and log `Warning` to prompt the user to manually confirm the game language. These user identifications were originally invalid before the transformation. After the reset, at least the drop-down box can display a legal value. Migration logic is placed alongside the existing UI language migration code in `App.xaml.cs`.

### 3.7 Delete list

| Delete item | Description |
|---|---|
| `GameTask/**/*.resx` (50) | Data migration `GameTask/I18n/*.json` |
| `View/Converters/CultureInfoNameToKVPConverter.*.resx`(5) | No citations |
| `GameTask/Common/BgiVision/BvResxHelper.cs` | Only as a generic placeholder |
| `Helpers/CultureHelper.cs` | `WithCultureGet` / `Use` Only used by game text |
| `BaseTaskParam<T>.StringLocalizer`, and the `IStringLocalizer` parameter | in `TpTaskParam`, `AutoFishingTaskParam`, `AutoArtifactSalvageTaskParam`, and fishing `Behaviours`/`AutoFishingTaskCatalog` are changed to use `GameTextService` directly. The generic parameter `T` only exists for `IStringLocalizer<T>` and is removed altogether. `BaseTaskParam<T>` is changed to `BaseTaskParam`; `GameCultureInfo` is retained (it is also used to parse numbers when decomposing holy relics) |
| `services.AddLocalization()` in `App.xaml.cs` | No more consumers |
| `Microsoft.Extensions.Localization` package reference | Make sure there are no other references before deleting; `using` among `AutoEatParam.cs` and `CommonSettingsPageViewModel.cs` are residual, clean them up together |
| `Test/.../LocalizationFixture.cs` | Test changed to direct construction `GameTextService` |

## 4. Migration steps

Each step requires `dotnet build BetterGenshinImpact.sln -c Debug` to pass at the end.

1. **GameLanguageDict (independent, can be merged first)**
   - Add `GameLanguageDict` and bind it to the game language drop-down box, add `fr` display name, and start migration.
   - In this step, temporarily write the support list in ViewModel, and then change it to reference `GameTextService.SupportedLanguages` in step 2.
2. **GameTextService and data migration**
   - Write a one-time export script: read 10 sets of resx, rewrite the Chinese key into a semantic key according to the mapping in Appendix A, and merge the output to `GameTask/I18n/{lang}.json`. Filter sample items in resx template comments when exporting to detect cross-group conflicts (currently only `委托`, no conflicts). zh-Hans The original missing entries are filled in with the original Chinese key as the value (consistent with the current rollback behavior). The script is not stored in the database, but the exported results are stored in the database.
   - Added `GameTextKeys`, `GameTextService`, configured JSON in csproj and copied it to the output directory, and registered it in `App.xaml.cs`.
   - Replace 45 `WithCultureGet` calls with `GameTextKeys` constants one by one, and add mapping to dynamic key by 3.5.
3. **Cleaning**
   - Delete according to the list of 3.7; update the unit test; add a convention in `AGENTS.md`: "UI copywriting uses `{i18n:T 简体原文}` / `I18nService`; text matching the game client text uses `GameTextService` + `GameTextKeys`, write `GameTask/I18n/*.json`, and the key uses English semantic identification."

## 5. Test

- **key registration** (new): All constants of reflection enumeration `GameTextKeys` must exist in `zh-Hans.json`; keys other than `GameTextKeys` cannot appear in each JSON (to prevent spelling errors and leftover dead keys).
- **Missing Key Baseline** (New): For each non-baseline language, calculate the missing keys in `GameTextKeys` and compare with the known missing key baseline in Appendix A. The test fails when a missing item is added, and the baseline is reduced synchronously after filling in the translation, thus forcing the translation to be filled in instead of silently rolling back.
- **Format**: Every JSON can be parsed by Newtonsoft.Json as `Dictionary<string, string>` without null values.
- **Behavior**: `Get` returns zh-Hans value when the target language is missing; unsupported languages ​​​​are treated as zh-Hans; `Domain.ChallengeCompleted` returns `(挑战|达成)` under zh-Hans.
- **Data consistency** (one-time execution during migration): Compare the original resx value and the exported JSON value one by one, and they must be completely equal.
- **Migration**: `AutoArtifactSalvageTaskTests`, `BehavioursTests` changed to use `GameTextService`. The expected text by language given in `PaddleOcrServiceTests` can be used to cross-check the exported JSON.

## 6. Risks

| Risk | Response |
|---|---|
| The export script has omitted items or changed the text (blank, escaped) | After exporting, compare the values ​​of resx and JSON one by one, submit them only if they are all equal |
| Missing dynamic key mapping (new region, resin name) | If the mapping cannot be found, the original value will be matched, and the behavior is consistent with the current situation; when adding a new region, it needs to be registered in the mapping and JSON at the same time |
| Users manually modify JSON | If parsing fails, it will be treated as an empty table and `Error` will be logged. The behavior will degrade to "fallback zh-Hans value", which is consistent with the current missing item behavior and will not crash |
| Third-party script or plug-in dependency `IStringLocalizer` | No externally visible API was found in the warehouse to expose it; the JS script interface does not involve resx |
| `ja`/`ru` User configuration is reset | The identification of these users before the transformation has become invalid; during the reset, a log is generated to prompt the user for confirmation |

## Appendix A: key comparison table

Organized by existing resx and code call points, there are 68 keys in total. "Missing language" means that the key does not exist in the language JSON after migration (the runtime silently falls back to the zh-Hans value), which is the initial content of the missing item baseline in Section 5.

| New key | Old key (simplified original) | Where used | Missing language |
|---|---|---|---|
| `Common.Revive` | `复苏` | BvStatus | — |
| `Common.Commissions` | `委托` | CheckRewardsTask, ClaimEncounterPointsRewardsTask | — |
| `Common.Skip` | `跳过` | AutoDomainTask | — |
| `Common.ClickAnywhereToClose` | `点击任意位置关闭` | AutoDomainTask | — |
| `Common.Use` | `使用` | AutoDomainTask.PressUseResin (multi-task sharing) | `it` |
| `Common.Cancel` | `取消` | AutoDomainTask | `it` |
| `Resin.Original` | `原粹树脂` | AutoDomainTask.PressUseResin | `it` |
| `Resin.Condensed` | `浓缩树脂` | AutoDomainTask.PressUseResin | `it` |
| `Resin.Transient` | `须臾树脂` | AutoDomainTask.PressUseResin | `it` |
| `Resin.Fragile` | `脆弱树脂` | AutoDomainTask.PressUseResin | `it` |
| `Resin.ReplenishOriginal` | `补充原粹树脂` | AutoDomainTask | `it` |
| `Resin.Insufficient` | `数量不足` | AutoDomainTask | `it` |
| `Domain.ChallengeCompleted` | `挑战达成` | AutoDomainTask | — |
| `Domain.AutoLeaving` | `自动退出` | AutoDomainTask | — |
| `Domain.LeyLineDisorder` | `地脉异常` | AutoDomainTask | — |
| `Domain.MatchingChallenge` | `匹配挑战` | AutoDomainTask | `zh-Hant`, `en`, `fr`, `it` |
| `Domain.QuickSetup` | `快速编队` | AutoDomainTask | `zh-Hant`, `en`, `fr` |
| `Domain.LimitedTimeFullyOpen` | `限时全部开放` | AutoDomainTask | `zh-Hant`, `en`, `fr` |
| `Domain.LimitedTimeOpen` | `限时开放` | AutoDomainTask | `zh-Hant`, `en`, `fr` |
| `Domain.SinglePlayerChallenge` | `单人挑战` | AutoDomainTask | `it` |
| `Domain.StartChallenge` | `开始挑战` | AutoDomainTask | `it` |
| `Domain.RetryPrompt` | `是否仍要.*挑战.*秘境` | AutoDomainTask | `it` |
| `Domain.PetrifiedTree` | `石化古树` | AutoDomainTask | `it` |
| `Artifact.QuickSelect` | `快速选择` | AutoArtifactSalvageTask | — |
| `Artifact.Star1` | `1星圣遗物` | AutoArtifactSalvageTask | — |
| `Artifact.Star2` | `2星圣遗物` | AutoArtifactSalvageTask | — |
| `Artifact.Star3` | `3星圣遗物` | AutoArtifactSalvageTask | — |
| `Artifact.Star4` | `4星圣遗物` | AutoArtifactSalvageTask | — |
| `Artifact.Affix.ATK` | `攻击力` | ArtifactAffix (ATK/ATKPercent) | — |
| `Artifact.Affix.DEF` | `防御力` | ArtifactAffix (DEF/DEFPercent) | — |
| `Artifact.Affix.HP` | `生命值` | ArtifactAffix (HP/HPPercent) | — |
| `Artifact.Affix.CRITRate` | `暴击率` | ArtifactAffix | — |
| `Artifact.Affix.CRITDMG` | `暴击伤害` | ArtifactAffix | — |
| `Artifact.Affix.ElementalMastery` | `元素精通` | ArtifactAffix | — |
| `Artifact.Affix.EnergyRecharge` | `元素充能效率` | ArtifactAffix | — |
| `Artifact.Affix.HealingBonus` | `治疗加成` | ArtifactAffix | — |
| `Artifact.Affix.PhysicalDMGBonus` | `物理伤害加成` | ArtifactAffix | — |
| `Artifact.Affix.PyroDMGBonus` | `火元素伤害加成` | ArtifactAffix | — |
| `Artifact.Affix.HydroDMGBonus` | `水元素伤害加成` | ArtifactAffix | — |
| `Artifact.Affix.DendroDMGBonus` | `草元素伤害加成` | ArtifactAffix | — |
| `Artifact.Affix.ElectroDMGBonus` | `雷元素伤害加成` | ArtifactAffix | — |
| `Artifact.Affix.AnemoDMGBonus` | `风元素伤害加成` | ArtifactAffix | — |
| `Artifact.Affix.CryoDMGBonus` | `冰元素伤害加成` | ArtifactAffix | — |
| `Artifact.Affix.GeoDMGBonus` | `岩元素伤害加成` | ArtifactAffix | — |
| `Fishing.Fish` | `钓鱼` | AutoFishing Behaviors | — |
| `Fishing.Bite` | `上钩` | AutoFishing Behaviors | — |
| `Map.Area.Mondstadt` | `蒙德` | TpTask | — |
| `Map.Area.Liyue` | `璃月` | TpTask | — |
| `Map.Area.Inazuma` | `稻妻` | TpTask | — |
| `Map.Area.Sumeru` | `须弥` | TpTask | — |
| `Map.Area.Fontaine` | `枫丹` | TpTask | — |
| `Map.Area.Natlan` | `纳塔` | TpTask | — |
| `Map.Area.NodKrai` | `挪德卡莱` | TpTask | — |
| `Map.Area.Snezhnaya` | `至冬` | TpTask | `it` |
| `Map.Area.SereniteaPot` | `尘歌壶` | TpTask | — |
| `Rewards.DailyClaimed` | `今日奖励已领取` | CheckRewardsTask | — |
| `Rewards.DailyCommissionRewards` | `每日委托奖励` | CheckRewardsTask | `it` |
| `BattlePass.OneClick` | `一键` | ClaimBattlePassRewardsTask | — |
| `BattlePass.Claim` | `领取` | ClaimBattlePassRewardsTask | — |
| `Guild.Katheryne` | `凯瑟琳` | GoToAdventurersGuildTask | — |
| `Guild.Daily` | `每日` | GoToAdventurersGuildTask | — |
| `Guild.Expedition` | `探索` | GoToAdventurersGuildTask | — |
| `Crafting.Craft` | `合成` | GoToCraftingBenchTask | — |
| `SereniteaPot.Ayuan` | `阿圆` | GoToSereniteaPotTask | `zh-Hant`, `en`, `fr`, `it` |
| `SereniteaPot.Tubby` | `壶灵` | GoToSereniteaPotTask | `zh-Hant`, `en`, `fr`, `it` |
| `SereniteaPot.TubbyTitle` | `<壶灵>` | GoToSereniteaPotTask | `zh-Hant`, `en`, `fr`, `it` |
| `SereniteaPot.Trust` | `信任` | GoToSereniteaPotTask | `zh-Hant`, `en`, `fr`, `it` |
| `SereniteaPot.RealmDepot` | `洞天百宝` | GoToSereniteaPotTask | `zh-Hant`, `en`, `fr`, `it` |
