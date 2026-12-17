# Code review rules

- Results are in Simplified Chinese; class names, method names, variable names, paths, code snippets and error messages remain in the original text. The first time a technical term appears, "中文(English)" can be used.
- Prioritize checking for crashes, deadlocks, resource leaks and data races, focusing on:
  - Asynchronous tasks, `CancellationToken`, thread switching and STA UI thread.
  - Release of `Mat`, `Bitmap`, `Stream`, `CancellationTokenSource`, etc. `IDisposable` objects.
  - Shared state conflicts in game input, screenshots, and multi-instance scenes.
- Do not raise purely style issues unless they affect correctness, maintainability, or performance.
- Each problem includes: severity, problem location, problem cause, possible impact, and recommended fixes.
- Check for bypassing infrastructure services (see `Docs/design/infrastructure-foundation.md` section 14 for rules):
  - Use `ITempFileService` for temporary directories and temporary files, do not use `Path.GetTempPath()`, do not spell `User/Temp` yourself or create a temporary directory next to the business directory.
  - Use `IFileCache` or `IRemoteImageService` for reproducible images and interface data, and add a new partition in `CachePartitions`; do not create a new cache directory, and do not use a static dictionary to save images without an upper limit.
  - HTTP requests use `IHttpClientFactory.CreateClient(HttpClientNames.X)`, not `new HttpClient()`, and do not use the static HttpClient field.
  - Use `IDownloadService` for larger files or downloads that require progress, and add a new category in `DownloadCategories`; do not write the download loop yourself.
  - The web page uses `WebpagePanel` or `WebViewSetup.InitializeAsync` plus `WebViewProfiles`; does not call `CoreWebView2Environment.CreateAsync` directly, does not customize the data directory, and the browser parameters are only written in `WebViewEnvironments`.
  - The new directory that will occupy the disk is registered as `IStorageAreaProvider`; when the old directory is discarded, it is added to the list of `LegacyDataCleaner` in the same version without writing migration code.
