# BetterGenshinImpact.I18nSync

`BetterGenshinImpact.I18nSync` is used to scan `{i18n:T 中文原文}` in the main project XAML and a small amount of clearly marked C# UI copy, and automatically synchronize the multi-language Key in `BetterGenshinImpact/User/I18n/*.json`.

The original Chinese text serves as both i18n Key and default copy, so the XAML designer can directly display Chinese; when the target language does not have a corresponding translation, or the translation value is empty, the Chinese Key will also fall back to display when the program is running.

## Quick Start

Please run in the warehouse root directory:

```powershell
# 默认模式：补充缺少的 Key，并删除已经废弃的 Key
.\Build\Scripts\i18n-sync.ps1

# 只补充缺少的 Key，不删除废弃 Key
.\Build\Scripts\i18n-sync.ps1 -AddOnly

# 只检查默认同步模式是否会产生变更，不修改文件
.\Build\Scripts\i18n-sync.ps1 -Check

# 只检查“只补充”模式是否会产生变更，不修改文件
.\Build\Scripts\i18n-sync.ps1 -AddOnly -Check
```

The script will automatically pass the `BetterGenshinImpact` main project directory to the synchronization tool. Use this script first for daily development.

## XAML writing method

Directly use the Chinese interface text as the Key:

```xml
<TextBlock Text="{i18n:T 用户设置}" />
<Button Content="{i18n:T 保存}" />
<GroupBox Header="{i18n:T 自动战斗}" />
```

After synchronization, the same Key will be generated in the language file:

```json
{
  "保存": "",
  "用户设置": "",
  "自动战斗": ""
}
```

The value of the newly added Key will be intentionally left blank to facilitate searching and determining which translations have not been added. An empty string will not make the interface display empty, and `I18nService` will fall back to displaying the Chinese Key.

## Synchronous mode

| Calling method | Supplement missing Key | Delete obsolete Key | Write to file |
| --- | --- | --- | --- |
| Default | Yes | Yes | Yes |
| `-AddOnly` / `--add-only` | Yes | No | Yes |
| `-Check` / `--check` | Check by default mode | Check by default mode | No |
| `-AddOnly -Check` / `--add-only --check` | Yes | No | No |

An "obsolete key" is a key that exists in the language JSON but is no longer referenced by the current project's XAML or explicitly marked C# UI copy. The default mode will delete them; if you are refactoring the interface and do not want to clean up old keys for the time being, use `-AddOnly`.

The `Check` mode not only checks for missing or obsolete keys, but also checks whether the file sorting, indentation, line breaks, etc. comply with the tool's standardized output. When it finds anything that needs to be synchronized, the tool will not modify the file but will return exit code `1`.

## Run the tool directly

If you need to specify another project directory, or you can run it directly without going through the PowerShell script:

```powershell
dotnet run --project .\Build\BetterGenshinImpact.I18nSync\BetterGenshinImpact.I18nSync.csproj -- --project .\BetterGenshinImpact
```

Available parameters:

| Parameters | Description |
| --- | --- |
| `--project <目录>` | Specify the main project directory to be scanned, which must exist `BetterGenshinImpact.csproj` |
| `--extra-i18n-dir <目录>` | Additional synchronized language directories, such as the `I18n` directory of language plug-ins; repeatable, the Key is subject to the scan results of the main project |
| `--add-only` | Only supplement the missing Key and keep the discarded Key |
| `--check` | Only checks whether synchronization is required and does not write files |
| `-h`, `--help` | Display help information |

When `--project` is not passed in, the tool will locate the main project in the following order:

1. When the current directory contains `BetterGenshinImpact.csproj`, use the current directory.
2. Otherwise try to use the `BetterGenshinImpact` subdirectory under the current directory.

## Language file convention

The files for the built-in languages ​​are located at:

```text
BetterGenshinImpact/User/I18n/
```

For example:

```text
en.json
ja.json
ru.json
```

Languages ​​such as Italian are provided by language plugins in the `bettergi-plugins` repository (see [Interface language plug-in](../../Docs/design/ui-language-plugin.md)), with files in `bettergi-plugins/src/BetterGI.Plugin.Lang*/I18n/`. When `i18n-sync.ps1` discovers a `bettergi-plugins` warehouse at the same level, it will synchronize the `I18n` directories of each plug-in through `--extra-i18n-dir`. The synchronization rules are the same as the built-in languages.

The synchronization rules are as follows:

- Process all `*.json` files in these directories.
- JSON files whose names begin with `_` will be ignored and can be used to save auxiliary files that do not participate in synchronization.
- The translation value of the existing Key will be retained as it is.
- The translation value of the new Key is always written as an empty string `""`.
- Default mode deletes Keys that no longer exist in the XAML; `AddOnly` mode keeps them.
- All Keys will be sorted by `StringComparer.Ordinal` before each write.
- The output format is two-space indentation, LF newline, UTF-8 without BOM.
- Only language files whose contents have actually changed will be written.

## Key extraction rules

The tool will recursively scan the `*.xaml` and `*.cs` files in the project and follow the following rules:

- Extract `{i18n:T ...}` from the XML attribute value.
- Extract the strings in `I18nService.Instance.Translate("...")` and `new HotKeySettingModel("...")` / `new StatusItem("...")` that are clearly used as the UI copy Key, and restore C# string escapes.
- Ignore `bin` and `obj` directories.
- Text in XAML comments will not be extracted.
- Text in C# line comments and block comments will not be extracted.
- Only one copy of the same Key is kept.
- JSON format errors, duplicate Keys or non-string translation values ​​will cause synchronization to fail to avoid overwriting abnormal data.
- Verify and generate the synchronization plan for all files first, and then start writing after confirming that there are no errors to avoid updating only a part of the language files.

## Recommended workflow

1. Add, modify or delete `{i18n:T 中文原文}` in XAML.
2. Run `.\Build\Scripts\i18n-sync.ps1` to synchronize all language files.
3. Search the JSON of each language for items with a value of `""` and add translations.
4. Run `.\Build\Scripts\i18n-sync.ps1 -Check` before submitting.
5. Check the Git difference to confirm that the deleted obsolete keys are as expected.

If the interface reconstruction has not been completed, it is recommended to temporarily use `-AddOnly` in step 2, and then run the default mode to uniformly clean up abandoned keys after the XAML adjustment is completed.

## CI Check

Can be run in a continuous integration environment:

```powershell
pwsh .\Build\Scripts\i18n-sync.ps1 -Check
```

Exit code convention:

| Exit code | Meaning |
| --- | --- |
| `0` | Synchronization successful, or check to confirm that no changes are required |
| `1` | `Check` Pattern discovery of content that needs to be synchronized |
| `2` | Parameter errors, path errors, XAML/JSON parsing failure and other execution errors |

## FAQ

### Why is the translation value an empty string after adding Key?

This is expected behavior. The empty string is used to mark the content to be translated. When running, the Chinese Key will fall back and no blank will be displayed.

### Why does the `Check` pattern return failure but there is no missing Key?

There may be obsolete keys in the file, or the formats such as sorting, indentation, and line breaks may be inconsistent with the tool's standardized output. Run the corresponding synchronization mode first, and then check the Git differences.

### A certain Key is deleted by default synchronization, what should I do?

Confirm that the Key is still used in the real XAML property. References in comments are not considered valid references. Please use `-AddOnly` when you need to temporarily retain the old Key during reconstruction.

### Modified JSON, but the interface still displays Chinese Key

Please confirm that the Key in the current language file is completely consistent with the original Chinese text of XAML, and the translation value is not an empty string or pure blank. Key comparison is case-sensitive and does not automatically ignore leading and trailing spaces.
