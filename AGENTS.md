#Project agreement

- Use Windows environment and communicate in Simplified Chinese.
- C# files must use UTF-8 BOM-free encoding to avoid garbled characters.
- Keep existing comments, you can modify or add them, do not delete them at will.
- Please do not use the full path for classes unless there is a conflict

## Design principles

- When designing, first clarify the responsibilities, boundaries and dependency directions of each layer, keep the layering clear, and avoid cross-layer coupling.
- The core code is kept simple and easy to understand, directly expressing business intentions and avoiding unnecessary abstraction and complexity.
- For the first time, it focuses on the main process and clear requirements, without over-designing for subtle boundary issues; scenarios that are not yet processed can be recorded with comments.
- The UI layer can carry the necessary complexity for the interactive experience while adhering to MVVM and layered boundaries; the overall UI/UX should be intuitive, easy to use, and consistent with user intuition.

## Code specifications

- New classes, attributes, fields and methods must be commented; the core logic, execution steps and logical blocks must also be explained.
- Important C# files generally only contain one class; enumerations or small classes with a single purpose can be combined and stored.
- Nullable types are annotated with `?`.
- Use `_camelCase` for private fields and `PascalCase` for public properties.
- It is forbidden to add `BetterGenshinImpact/Assets` directories. Resources are provided by `BetterGI.Assets.*` external packages. New resources need to be manually modified to the corresponding NuGet package.

## Framework and MVVM

Main dependencies: WPF-UI 4.0.2, gong-wpf-dragdrop 3.2.1, CommunityToolkit.Mvvm 8.2.2, Microsoft.Xaml.Behaviors.Wpf 1.1.122.

- ViewModel must inherit from `ObservableObject` directly or indirectly; the project's `ViewModel` base class already satisfies this requirement.
- Use `[ObservableProperty]` to generate attributes and `[RelayCommand]` to generate commands; asynchronous commands return `Task`.
- View injects ViewModel through the constructor and follows the `DataContext` convention of the page where it is located; the XAML binding path must be consistent with it to avoid complex logic.
- When XAML binds read-only properties, computed properties, or plain display text, you must explicitly specify `Mode=OneWay` and do not rely on the default binding mode of the target dependency property. Especially `Run.Text` defaults to two-way binding, binding read-only properties will throw an exception when loading XAML. Example: `<Run Text="{Binding TriggerDirectory, Mode=OneWay}" />`.
- Only use `Mode=TwoWay` for bindings that need to write back user input to writable properties; when adding or modifying a view containing `Run.Text`, you must check the direction of all display bindings.
- The parent control resource tree has not been added to the subview when it is constructed. `StaticResource` must be parsable in this view or an explicitly merged dictionary; it is prohibited to rely on parent view resources that are attached later. New category templates must verify the actual instantiation and layout, and cannot only rely on compilation as the basis for XAML availability.
- The local style of the control should inherit the corresponding WPF-UI default style through `BasedOn`; the `ContentControl` hosting the category view must explicitly stretch the content to avoid overwriting the theme state or causing content shrinkage.
- Prioritize the use of Behaviors for interaction and avoid writing interaction logic that does not comply with MVVM in the code behind.
- Register dependencies in `App.xaml.cs`: the page uses `services.AddView<ExamplePage, ExampleViewModel>()`, and the singleton service uses `services.AddSingleton<IExampleService, ExampleService>()`.
- The theme background must be enabled for new windows; simple dialog boxes should be given priority over `ThemedMessageBox`, and do not use the `MessageBox` that comes with WPF.
- Newtonsoft.Json is preferred for JSON serialization; if the model has been serialized by System.Text.Json, System.Text.Json is used for deserialization.
- Multilingualism is divided into two categories, do not mix them:
  - UI copywriting: Use `{i18n:T 简体原文}` for XAML and `I18nService` for code.
  - Text matching the game client text (OCR target, button text, etc.): use `GameTextService.Instance.Get(GameTextKeys.Xxx.Yyy, 游戏语言)`, the text is placed in `GameTask/I18n/{lang}.json`, the key uses English semantic identification (`<模块>.<名称>`), and the new key must be registered to `GameTextKeys` and `zh-Hans.json` at the same time. Do not add any more `.resx` / `IStringLocalizer`.

## Identification and simulation operations

- There must be an appropriate delay before recognizing images after keyboard and mouse operations: there is usually a 30-60 ms delay in game response, and there is also a delay in the screenshot source.
- There also needs to be a reasonable interval between keyboard and mouse operations to avoid losing input due to too fast operations in 30 fps games.

## Compilation verification

It is prohibited to directly run the main program for testing or screenshots (including starting exe, `dotnet run` or starting through IDE). The main program requires administrator rights. Harness cannot complete simulation testing and screenshot sensing by starting the exe, so do not start the main program as a verification step.

Execute the following command in the root directory of the warehouse, and only errors will be output; the exit code 0 indicates success, and non-0 indicates failure. Just compile and pass, no need to run the program; if the program occupation causes failure, just stop the verification and explain, no need to continue trying.

```powershell
dotnet msbuild BetterGenshinImpact.sln -restore -p:Configuration=Debug -nologo -tl:off -clp:ErrorsOnly
```

## Code review

Read and follow [.agents/code-review.md](.agents/code-review.md) only when performing code reviews.
