## How to compile and run the entire project?

Please install the .NET 10 SDK and `10.0.22621.0` or higher Windows SDK before building.

### Rider (recommended)
1. `git clone https://github.com/babalae/better-genshin-impact.git`
2. It is recommended to use [Rider](https://www.jetbrains.com/zh-cn/rider/) to open this project. It's fast and free!

### Visual Studio 2026
1. `git clone https://github.com/babalae/better-genshin-impact.git`
2. You need to use [Visual Studio](https://visualstudio.microsoft.com/zh-hans/downloads/) that supports .NET 10 to open this project.

~~Please note that some files in the current `/Asset` directory are too large, such as map feature data (300M+), which need to be manually obtained from the Release package and copied to the corresponding compilation directory so that the software can run the corresponding functions normally. (Currently it only affects map tracking and automatic transmission related functions)~~ Now it has been thrown to nuget and can be directly compiled and built.

## How to build the complete package directly through Github Action?

First fork the project and enable GitHub Actions. Then commit `<commit>` and push to `<branch>` .

Finally go here `https://github.com/<your-user-name>/better-genshin-impact/actions/workflows/publish.yml` and click `Run workflow`:

- `Use workflow from` Select `<branch>`
- `BetterGI Version` Fill in `<current-version>+<commit hash>`
- `Kachina Installer Channel` Select `release` (no modification required)
- Do not check `创建 GitHub Release 草稿`

Click the green button `Run workflow` and wait for about 10 minutes.

Refresh the current page and click the latest Run. `BetterGI_7z` in `Artifacts` is the complete package built.


## Crash when running the project?

It may be that the Windows SDK version is not enough. Use the Visual Studio Installer to install `10.0.22621.0` and above versions of the Windows SDK, or edit a lower version of the `TargetFramework` project file.


## How to write the template resource Recognition.json for recognition

Reference:[RecognitionJson writing instructions](../Docs/technical/recognition-json.md)
