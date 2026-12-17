using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Mask;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.Core.Recognition.ONNX;
using BetterGenshinImpact.Core.Monitor;
using BetterGenshinImpact.Core.Plugins.Hosting;
using BetterGenshinImpact.Core.Plugins.Pluggables;
using BetterGenshinImpact.Core.Plugins.Store;
using BetterGenshinImpact.Core.Script;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.GameTask.SoloTask.Execution;
using BetterGenshinImpact.GameTask.AutoSkip.Audio;
using BetterGenshinImpact.GameTask.Music.Service;
using BetterGenshinImpact.GameTask.QuestVoice;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Diagnostics;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Routing;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.Runtime.Win32;
using BetterGenshinImpact.GameTask.Runtime.WebPage;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Helpers.Extensions;
using BetterGenshinImpact.Helpers.Win32;
using BetterGenshinImpact.Infrastructure.Cache;
using BetterGenshinImpact.Infrastructure.Network;
using BetterGenshinImpact.Infrastructure.Network.Download;
using BetterGenshinImpact.Infrastructure.Storage;
using BetterGenshinImpact.Infrastructure.Temp;
using BetterGenshinImpact.Infrastructure.WebView;
using BetterGenshinImpact.Pulonia.Executors;
using BetterGenshinImpact.Pulonia.Remote;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.Service.AccountRecords;
using BetterGenshinImpact.Service.ChildSession;
using BetterGenshinImpact.Service.ExternalAccess;
using BetterGenshinImpact.Service.ExternalAccess.Logging;
using BetterGenshinImpact.Service.Guide;
using BetterGenshinImpact.Service.Instance;
using BetterGenshinImpact.GameTask.I18n;
using BetterGenshinImpact.Service.I18n;
using BetterGenshinImpact.Service.Interface;
using BetterGenshinImpact.Service.KeyMacro;
using BetterGenshinImpact.Service.Notification;
using BetterGenshinImpact.Service.Notifier;
using BetterGenshinImpact.View;
using BetterGenshinImpact.View.Mask;
using BetterGenshinImpact.View.Pages;
using BetterGenshinImpact.View.Windows;
using BetterGenshinImpact.ViewModel;
using BetterGenshinImpact.ViewModel.Controls;
using BetterGenshinImpact.ViewModel.Pages;
using BetterGenshinImpact.ViewModel.Pages.Plugins;
using BetterGenshinImpact.ViewModel.Pages.View;
using BetterGenshinImpact.ViewModel.SoloTaskSettings;
using BetterGenshinImpact.ViewModel.Windows;
using LazyCache;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Serilog;
using Serilog.Events;
using Serilog.Sinks.RichTextBox.Abstraction;
using Wpf.Ui;
using Wpf.Ui.DependencyInjection;
using Wpf.Ui.Violeta.Appearance;
using Wpf.Ui.Violeta.Controls;

// Wine platform adaptation
using BetterGenshinImpact.Platform.Wine;
using BetterGenshinImpact.Service.Tavern;

namespace BetterGenshinImpact;

public partial class App : Application
{
    /// <summary>The static service entrance is available only when the application host has been built. </summary>
    private static volatile IServiceProvider? _applicationServices;

    /// <summary>The host is created by a WPF application instance, and static access to the App will not execute the startup process. </summary>
    private readonly IHost _host = CreateHost();

    /// <summary>Publish the built app service before WPF initializes the resources. </summary>
    public App()
    {
        _applicationServices = _host.Services;
    }

    // The.NET Generic Host provides dependency injection, configuration, logging, and other services.
    // https://docs.microsoft.com/dotnet/core/extensions/generic-host
    // https://docs.microsoft.com/dotnet/core/extensions/dependency-injection
    // https://docs.microsoft.com/dotnet/core/extensions/configuration
    // https://docs.microsoft.com/dotnet/core/extensions/logging
    /// <summary>Perform integration checks, privilege escalation, instance coordination, and host registration only when creating an application instance. </summary>
    private static IHost CreateHost() => Host.CreateDefaultBuilder()
        .CheckIntegration()
        .UseElevated()
        .UseInstanceIpc()
        .UseDefaultServiceProvider((context, options) =>
        {
#if DEBUG
            options.ValidateOnBuild = true;
            options.ValidateScopes = true;
#endif
        })
        .ConfigureLogging(builder => { builder.ClearProviders(); })
        .ConfigureServices((context, services) =>
            {
                // Initialize configuration in advance
                var configService = new ConfigService();
                services.AddSingleton<IConfigService>(sp => configService);
                var all = configService.Get();
                // The read-only configuration root is the same instance as IConfigService.Get(); if you need to save it, continue to use IConfigService
                services.AddSingleton(all);

                // Network: Take over the default proxy before any request is made, third-party SDKs and self-built HttpClient also follow the "Network and Proxy" settings
                var appWebProxy = new AppWebProxy(all.NetworkConfig, HttpClient.DefaultProxy);
                HttpClient.DefaultProxy = appWebProxy;
                services.AddBgiHttpClients(appWebProxy);

                var logFolder = Path.Combine(AppContext.BaseDirectory, "log");
                Directory.CreateDirectory(logFolder);
                var logFile = Path.Combine(logFolder, "better-genshin-impact.log");
                var instanceContext = InstanceBootstrap.Current.Context;
                // The web version instance brings the instance name, for example, WebView(small number A):S1:P1234:T…
                var instanceTypeLabel = instanceContext.InstanceName is { } instanceName
                    ? $"{instanceContext.InstanceType}({instanceName})"
                    : instanceContext.InstanceType.ToString();
                var instanceIdentity =
                    $"{instanceTypeLabel}:S{instanceContext.WindowsSessionId}:P{instanceContext.ProcessId}:T{instanceContext.StartedAt.ToUnixTimeMilliseconds()}";

                // The external log distributor must be created before Serilog to ensure that startup phase logs can also enter the playback buffer.
                var externalLogHub = new ExternalLogHub();
                services.AddSingleton(externalLogHub);

                var richTextBox = new RichTextBoxImpl();
                services.AddSingleton<IRichTextBox>(richTextBox);

                var loggerConfiguration = new LoggerConfiguration()
                    .WriteTo.Logger(fileLoggerConfiguration => fileLoggerConfiguration
                        // The original diagnosis is archived independently; no additional OCR summary is copied to the file and is only for floating display.
                        .Filter.ByExcluding(QuestVoiceLog.IsSummary)
                        .Enrich.WithProperty("BgiInstance", instanceIdentity)
                        .WriteTo.File(logFile,
                            outputTemplate:
                            "[{Timestamp:HH:mm:ss.fff}] [{Level:u3}] [{BgiInstance}] {SourceContext}{NewLine}{Message}{NewLine}{Exception}{NewLine}",
                            rollingInterval: RollingInterval.Day,
                            shared: true,
                            retainedFileCountLimit: 31,
                            retainedFileTimeLimit: TimeSpan.FromDays(21)))
                    .WriteTo.Console(outputTemplate:
                        "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}")
                    .MinimumLevel.Debug()
                    .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
                    .MinimumLevel.Override("Microsoft.Hosting.Lifetime", LogEventLevel.Warning);
                loggerConfiguration.WriteTo.Sink(
                    new ExternalLogSink(externalLogHub, instanceIdentity),
                    LogEventLevel.Debug);
                // Log mask output: only actually written when "mask is enabled and log box is visible", avoid unnecessary UI overhead when hidden (#3161).
                // The condition is changed to be dynamically judged every time it is written during runtime, so the log can be restored instantly by switching ShowLogBox with shortcut keys after startup (#3357).
                loggerConfiguration.WriteTo.Sink(
                    new ConditionalLogEventSink(
                        new LoggerConfiguration()
                            .Filter.ByIncludingOnly(QuestVoiceLog.IsOverlayVisible)
                            .WriteTo.Sink(new BoundedRichTextBoxSink(richTextBox), LogEventLevel.Information)
                            .CreateLogger(),
                        () => all.MaskWindowConfig is { MaskEnabled: true, ShowLogBox: true }),
                    LogEventLevel.Information);

                Log.Logger = loggerConfiguration.CreateLogger();
                services.AddLogging(c => c.AddSerilog());

                // Configuration and logging are in place, and the native runtime is selected before any inference services or sessions are initialized.
                all.HardwareAccelerationConfig ??= new();
                var inferenceStartupStatus = InferenceRuntimeService.PrepareStartup(all.HardwareAccelerationConfig, InstanceBootstrap.Current.Context.IsRoot);
                // Only the configuration is standardized and the runtime library is bound; the pending verification status is not set until the main window actually starts verification.
                configService.Save();
                services.AddSingleton(inferenceStartupStatus);
                var onnxRuntimeLoader = new OnnxRuntimeLoader(all.HardwareAccelerationConfig, AppContext.BaseDirectory);
                services.AddSingleton(onnxRuntimeLoader);
                services.AddSingleton<IOnnxRuntimeSelection>(onnxRuntimeLoader);
                // The download service is both the download center's task list and the storage area for the download directory, see Section 7 of Docs/design/infrastructure-foundation.md
                services.AddSingleton(sp => new DownloadService(
                    sp.GetRequiredService<IHttpClientFactory>().CreateClient(HttpClientNames.Download),
                    AppPaths.Downloads,
                    sp.GetRequiredService<ILogger<DownloadService>>()));
                services.AddSingleton<IDownloadService>(sp => sp.GetRequiredService<DownloadService>());
                services.AddSingleton<IDownloadMonitor>(sp => sp.GetRequiredService<DownloadService>());
                services.AddSingleton<IStorageAreaProvider>(sp => sp.GetRequiredService<DownloadService>());
                services.AddSingleton<DownloadCenterViewModel>();
                // The runtime installation package is downloaded through the download service; NuGet and NVIDIA metadata go through the Default client (automatically decompresses gzip)
                services.AddSingleton(sp => new OnnxRuntimeInstaller(
                    AppContext.BaseDirectory,
                    sp.GetRequiredService<IDownloadService>(),
                    sp.GetRequiredService<IHttpClientFactory>().CreateClient(HttpClientNames.Default)));
                services.AddSingleton<IOnnxRuntimeInstaller>(sp => sp.GetRequiredService<OnnxRuntimeInstaller>());
                services.AddSingleton<IInferenceDeviceDiscovery, InferenceDeviceDiscovery>();
                services.AddSingleton<IInferenceBenchmarkLeaseProvider>(sp => new InferenceBenchmarkCoordinator(
                    BetterGenshinImpact.GameTask.Common.TaskControl.TaskSemaphore,
                    () => sp.GetRequiredService<TaskTriggerDispatcher>().PauseForInference()));
                services.AddSingleton<InferenceModelDiagnostics>();
                services.AddSingleton<IInferenceModelDiagnostics>(sp => sp.GetRequiredService<InferenceModelDiagnostics>());
                services.AddSingleton<InferenceRuntimeService>();
                services.AddSingleton<HardwareAccelerationViewModelFactory>();
                services.AddSingleton<IInferenceSettingsInteraction, InferenceSettingsInteraction>();

                // The game language can be provided by the plug-in. At this time, the plug-in has not been loaded, and the configuration is not verified or reset here;
                // Unavailable game languages ​​(the plug-in is not enabled, or the historical version is optional ja/ru) fall back when getting the value, and a warning is logged at the end of PluginManager.Initialize()
                services.AddSingleton(GameTextService.Instance);

                var i18nService = I18nService.Instance;
                var uiLanguage = all.OtherConfig.UiCultureInfoName switch
                {
                    "zh-CN" => "zh-Hans",
                    "en-US" => "en",
                    "ja-JP" => "ja",
                    _ => all.OtherConfig.UiCultureInfoName,
                };
                if (uiLanguage != all.OtherConfig.UiCultureInfoName)
                {
                    all.OtherConfig.UiCultureInfoName = uiLanguage;
                    configService.Save();
                }

                i18nService.ChangeLanguage(uiLanguage);
                services.AddSingleton(i18nService);

                services.AddNavigationViewPageProvider();
                services.AddSingleton(InstanceBootstrap.Current);
                // Infrastructure: storage area, old directory cleanup and temporary files, see Docs/design/infrastructure-foundation.md
                services.AddSingleton<PendingCleanupStore>();
                services.AddSingleton<IStorageService, StorageService>();
                services.AddHostedService(sp => new LegacyDataCleaner(
                    instanceContext.IsRoot, sp.GetRequiredService<ILogger<LegacyDataCleaner>>()));
                // The temporary directory is named according to "instance type-process number". Multiple instances share Data/Temp without affecting each other.
                services.AddSingleton(sp => new TempFileService(
                    $"{instanceContext.InstanceType.ToString().ToLowerInvariant()}-{instanceContext.ProcessId}",
                    sp.GetRequiredService<ILogger<TempFileService>>()));
                services.AddSingleton<ITempFileService>(sp => sp.GetRequiredService<TempFileService>());
                services.AddSingleton<IStorageAreaProvider>(sp => sp.GetRequiredService<TempFileService>());
                services.AddHostedService(sp => sp.GetRequiredService<TempFileService>());
                services.AddSingleton<IStorageAreaProvider, ScriptUpdateBackupStorageAreaProvider>();
                services.AddSingleton<IStorageAreaProvider, InferenceCacheStorageAreaProvider>();
                services.AddSingleton<IStorageAreaProvider, AppStorageAreaProvider>();
                // WebView2: The environment entrance is the only place to create an environment, and also registers the Profile of the web page in the software; the cache of Yuanyuanshen instances is registered by the instance storage
                services.AddSingleton(sp => new WebViewEnvironmentProvider(
                    instanceContext.InstanceName, sp.GetRequiredService<ILogger<WebViewEnvironmentProvider>>()));
                services.AddSingleton<IWebViewEnvironmentProvider>(sp => sp.GetRequiredService<WebViewEnvironmentProvider>());
                services.AddSingleton<IStorageAreaProvider>(sp => sp.GetRequiredService<WebViewEnvironmentProvider>());
                services.AddSingleton<IStorageAreaProvider, CloudGameStorageAreaProvider>();
                services.AddTransient<NetworkSettingsViewModel>();
                services.AddTransient<StorageManagementViewModel>();
                services.AddTransient<StorageManagementWindow>();
                services.AddSingleton<Func<StorageManagementWindow>>(sp => () => sp.GetRequiredService<StorageManagementWindow>());
                // Windows, taskbar, Alt+Tab, and tray share the same instance visual identity.
                services.AddSingleton(_ => InstanceVisualIdentity.Create(
                    instanceContext,
                    $"BetterGI · Better Genshin Impact ·{Global.Version}{(RuntimeHelper.IsDebug ? " · Dev" : string.Empty)}"));
                // Independent task: scan the task class with [SoloTaskInfo] in the main assembly at startup
                services.AddSingleton(_ => new SoloTaskRegistry([typeof(App).Assembly]));
                // Pluggable mechanism: Scan the main assembly for pluggable capabilities and built-in implementations, and register each pluggable capability interface as a proxy;
                // The plug-in host discovers and enables plug-ins at startup, see Docs/design/plugin-system.md
                all.PluginConfig ??= new();
                var pluggables = new PluggableRegistry([typeof(App).Assembly], all.PluginConfig);
                services.AddSingleton(pluggables);
                pluggables.RegisterProxies(services);
                services.AddSingleton<PluginManager>();
                services.AddSingleton<IPluginSettingsDialogs, PluginSettingsDialogs>();
                // Plug-in store: pull the store source index and download the installation package, see Docs/design/plugin-store.md
                services.AddSingleton<PluginStoreService>();
                services.AddSingleton<IPluginStoreSourcesDialog, PluginStoreSourcesDialog>();
                services.AddSingleton<SoloTaskExecutionService>();
                services.AddSingleton<InstanceService>();
                services.AddHostedService(sp => sp.GetRequiredService<InstanceService>());
                // External access service: The protocol adaptation layer uniformly reuses the same capability service, and only the Primary instance actually listens on the port.
                services.AddSingleton<ExternalAccessState>();
                services.AddSingleton<ExternalAccessTokenService>();
                services.AddSingleton<IBgiExternalCapabilityService, BgiExternalCapabilityService>();
                services.AddSingleton<ExternalLogWebSocketHandler>();
                services.AddSingleton<ExternalAccessHost>();
                services.AddHostedService(sp => sp.GetRequiredService<ExternalAccessHost>());
                // App Host
                services.AddHostedService<ApplicationHostService>();
                // Page resolver service
                services.AddSingleton<INavigationService, NavigationService>();
                services.AddSingleton<IUpdateService, UpdateService>();
                services.AddSingleton<ISnackbarService, SnackbarService>();

                // Main window with navigation
                services.AddView<INavigationWindow, MainWindow, MainWindowViewModel>();
                services.AddSingleton<NotifyIconViewModel>();
                services.AddSingleton<ChildSessionService>();
                services.AddTransient<ChildSessionWindowViewModel>();
                services.AddTransient<ChildSessionWindow>();
                services.AddTransient<ChildSessionDiagnosticsWindowViewModel>();
                services.AddTransient<ChildSessionDiagnosticsWindow>();

                // Views
                services.AddView<HomePage, HomePageViewModel>();
                services.AddView<ScriptControlPage, ScriptControlViewModel>();
                services.AddView<TriggerSettingsPage, TriggerSettingsPageViewModel>();
                services.AddView<MacroSettingsPage, MacroSettingsPageViewModel>();
                services.AddView<KeyMacroPage, KeyMacroPageViewModel>();
                services.AddView<CommonSettingsPage, CommonSettingsPageViewModel>();
                services.AddView<TaskSettingsPage, TaskSettingsPageViewModel>();
                services.AddView<HotKeyPage, HotKeyPageViewModel>();
                services.AddView<NotificationSettingsPage, NotificationSettingsPageViewModel>();
                services.AddView<KeyMouseRecordPage, KeyMouseRecordPageViewModel>();
                services.AddView<JsListPage, JsListViewModel>();
                services.AddView<MapPathingPage, MapPathingViewModel>();
                services.AddView<OneDragonFlowPage, OneDragonFlowViewModel>();
                services.AddView<PuloniaTaskPlanPage, PuloniaTaskPlanViewModel>();
                services.AddView<PuloniaOneDragonPage, PuloniaOneDragonViewModel>();
                services.AddView<PuloniaTaskHistoryPage, PuloniaTaskHistoryViewModel>();
                // Pulonia account page: The current account, account list and details of this instance replace the original account management window
                services.AddView<PuloniaAccountsPage, PuloniaAccountsPageViewModel>();
                services.AddView<AccountRecordsPage, AccountRecordsPageViewModel>();
                services.AddSingleton<InventoryCatalog>();
                services.AddSingleton<InventoryStore>();
                // Koga House is connected to the Pulonia account directory: when the account UID is modified, the data directory will be renamed, and when the account is deleted, the Koga House records will also be deleted.
                services.AddSingleton<IPuloniaAccountDataHandler, AccountRecordsAccountDataHandler>();
                services.AddSingleton<InventoryIconCache>();
                // The icons need to be rescanned or uploaded to complete, and independent registration requires confirmation of cleaning.
                services.AddSingleton<IStorageAreaProvider>(sp => sp.GetRequiredService<InventoryIconCache>());
                services.AddTransient<AccountRecordsInventoryViewModel>();
                services.AddView<MusicPage, MusicPageViewModel>();
                // Automatic dubbing: The entrance is a real-time trigger page card, which is set in an independent window; set the model as a singleton to retain the draft.
                services.AddSingleton<RoutingCatalogStore>();
                services.AddSingleton<QuestVoiceSettingsViewModel>();
                services.AddSingleton<QuestVoiceCardViewModel>();
                services.AddSingleton(sp => new QuestVoiceSessionFactory(all.QuestVoiceConfig, Core.Config.Global.StartUpPath,
                    sp.GetRequiredService<OcrFactory>(), sp.GetRequiredService<InferenceRuntimeService>()));
                services.AddSingleton<IQuestVoiceSessionFactory>(sp => sp.GetRequiredService<QuestVoiceSessionFactory>());
                services.AddSingleton<QuestVoiceSessionController>();
                services.AddSingleton<QuestVoiceService>();
                services.AddSingleton<PathingConfigViewModel>();
                services.AddSingleton<IBannerImageService, BannerImageService>();
                services.AddTransient<WebImageInputViewModel>();
                // services.AddView<PathingConfigView, PathingConfigViewModel>();
                services.AddView<KeyBindingsSettingsPage, KeyBindingsSettingsPageViewModel>();
                services.AddView<GuideWindowSettingsPage, GuideWindowSettingsPageViewModel>();
                services.AddView<PluginsPage, PluginsPageViewModel>();

                // One-stop ViewModels
                // services.AddSingleton<CraftViewModel>();
                // services.AddSingleton<DailyCommissionViewModel>();
                // services.AddSingleton<DailyRewardViewModel>();
                // services.AddSingleton<DomainViewModel>();
                // services.AddSingleton<ForgingViewModel>();
                // services.AddSingleton<LeyLineBlossomViewModel>();
                // services.AddSingleton<MailViewModel>();
                // services.AddSingleton<SereniteaPotViewModel>();
                // services.AddSingleton<TcgViewModel>();

                // My Services
                services.AddSingleton<DirectInputMonitor>();
                services.AddSingleton<RawInputMonitor>();
                services.AddSingleton<IRelativeMouseInputMonitorFactory, RelativeMouseInputMonitorFactory>();
                services.AddSingleton<OverlayMetricsService>();
                services.AddSingleton<CustomHtmlMaskService>();

                // Mask window: The business side only relies on IMaskWindowDrawingBoard / IMaskWindowHost / IMaskWindowMapState
                services.AddSingleton<MaskWindowDrawingBoard>();
                services.AddSingleton<IMaskWindowDrawingBoard>(sp => sp.GetRequiredService<MaskWindowDrawingBoard>());
                services.AddSingleton<IMaskWindowSnapshotSource<MaskWindowDrawingSnapshot>>(sp => sp.GetRequiredService<MaskWindowDrawingBoard>());
                services.AddSingleton<MaskWindowMapState>();
                services.AddSingleton<IMaskWindowMapState>(sp => sp.GetRequiredService<MaskWindowMapState>());
                services.AddSingleton<IMaskWindowSnapshotSource<MaskWindowMapSnapshot>>(sp => sp.GetRequiredService<MaskWindowMapState>());
                services.AddSingleton<MaskWindowViewModel>();
                services.AddTransient<MaskWindow>();
                services.AddSingleton<Func<MaskWindow>>(sp => () => sp.GetRequiredService<MaskWindow>());
                services.AddSingleton<IMaskWindowHost, MaskWindowHost>();
                // Floating small window: The service only relies on the window interface, and the window is created on demand, see Docs/design/guide-window.md
                services.AddSingleton<GuideLibraryStore>();
                services.AddTransient<GuideWindowViewModel>();
                services.AddTransient<GuideWindow>();
                services.AddSingleton<Func<IGuideWindowView>>(sp => () => sp.GetRequiredService<GuideWindow>());
                services.AddTransient<GuideSubtitleWindowViewModel>();
                services.AddTransient<GuideSubtitleWindow>();
                services.AddSingleton<Func<IGuideSubtitleView>>(sp => () => sp.GetRequiredService<GuideSubtitleWindow>());
                services.AddSingleton<GuideWindowService>();
                services.AddSingleton<IGuideWindowService>(sp => sp.GetRequiredService<GuideWindowService>());
                services.AddHostedService(sp => sp.GetRequiredService<GuideWindowService>());
                services.AddSingleton<DialogueOptionVoiceDiagnosticState>();
                services.AddSingleton<DialogueOptionVoiceDiagnosticService>();
                services.AddHostedService(sp => sp.GetRequiredService<DialogueOptionVoiceDiagnosticService>());
                services.AddSingleton<TaskTriggerDispatcher>();
                services.AddSingleton<GameScreenshotService>();
                services.AddSingleton<TaskStopService>();
                services.AddSingleton<WindowsNotificationSuppressionService>();
                // Game runtime environment: Select Provider by instance type, see Docs/design/game-runtime.md
                services.AddSingleton<Win32RuntimeProvider>();
                services.AddSingleton<IGameRuntimeProvider>(sp => sp.GetRequiredService<Win32RuntimeProvider>());
                services.AddSingleton<WebPageRuntimeProvider>();
                services.AddSingleton<IGameRuntimeProvider>(sp => sp.GetRequiredService<WebPageRuntimeProvider>());
                services.AddTransient<CloudWebHostWindow>();
                services.AddSingleton<Func<CloudWebHostWindow>>(sp => () => sp.GetRequiredService<CloudWebHostWindow>());
                services.AddSingleton<GameRuntimeService>();
                services.AddSingleton<BetterGenshinImpact.Core.Recorder.KeyMouseRecordService>();
                // Key macro: Macro directory storage and hotkey host. The host registers hotkeys when the application is started. See Docs/design/key-macro.md
                services.AddSingleton<KeyMacroStore>();
                services.AddSingleton<KeyMacroHotkeyHost>();
                services.AddHostedService(sp => sp.GetRequiredService<KeyMacroHotkeyHost>());
                // Yuanshen web version instance: instance name storage and launcher (used in the management window of the Primary homepage)
                services.AddSingleton<WebViewInstanceStore>();
                services.AddSingleton<WebViewInstanceLauncher>();
                services.AddTransient<CloudWebInstanceWindowViewModel>();
                services.AddTransient<CloudWebInstanceWindow>();
                services.AddSingleton<Func<CloudWebInstanceWindow>>(sp => () => sp.GetRequiredService<CloudWebInstanceWindow>());
                services.AddSingleton<RecognitionTemplateAssetService>();
                services.AddSingleton<RecognitionTemplateEditorService>();
                services.AddSingleton<NotificationService>();
                services.AddHostedService(sp => sp.GetRequiredService<NotificationService>());
                services.AddSingleton<NotifierManager>();
                services.AddSingleton<IScriptService, ScriptService>();
                // Pulonia: Pure tasks remain free of game dependencies; game capabilities prepare sessions and input ownership on demand through the unified coordinator.
                services.AddSingleton<PuloniaTaskStore>();
                // Pulonia account: Instance keys are mapped by instance context, and the account service is responsible for the account directory and the current account of each instance.
                // No data migration will be done during the development period: the User/Pulonia data in the old format will be directly deleted and rebuilt.
                services.AddSingleton<IPuloniaInstanceKeyProvider>(sp =>
                    PuloniaInstanceKeyProvider.FromContext(sp.GetRequiredService<InstanceBootstrap>().Context));
                services.AddSingleton<IPuloniaAccountService, PuloniaAccountService>();
                // Online mark of this instance online.lock: Open when all instances start and keep until exit, for other instances to check before switching
                services.AddSingleton<PuloniaInstancePresence>();
                services.AddHostedService(sp => sp.GetRequiredService<PuloniaInstancePresence>());
                services.AddSingleton<PuloniaTaskBuilder>();
                services.AddSingleton<PuloniaTaskClipboardService>();
                services.AddSingleton<PuloniaCSharpTaskRegistry>();
                services.AddSingleton<PuloniaGameTaskCoordinator>();
                services.AddSingleton<IPuloniaGenshinAccountSwitcher, PuloniaGenshinAccountSwitcher>();
                services.AddSingleton<IPuloniaTaskExecutor, PuloniaCSharpTaskExecutor>();
                services.AddSingleton<IPuloniaTaskExecutor, PuloniaShellTaskExecutor>();
                services.AddSingleton<IPuloniaTaskExecutor, PuloniaPathingTaskExecutor>();
                services.AddSingleton<IPuloniaTaskExecutor, PuloniaJavaScriptTaskExecutor>();
                services.AddSingleton<IPuloniaTaskExecutor, PuloniaKeyMouseTaskExecutor>();
                services.AddSingleton<IPuloniaTaskExecutor, PuloniaSoloTaskExecutor>();
                services.AddSingleton<PuloniaTaskResourceCatalog>();
                services.AddSingleton(_ => BetterGenshinImpact.Core.Script.Repositories.ScriptRepositoryStore.Shared);
                services.AddSingleton<PuloniaRepositoryManagementService>();
                // Each instance is a coordinator: read and write User/Pulonia/instances/<实例目录名>/state.json of this instance, and consume the queue of this instance.
                // Both the scheduling host and the page depend on the interface, and only this single instance is registered; it is released when the container is closed (IAsyncDisposable).
                services.AddSingleton<IPuloniaTaskService>(sp => new PuloniaTaskService(
                    sp.GetRequiredService<PuloniaTaskStore>(),
                    sp.GetRequiredService<PuloniaTaskBuilder>(),
                    sp.GetServices<IPuloniaTaskExecutor>(),
                    sp.GetRequiredService<PuloniaGameTaskCoordinator>(),
                    sp.GetRequiredService<TaskStopService>(),
                    sp.GetRequiredService<TimeProvider>(),
                    sp.GetService<IPuloniaGenshinAccountSwitcher>(),
                    sp.GetRequiredService<ILogger<PuloniaTaskService>>(),
                    sp.GetRequiredService<IPuloniaAccountService>()));
                // Pulonia one-step delivery (pulonia.run.*): The main instance uses the delivery client to submit, stop and track the execution of delivery to child instances;
                // The sub-instance uses the delivery host to accept the delivery and report the status (subscription is started with the host and not enabled on the main instance).
                // Both obtain multi-instance services on first use to avoid dependencies on their construction
                services.AddSingleton(sp => new PuloniaRunDispatcher(
                    () => sp.GetRequiredService<InstanceService>(),
                    sp.GetRequiredService<TimeProvider>(),
                    sp.GetRequiredService<ILogger<PuloniaRunDispatcher>>()));
                services.AddSingleton(sp => new PuloniaRunDispatchHost(
                    sp.GetRequiredService<IPuloniaTaskService>(),
                    sp.GetRequiredService<IPuloniaInstanceKeyProvider>(),
                    () => sp.GetRequiredService<InstanceService>(),
                    sp.GetRequiredService<ILogger<PuloniaRunDispatchHost>>()));
                services.AddHostedService(sp => sp.GetRequiredService<PuloniaRunDispatchHost>());
                // Execution records are displayed across instances: merge the running of this instance, other instance state.json and shared history, cache according to modification tags; execution record page, new one-stop page and title bar are shared
                services.AddSingleton(sp => new PuloniaRunOverview(
                    sp.GetRequiredService<IPuloniaTaskService>(),
                    sp.GetRequiredService<PuloniaTaskStore>(),
                    sp.GetRequiredService<IPuloniaAccountService>().CurrentInstanceKey));
                services.AddSingleton(TimeProvider.System);
                services.AddSingleton<PuloniaTaskTriggerHost>();
                services.AddHostedService(sp => sp.GetRequiredService<PuloniaTaskTriggerHost>());
                // The Pulonia mission schedule page, new one-stop page, and account page share the same editing session; shared settings, route CD, and run preview windows are provided by the view layer.
                // The route CD overview is only used on the account page. It is created by the account page view model on a per-session basis and is no longer registered separately.
                services.AddSingleton<BetterGenshinImpact.ViewModel.Pages.Pulonia.PuloniaPlanEditingSession>();
                // Instance directory for trigger settings: execution instance options (including Yuanyuanshen instances that are not online), online judgment, and trigger cursors for other instances
                services.AddSingleton(sp => new BetterGenshinImpact.ViewModel.Pages.Pulonia.PuloniaTriggerInstanceCatalog(
                    sp.GetRequiredService<PuloniaTaskStore>(),
                    sp.GetRequiredService<IPuloniaAccountService>(),
                    sp.GetRequiredService<PuloniaRunOverview>(),
                    sp.GetRequiredService<WebViewInstanceStore>()));
                services.AddSingleton<BetterGenshinImpact.ViewModel.Pages.Pulonia.IPuloniaTaskSettingsDialogs,
                    BetterGenshinImpact.View.Windows.Pulonia.PuloniaTaskSettingsDialogs>();
                // Resin sets a public pop-up window; each host page only relies on the view model layer interface for subsequent access.
                services.AddSingleton<BetterGenshinImpact.ViewModel.Resin.IResinSettingsDialogs, ResinSettingsDialogs>();
                // The physical plan subtask setting pop-up window; setting the view model only relies on the interface and does not open the window in an isolated environment.
                services.AddSingleton<BetterGenshinImpact.ViewModel.SoloTaskSettings.IResinPlanSettingsDialogs, ResinPlanSettingsDialogs>();
                services.AddSingleton<IMusicScoreParser, MusicScoreParser>();
                services.AddSingleton<IMusicStateStore, MusicStateStore>();
                services.AddSingleton<IInstrumentProfileService, InstrumentProfileService>();
                services.AddSingleton<IMusicTimelineBuilder, MusicTimelineBuilder>();
                services.AddSingleton<IMusicLibraryService, MusicLibraryService>();
                services.AddSingleton<IMusicCoverService, MusicCoverService>();
                services.AddSingleton<IMusicInstrumentSwitcher, MusicInstrumentSwitcher>();
                services.AddSingleton<IKeyInputTransport, PostMessageKeyInputTransport>();
                services.AddSingleton<IKeyInputTransport, SendInputKeyInputTransport>();
                services.AddSingleton<IMusicPlaybackService, MusicPlaybackService>();
                services.AddSingleton<BgiOnnxFactory>();
                // A session factory bound to the current inference runtime for pluggable implementations (such as various OCR models) to inject in the constructor
                services.AddTransient(sp => sp.GetRequiredService<BgiOnnxFactory>().ForCurrentRuntime());
                services.AddSingleton<OcrFactory>();
                services.AddMemoryCache();
                services.AddSingleton<IAppCache, CachingService>();
                // File caching and remote images, see Section 5 of Docs/design/infrastructure-foundation.md
                services.AddSingleton(sp => new FileCache(AppPaths.FileCache, sp.GetRequiredService<TimeProvider>(),
                    sp.GetRequiredService<ILogger<FileCache>>()));
                services.AddSingleton<IFileCache>(sp => sp.GetRequiredService<FileCache>());
                services.AddSingleton<IStorageAreaProvider>(sp => sp.GetRequiredService<FileCache>());
                services.AddHostedService(sp => new CacheMaintenanceService(
                    sp.GetRequiredService<FileCache>(), all.StorageConfig, instanceContext.IsRoot,
                    sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILogger<CacheMaintenanceService>>()));
                services.AddSingleton<IRemoteImageService, RemoteImageService>();
                services.AddSingleton<IMihoyoMapApiService, MihoyoMapApiService>();
                services.AddSingleton<IKongyingTavernApiService, KongyingTavernApiService>();
                services.AddSingleton<IHoYoLabMapApiService, HoYoLabMapApiService>();
                services.AddSingleton<IMaskMapPointService, MaskMapPointService>();

                services.AddSingleton(TimeProvider.System);
                services.AddSingleton<IServerTimeProvider, ServerTimeProvider>();

                // Configuration
                //services.Configure<AppConfig>(context.Configuration.GetSection(nameof(AppConfig)));

                I18N.Culture = new CultureInfo("zh-Hans"); // #1846
            }
        )
        .Build();

    /// <summary>
    /// The exception and exit phases directly use the Serilog owned by the application and do not request log services from the DI container that may have been released.
    /// </summary>
    private static readonly ExceptionLogWriter _exceptionLog = new(() => Log.ForContext<App>());

    /// <summary> Obtain the initialized application service container and throw an exception when the application is not started. </summary>
    public static IServiceProvider ServiceProvider => _applicationServices
        ?? throw new InvalidOperationException("BetterGI application host has not been initialized yet.");

    /// <summary>Get the logger for the current running environment. Components running independently use an empty logger. </summary>
    public static ILogger<T> GetLogger<T>()
    {
        return _applicationServices?.GetService<ILogger<T>>() ?? NullLogger<T>.Instance;
    }

    /// <summary>
    /// Gets registered service.
    /// </summary>
    /// <typeparam name="T">Type of the service to get.</typeparam>
    /// <returns>Instance of the service or <see langword="null"/>.</returns>
    public static T? GetService<T>() where T : class
    {
        return _applicationServices?.GetService<T>();
    }

    /// <summary>
    /// Gets registered service.
    /// </summary>
    /// <returns>Instance of the service or <see langword="null"/>.</returns>
    /// <returns></returns>
    public static object? GetService(Type type)
    {
        return _applicationServices?.GetService(type);
    }

    /// <summary>
    /// Occurs when the application is loading.
    /// </summary>
    protected override async void OnStartup(StartupEventArgs e)
    {
        Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.Normal;
        // Wine platform adaptation
        WinePlatformAddon.ApplyApplicationConfig();
        base.OnStartup(e);

        try
        {
            // Allocate a console window to support console output
            ConsoleHelper.AllocateConsole("BetterGI Console");
            RegisterEvents();
            if (InstanceBootstrap.Current?.Context.IsRoot == true)
            {
                // Cleanup postponed to this launch (inference cache, web data, etc.) must be performed before the consumer loads
                TryExecutePendingCleanup();
            }

            var inferenceRuntime = _host.Services.GetRequiredService<InferenceRuntimeService>();
            // Only the device configuration is prepared here; model validation and prompting are performed by the main instance's MainWindowViewModel.OnLoaded.
            await inferenceRuntime.InitializeAsync();
            // Plug-ins: Discover and enable plug-ins before the main window is created. OCR warm-up is performed after the main window is loaded, when the model provided by the plug-in is already available
            _host.Services.GetRequiredService<PluginManager>().Initialize();
            // The main window is created when the host starts; first register the implicit template of the independent task setting interface in the UI thread
            SoloTaskSettingsTemplates.Register(Current.Resources, App.GetService<SoloTaskRegistry>()!);
            await _host.StartAsync();
            ServerTimeHelper.Initialize(_host.Services.GetRequiredService<IServerTimeProvider>());
            // Automatic dubbing starts and stops automatically with the screenshot and switch, and a service is created when starting to subscribe to the running environment, task mode and switch.
            _host.Services.GetRequiredService<QuestVoiceService>();
            if (InstanceBootstrap.Current?.Context.IsRoot == true)
            {
                // After the host startup is completed, the instance context has been initialized; the main instance tries its best to clean up the remaining locks, and failure will not affect the startup.
                TryCleanupPuloniaLockFiles();
                await UrlProtocolHelper.RegisterAsync();
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            ConsoleHelper.WriteError($"Application startup failed: {ex.Message}");

            var dialogShown = false;
            try
            {
                // The startup failure occurs before the MainWindow is created, and the log mask may not be available;
                // Treat it as a fatal exception, record the log and try to pop up a window.
                dialogShown = HandleException(ex, isTerminating: true);
            }
            catch (Exception ex2)
            {
                Debug.WriteLine(ex2);
                ConsoleHelper.WriteError($"The application failed to start and failed again when printing the log: {ex2.Message}");
            }

            // When starting an early WPF Dispatcher, it may not be ready, so the HandleException may not pop up.
            // Only when the WPF pop-up window is not displayed, use the WinForms MessageBox that does not rely on WPF.
            // Avoid users seeing two error dialog boxes in a row.
            if (!dialogShown)
            {
                try
                {
                    System.Windows.Forms.MessageBox.Show(
                        $"Application startup failed: {ex.Message}",
                        "BetterGI failed to start",
                        System.Windows.Forms.MessageBoxButtons.OK,
                        System.Windows.Forms.MessageBoxIcon.Error);
                }
                catch
                {
                    // Failure of the pop-up window does not affect exit.
                }
            }

            // Startup failure = no main interface available, exit directly to avoid leaving windowless residual processes.
            Shutdown();
        }

    }

    /// <summary>Try to perform the storage cleanup that was registered last time and postponed to this startup; in case of failure, only the log is recorded and does not affect the startup of BetterGI. </summary>
    private void TryExecutePendingCleanup()
    {
        try
        {
            _host.Services.GetRequiredService<PendingCleanupStore>().ExecutePending();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to perform deferred storage cleanup, skipped and does not affect program startup.");
        }
    }

    /// <summary>Try your best to clean up Pulonia legacy locks; only logs will be recorded in case of failure and will not affect BetterGI startup. </summary>
    private static void TryCleanupPuloniaLockFiles()
    {
        try
        {
            // The main instance clears idle locks, and active locks held by other instances will be retained because they cannot be opened exclusively.
            var removedLockCount = BetterGenshinImpact.Core.Script.Repositories.ScriptRepositoryStore.Shared
                .CleanupStaleLockFiles();
            if (removedLockCount > 0)
                Log.Information("Cleaned {LockFileCount} Pulonia legacy lock files.", removedLockCount);
        }
        catch (Exception ex)
        {
            try
            {
                Debug.WriteLine(ex);
                Log.Warning(ex, "Cleaning up Pulonia legacy lock files failed and has been skipped without affecting program startup.");
            }
            catch
            {
                // The early logging component may also be unavailable upon startup, and lock cleanup failures must remain completely harmless.
            }
        }
    }

    /// <summary>
    /// Occurs when the application is closing.
    /// </summary>
    protected override async void OnExit(ExitEventArgs e)
    {
        base.OnExit(e);

        ConsoleHelper.WriteLine("BetterGI app is closing...");

        // First notify the current operation to exit, and then stop the host service to prevent tasks from continuing to execute after dependencies are released.
        _host.Services.GetService<TaskStopService>()?.StopAll(TaskStopReason.ApplicationShutdown);

        // Draining trigger in transit tick: At the end of this method finally, the ncnn Vulkan global instance will be destroyed during runtime.
        // If there is still ncnn inference running at this time, the destroy_gpu_instance of atexit during the disassembly period will enter the Intel ICD (igvk64)
        // loader-lock path and fail-fast (0xc0000409). TaskTriggerDispatcher is not a hosted service,
        // _host.StopAsync() will not stop its timer. You must explicitly synchronize the stop watch and use the same _locker to wait for the end of the previous frame recognition.
        // It must be completed synchronously before the first await (the continuation of async void will deadlock if it is returned to the stopped Dispatcher).
        var triggerDispatcher = _host.Services.GetService<TaskTriggerDispatcher>();
        try { triggerDispatcher?.StopTimer(); } catch { /* Exit path is not thrown */ }
        try { triggerDispatcher?.PauseForInference().Dispose(); } catch { }

        // BetterGI writes back Windows Auto HDR that was temporarily turned off before launching the game when the game exits
        try
        {
            WindowsAutoHdrRegistryHelper.Restore();
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }

        // Drain dubbing tasks before inference runtime, log and temporary file cleanup; exiting turns off local HTTP.
        try
        {
            await _host.Services.GetRequiredService<QuestVoiceService>().StopAsync(applicationExit: true);
        }
        catch (Exception ex)
        {
            _exceptionLog.Error(ex, "Automatic dubbing exit and ending failed.");
        }

        // Write configuration changes that have not yet been implemented within the anti-shake window
        try
        {
            _host.Services.GetService<IConfigService>()?.Flush();
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }

        // Temporary files are deleted by TempFileService when the host stops

        try
        {
            await _host.Services.GetRequiredService<InferenceRuntimeService>().StopAsync();
            await _host.Services.GetRequiredService<OnnxRuntimeInstaller>().StopAsync();
            await _host.Services.GetRequiredService<InferenceModelDiagnostics>().StopAsync();
            await _host.StopAsync();
        }
        catch (Exception ex)
        {
            _exceptionLog.Error(ex, "An exception occurred while stopping the application host.");
        }
        finally
        {
            try
            {
                _host.Dispose();
            }
            catch (Exception ex)
            {
                // When a service release exception occurs, the container may have expired and GetLogger can no longer be called.
                _exceptionLog.Error(ex, "An exception occurred while releasing the application host.");
            }
            finally
            {
                try
                {
                    Log.CloseAndFlush();
                }
                catch (Exception ex)
                {
                    _exceptionLog.Error(ex, "An exception occurred when closing and refreshing the log.");
                }
                finally
                {
                    // Destroy the ncnn Vulkan global instance during runtime (called before exit as officially required by ncnn).
                    // Only executed when the shim has been loaded; missing exports are regarded as runtime version mismatches and will be skipped after recording debugging logs.
                    try { Core.Recognition.Ncnn.NcnnShim.TryDestroyGpuInstance(); }
                    catch (Exception ex) { Debug.WriteLine(ex); }

                    // Release the console window
                    ConsoleHelper.FreeConsoleWindow();
                }
            }
        }
    }

    /// <summary>
    /// Register event
    /// </summary>
    private void RegisterEvents()
    {
        //Uncaught exception handling event in Task thread
        TaskScheduler.UnobservedTaskException += TaskSchedulerUnobservedTaskException;

        //Exception handling event not caught by UI thread (UI main thread)
        this.DispatcherUnhandledException += AppDispatcherUnhandledException;

        //Exception handling events are not captured by non-UI threads (such as a child thread created by yourself)
        AppDomain.CurrentDomain.UnhandledException += CurrentDomainUnhandledException;

        //Process exit: destroy ncnn Vulkan global instance.
        //OnExit is async void. After the first await, the main thread returns immediately and the CLR shuts down without waiting for the continuation.
        //The closing paragraph may not run in its entirety (the measured g_shutdown is still false); ProcessExit is in the CLR shutdown phase,
        //Executed synchronously before any DLL is unloaded, it is the only reliable exit point.
        AppDomain.CurrentDomain.ProcessExit += OnProcessExitDestroyNcnn;
    }

    /// <summary>
    ///     Exit phase: Destroy the ncnn Vulkan global instance and let the atexit hook registered by ncnn
    ///     <c>DLL_PROCESS_DETACH</c> Exit when <c>created == 0</c> Exit early and no longer enter the driver removal path.
    ///     <para>
    ///         The Vulkan ICD (igvk64.dll) is loaded after ncnn_shim.dll, so in <c>LdrShutdownProcess</c>
    ///         Uninstall first; then ncnn's atexit hook and then adjust vkDestroyInstance will reach the dismantled driver state.
    ///         The driver throws a C++ exception and there is no exception handler available during teardown, and finally __fastfail(7)
    ///         (0xc0000409, manifested as "crashing" and leaving CrashDumps when closing).
    ///     </para>
    ///     <see cref="Core.Recognition.Ncnn.NcnnShim.TryDestroyGpuInstance" /> Idempotent and does not throw exceptions,
    ///     Duplication with the call at the end of OnExit is harmless (created==0 exits early on the ncnn side).
    /// </summary>
    private static void OnProcessExitDestroyNcnn(object? sender, EventArgs e)
    {
        try
        {
            Core.Recognition.Ncnn.NcnnShim.TryDestroyGpuInstance();
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
    }

    private static void TaskSchedulerUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        try
        {
            // Ignore the exception thrown by the pending Task callback after the V8 engine is released
            if (IsV8EngineReleasedException(e.Exception))
            {
                return;
            }

            HandleException(e.Exception);
        }
        catch (Exception ex)
        {
            _exceptionLog.Error(e.Exception, "Raw unhandled task exception.");
            _exceptionLog.Error(ex, "The exception occurred again while handling the task exception.");
        }
        finally
        {
            e.SetObserved();
        }
    }

    private static bool IsV8EngineReleasedException(Exception? ex)
    {
        while (ex != null)
        {
            if (ex.Message?.Contains("V8 object has been released") == true)
            {
                return true;
            }

            ex = ex.InnerException;
        }

        return false;
    }

    //Exception handling events are not captured by non-UI threads (such as a child thread created by yourself)
    private static void CurrentDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        try
        {
            if (e.ExceptionObject is Exception exception)
            {
                // Use the official IsTerminating to determine whether it is fatal: the fatal exception process will be terminated, and the pop-up window needs to be synchronized to ensure that it is visible to the user.
                HandleException(exception, isTerminating: e.IsTerminating);
            }
        }
        catch (Exception ex)
        {
            if (e.ExceptionObject is Exception original)
                _exceptionLog.Error(original, "Raw unhandled thread exception.");
            _exceptionLog.Error(ex, "The exception occurred again while handling the thread exception.");
        }
        finally
        {
            //ignore
        }
    }

    //Exception handling event not caught by UI thread (UI main thread)
    private static void AppDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            HandleException(e.Exception);
        }
        catch (Exception ex)
        {
            _exceptionLog.Error(e.Exception, "Raw unhandled UI exception.");
            _exceptionLog.Error(ex, "The exception occurred again while handling the UI exception.");
        }
        finally
        {
            //After processing, we need to set Handler=true to indicate that this exception has been handled
            e.Handled = true;
        }
    }

    /// <summary>
    /// Handle unhandled exceptions. Returning true means that an attempt has been made to display the pop-up window (or has been processed), false means that the pop-up window has not been displayed (Dispatcher is not available).
    /// </summary>
    private static bool HandleException(Exception e, bool isTerminating = false)
    {
        // The error log is first dropped and pushed to the log mask (LogError ≥ Information will enter the mask LogTextBox).
        // File log: Debug level is also written to disk; mask: only Information and above are visible.
        // Fatal exceptions (IsTerminating) are marked with [FATAL] at the end of the log for easy identification.
        var logMessage = isTerminating ? "UnHandle Exception [FATAL]" : "UnHandle Exception";
        // Preserves the outer stack and all InnerExceptions, preventing exception handling's own lifecycle errors from overwriting the original errors.
        _exceptionLog.Error(e, logMessage);

        // Recoverable exceptions (default): log only, do not pop up the modal window, and avoid blocking the UI thread.
        // Prompt the user through log mask: non-fatal exception has been logged.
        if (!isTerminating)
        {
            const string nonFatalMessage = "A non-fatal exception occurred and the log has been recorded. Please check the log details.";
            _exceptionLog.Warning(nonFatalMessage);
            return false;
        }

        // Terminating exception (such as an unhandled exception in the thread pool causing the process to end): a synchronized pop-up window will be displayed before the process is terminated.
        // Make sure the user can see the report (it doesn't matter if it blocks, the process will terminate anyway).
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null
            || dispatcher.HasShutdownStarted
            || dispatcher.HasShutdownFinished)
        {
            // Dispatcher is unavailable (such as early startup or closed): only logs, no pop-up windows.
            return false;
        }

        // Confirm that Dispatcher is available before recording "pop-up window" to avoid inconsistency with actual behavior.
        const string popupShownMessage = "A fatal exception has occurred, a pop-up window is popping up, and the log has been recorded.";
        _exceptionLog.Warning(popupShownMessage);

        try
        {
            if (dispatcher.CheckAccess())
            {
                ShowExceptionDialog(e);
            }
            else
            {
                // Dual signals: startedSignal indicates that the UI thread starts executing the pop-up window (limited timeout),
                // completedSignal indicates that the pop-up window has been closed (no timeout waiting).
                // ShowExceptionDialog is modal and will not return until the user finishes reading and closes it;
                // If you only return immediately after "Start", the process termination will kill the newly created pop-up window.
                using var startedSignal = new System.Threading.ManualResetEventSlim(false);
                using var completedSignal = new System.Threading.ManualResetEventSlim(false);
                dispatcher.InvokeAsync(new Action(() =>
                {
                    try
                    {
                        startedSignal.Set();
                        ShowExceptionDialog(e);
                    }
                    finally
                    {
                        completedSignal.Set();
                    }
                }));

                // Only set a timeout for "whether the UI starts executing": avoid infinite waiting when the UI thread is blocked/deadlocked.
                if (!startedSignal.Wait(TimeSpan.FromSeconds(3)))
                {
                    _exceptionLog.Warning("The pop-up window scheduling has timed out, the exception has been recorded, and the process is about to exit.");
                    return false;
                }

                // Once the execution is confirmed, wait for the pop-up window to close to ensure that the user can finish reading the fatal exception details.
                completedSignal.Wait();
            }

            return true;
        }
        catch
        {
            // The failure of the pop-up window does not affect the process exit.
            return false;
        }
    }

    private static void ShowExceptionDialog(Exception e)
    {
        try
        {
            ExceptionReport.Show(e);
        }
        catch
        {
            // Fallback.
            System.Windows.Forms.MessageBox.Show(
                $"""Program exception: {e.Source}                  --                  {e.StackTrace}                  --                  {e.Message}"""
            );
        }
    }
}
