using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Mask;
using BetterGenshinImpact.Core.Monitor;
using BetterGenshinImpact.Core.Recognition.ONNX;
using BetterGenshinImpact.Core.Script;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.AutoFishing;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.Runtime.WebPage;
using BetterGenshinImpact.GameTask.Runtime.Win32;
using BetterGenshinImpact.Genshin.Paths;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Helpers.Extensions;
using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.Model;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.Service.ChildSession;
using BetterGenshinImpact.Service.Instance;
using BetterGenshinImpact.Service.Interface;
using BetterGenshinImpact.View;
using BetterGenshinImpact.View.Controls.Webview;
using BetterGenshinImpact.View.Pages.View;
using BetterGenshinImpact.View.Windows;
using BetterGenshinImpact.ViewModel.Pages.View;
using BetterGenshinImpact.ViewModel.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using CommunityToolkit.Mvvm.Messaging.Messages;
using Fischless.GameCapture;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.System;
using Wpf.Ui.Controls;
using Wpf.Ui.Violeta.Controls;

namespace BetterGenshinImpact.ViewModel.Pages;

public partial class HomePageViewModel : ViewModel, IDisposable
{
    private bool _disposed;

    /// <summary>
    /// Whether the home page is currently in the visual tree, used to avoid continuing to copy Banner preview frames after leaving the home page.
    /// </summary>
    private bool _isPageVisible;

    [ObservableProperty] private IEnumerable<EnumItem<CaptureModes>> _modeNames = EnumExtensions.ToEnumItems<CaptureModes>();

    [ObservableProperty] private string? _selectedMode = CaptureModes.BitBlt.ToString();

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsTriggerButtonChecked))]
    [NotifyPropertyChangedFor(nameof(CloudWebStatusText))]
    private bool _taskDispatcherEnabled = false;

    /// <summary>
    /// Obtaining the running environment (finding the window, linking to start the game)
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTriggerButtonChecked))]
    [NotifyPropertyChangedFor(nameof(CloudWebStatusText))]
    private bool _isRuntimeStarting;

    /// <summary>
    /// The start button displays "Stop": running, or starting (click to submit the stop request at this time, and it will no longer be bound after this start)
    /// </summary>
    public bool IsTriggerButtonChecked => TaskDispatcherEnabled || IsRuntimeStarting;

    /// <summary>
    /// Whether it is currently a sub-instance of the Yuanyuanshen web version; this instance replaces the default Banner on the homepage with a real-time page preview.
    /// </summary>
    public bool IsWebViewInstance => InstanceBootstrap.Current.Context.IsWebView;

    /// <summary>
    /// The name of the Yuanyuanshen instance displayed in the Banner.
    /// </summary>
    public string CloudWebInstanceDisplayName =>
        $"Yunyuan Shen · {InstanceBootstrap.Current.Context.InstanceName}";

    /// <summary>
    /// A short display text of Yun Yuanshen's connection status.
    /// </summary>
    public string CloudWebStatusText => TaskDispatcherEnabled
        ? "Connected · 1080P"
        : IsRuntimeStarting
            ? "Login or queue · 1080P"
            : "Waiting for connection · 1080P";

    /// <summary>
    /// The "Yun Yuanshen web version" card is only displayed in the Primary built with Debug and with a debugger attached.
    /// </summary>
    public bool IsCloudWebEntryVisible => RuntimeHelper.IsDebug
                                         && RuntimeHelper.IsDebuggerAttached
                                         && InstanceBootstrap.Current.Context.IsRoot;

    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(StartTriggerCommand))]
    private bool _startButtonEnabled = true;

    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(StopTriggerCommand))]
    private bool _stopButtonEnabled = true;

    public AllConfig Config { get; set; }

    public bool IsChildSessionEntryVisible => InstanceBootstrap.Current.Context.IsRoot;

    private readonly IMaskWindowHost _maskWindowHost;
    private readonly CustomHtmlMaskService _customHtmlMaskService;
    private readonly ILogger<HomePageViewModel> _logger = App.GetLogger<HomePageViewModel>();

    private readonly GameRuntimeService _gameRuntimeService;
    private readonly Win32RuntimeProvider _win32RuntimeProvider;
    private readonly WebPageRuntimeProvider _webPageRuntimeProvider;
    private readonly MouseKeyMonitor _mouseKeyMonitor = new();
    private readonly IBannerImageService _bannerImageService;
    private CancellationTokenSource? _bannerDownloadCancellationTokenSource;

    /// <summary>
    /// Whether the Yuanyuanshen Banner has subscribed to the WPF rendering frame is used to ensure that the start and stop operations are idempotent.
    /// </summary>
    private bool _cloudWebPreviewRenderingSubscribed;

    [ObservableProperty] private InferenceDeviceType[] _inferenceDeviceTypes = InferenceDeviceTypeExtensions.Selectable.ToArray();


    [ObservableProperty] private ImageSource _bannerImageSource;

    /// <summary>
    /// Yunshen Banner preview read from the current WGC running environment.
    /// </summary>
    [ObservableProperty]
    private ImageSource? _cloudWebPreviewImageSource;

    private const string DefaultBannerImagePath = "pack://application:,,,/Resources/Images/banner.jpg";
    private readonly string _customBannerImagePath = Global.Absolute("User/Images/custom_banner.jpg");
    [ObservableProperty]
    private bool _isCustomNetworkBanner = false;
    private readonly ChildSessionService _childSessionService;
    /// <summary>Create Yuanshen management window on demand, and the homepage no longer holds the instance list or polling status. </summary>
    private readonly Func<CloudWebInstanceWindow> _cloudWebInstanceWindowFactory;
    private readonly InferenceRuntimeService _inferenceRuntime;
    private readonly HardwareAccelerationViewModelFactory _hardwareAccelerationFactory;

    public HomePageViewModel(
        IConfigService configService,
        GameRuntimeService gameRuntimeService,
        Win32RuntimeProvider win32RuntimeProvider,
        WebPageRuntimeProvider webPageRuntimeProvider,
        ChildSessionService childSessionService,
        IBannerImageService bannerImageService,
        Func<CloudWebInstanceWindow> cloudWebInstanceWindowFactory,
        IMaskWindowHost maskWindowHost,
        CustomHtmlMaskService customHtmlMaskService,
        InferenceRuntimeService inferenceRuntime,
        HardwareAccelerationViewModelFactory hardwareAccelerationFactory)
    {
        _inferenceRuntime = inferenceRuntime;
        _hardwareAccelerationFactory = hardwareAccelerationFactory;
        _gameRuntimeService = gameRuntimeService;
        _win32RuntimeProvider = win32RuntimeProvider;
        _webPageRuntimeProvider = webPageRuntimeProvider;
        _maskWindowHost = maskWindowHost;
        _customHtmlMaskService = customHtmlMaskService;
        _gameRuntimeService.Started += OnRuntimeStarted;
        _gameRuntimeService.Stopped += OnRuntimeStopped;
        _gameRuntimeService.StartingChanged += OnRuntimeStartingChanged;
        _cloudWebInstanceWindowFactory = cloudWebInstanceWindowFactory;
        _childSessionService = childSessionService;
        _bannerImageService = bannerImageService;
        Config = configService.Get();
        RefreshGenshinStartArgsSummary();
        // The local Genshin Impact installation directory has nothing to do with the web version. The web version instance does not read the registry or write shared configurations.
        if (!InstanceBootstrap.Current.Context.IsWebView)
        {
            ReadGameInstallPath();
        }

        _inferenceRuntime.SettingsChanged += OnInferenceSettingsChanged;
        if (!IsWebViewInstance)
        {
            InitializeBannerImage();
        }


        // WindowsGraphicsCapture only supports Win10 version 18362 and above (Windows 10 version 1903 or later)
        // https://github.com/babalae/better-genshin-impact/issues/394
        if (!OsVersionHelper.IsWindows10_1903_OrGreater)
        {
            // Remove CaptureModes.WindowsGraphicsCapture / WindowsGraphicsCaptureV2 in _modeNames
            // (V2 frame pool uses CreateFreeThreaded, which also requires 1903+)
            _modeNames = _modeNames
                .Where(x => x.EnumName != CaptureModes.WindowsGraphicsCapture.ToString()
                         && x.EnumName != CaptureModes.WindowsGraphicsCaptureV2.ToString())
                .ToList();

            // DirectML was introduced in Windows 10 version 1903 and the corresponding version of the Windows SDK.
            // https://learn.microsoft.com/zh-cn/windows/ai/directml/dml
            _inferenceDeviceTypes = _inferenceDeviceTypes
                .Where(x => x != InferenceDeviceType.DirectML)
                .ToArray();
        }

        WeakReferenceMessenger.Default.Register<PropertyChangedMessage<object>>(this, (sender, msg) =>
        {
            if (msg.PropertyName == "Close")
            {
                OnClosed();
            }
            else if (msg.PropertyName == "SwitchTriggerStatus")
            {
                // Press "Stop" during startup: no more binding after this startup.
                if (IsTriggerButtonChecked)
                {
                    _ = OnStopTrigger();
                }
                else
                {
                    _ = OnStartTriggerAsync();
                }
            }
        });
    }

    private bool _autoRun = true;

    [RelayCommand]
    private void OpenChildSessionWindow()
    {
        _childSessionService.ShowWindow();
    }

    /// <summary>
    /// Open the Yuanyuanshin web host that maintains the original 1920x1080 size for users to log in and operate directly.
    /// </summary>
    [RelayCommand]
    private void OpenCloudWebHost()
    {
        if (IsWebViewInstance)
        {
            _webPageRuntimeProvider.ShowHostForInteraction();
        }
    }

    /// <summary>
    /// Start the Yungenshin Banner preview. Like picture-in-picture, follow WPF rendering frames to avoid lag and frame interval jitter caused by timers.
    /// </summary>
    private void StartCloudWebPreview()
    {
        if (_cloudWebPreviewRenderingSubscribed || !IsWebViewInstance)
        {
            return;
        }

        CompositionTarget.Rendering += OnCloudWebPreviewRendering;
        _cloudWebPreviewRenderingSubscribed = true;
    }

    /// <summary>
    /// Stop Yungenshin Banner preview to avoid continuing to copy the full 1080P frame after leaving the homepage.
    /// </summary>
    private void StopCloudWebPreview()
    {
        if (!_cloudWebPreviewRenderingSubscribed)
        {
            return;
        }

        CompositionTarget.Rendering -= OnCloudWebPreviewRendering;
        _cloudWebPreviewRenderingSubscribed = false;
    }

    /// <summary>
    /// Reuse the CaptureLoop link of picture-in-picture: each WPF rendering frame reads the latest frame cached by WGC and updates the WriteableBitmap in place.
    /// PictureInPictureWindow is not created here, nor is JPEG screenshot taken for WebView2.
    /// </summary>
    private void OnCloudWebPreviewRendering(object? sender, EventArgs e)
    {
        var runtime = _gameRuntimeService.Current;
        var mainWindow = Application.Current?.MainWindow;
        if (_disposed || runtime?.Kind != GameRuntimeKind.WebPage
                      || mainWindow is null
                      || !mainWindow.IsVisible
                      || mainWindow.WindowState == WindowState.Minimized)
        {
            return;
        }

        using var captureFrame = runtime.Capture.Capture();
        var frame = captureFrame?.Frame;
        if (frame == null || frame.Empty())
        {
            return;
        }

        if (CloudWebPreviewImageSource is not WriteableBitmap bitmap
            || bitmap.PixelWidth != frame.Width
            || bitmap.PixelHeight != frame.Height)
        {
            CloudWebPreviewImageSource = frame.ToWriteableBitmap();
        }
        else
        {
            frame.UpdateWriteableBitmap(bitmap);
        }
    }

    [RelayCommand]
    private void OnLoaded()
    {
        _isPageVisible = true;
        if (_gameRuntimeService.Current?.Kind == GameRuntimeKind.WebPage)
        {
            StartCloudWebPreview();
        }

        // OnTest();

        // The instance list and running status are refreshed by the management window, and only the entry is reserved on the homepage.

        // Run once when the component is first loaded.
        if (!_autoRun)
        {
            return;
        }

        _autoRun = false;

        // Automatically start the screenshot maker only for pure "start" parameter
        // startOneDragon, --startGroups, etc. are started on demand by TaskRunner in their respective processes.
        HandleActivation(CommandLineOptions.Instance);
    }

    /// <summary>
    /// Stops Banner's UI frame copying after leaving the homepage; WGC itself remains available for automation tasks.
    /// </summary>
    [RelayCommand]
    private void OnUnloaded()
    {
        _isPageVisible = false;
        StopCloudWebPreview();
    }

    public void HandleActivation(CommandLineOptions commandLineOptions)
    {
        // After the web version instance is started, a background 1080P host is always created and waits for binding (see ApplicationHostService.HandleWebViewActivation).
        if ((commandLineOptions.Action == CommandLineAction.Start || InstanceBootstrap.Current.Context.IsWebView)
            && !IsTriggerButtonChecked)
        {
            _ = OnStartTriggerAsync();
        }

        // TODO: The entrance to the multi-instance independent task selection panel is reserved.
        // Subsequently, the available sub-instances are determined here, and the target instance of the task.* request is determined by the selection panel.
    }

    private void OnClosed()
    {
        CancelBannerDownload();
        _ = OnStopTrigger();
        // Wait for task to end
        _maskWindowHost.Close();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _inferenceRuntime.SettingsChanged -= OnInferenceSettingsChanged;
        StopCloudWebPreview();
        OnClosed();
        _gameRuntimeService.Started -= OnRuntimeStarted;
        _gameRuntimeService.Stopped -= OnRuntimeStopped;
        _gameRuntimeService.StartingChanged -= OnRuntimeStartingChanged;
        WeakReferenceMessenger.Default.UnregisterAll(this);
        _mouseKeyMonitor.Dispose();
        GC.SuppressFinalize(this);
    }

    [RelayCommand]
    private async Task OnCaptureModeDropDownChanged()
    {
        // Restart when started
        if (TaskDispatcherEnabled)
        {
            _logger.LogInformation("► Switch the capture mode to [{Mode}], and the screenshot maker will automatically restart...", Config.CaptureMode);
            await OnStopTrigger();
            await OnStartTriggerAsync();
        }
    }

    // [RelayCommand]
    // private void OnInferenceDeviceTypeDropDownChanged(string value)
    // {
    // }

    [RelayCommand]
    private void OnStartCaptureTest()
    {
        var picker = new PickerWindow(true);

        if (picker.PickCaptureTarget(new WindowInteropHelper(UIDispatcherHelper.MainWindow).Handle, out var hWnd))
        {
            if (hWnd != IntPtr.Zero)
            {
                var captureWindow = new CaptureTestWindow();
                captureWindow.StartCapture(hWnd, Config.CaptureMode.ToCaptureMode());
                captureWindow.Show();
            }
            else
            {
                ThemedMessageBox.Error("The selected form handle is empty");
            }
        }
    }

    [RelayCommand]
    private void OnManualPickWindow()
    {
        var picker = new PickerWindow();
        if (picker.PickCaptureTarget(new WindowInteropHelper(UIDispatcherHelper.MainWindow).Handle, out var hWnd))
        {
            if (hWnd != IntPtr.Zero)
            {
                // Already running at the same time as before the transformation: do nothing
                if (!_gameRuntimeService.IsRunning)
                {
                    _gameRuntimeService.Start(_win32RuntimeProvider.AttachTo(hWnd));
                }
            }
            else
            {
                ThemedMessageBox.Error("The selected form handle is empty!");
            }
        }
    }

    [RelayCommand]
    private async Task OpenDisplayAdvancedGraphicsSettingsAsync()
    {
        // ms-settings:display
        // ms-settings:display-advancedgraphics
        // ms-settings:display-advancedgraphics-default
        await Launcher.LaunchUriAsync(new Uri("ms-settings:display-advancedgraphics"));
    }

    private bool CanStartTrigger() => StartButtonEnabled;

    /// <summary>
    /// Start the screenshot maker. Window finding, associated startup, and HDR processing are all completed by the Provider of the running environment.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanStartTrigger))]
    public async Task OnStartTriggerAsync()
    {
        await _gameRuntimeService.StartAsync();
    }

    private bool CanStopTrigger() => StopButtonEnabled;

    [RelayCommand(CanExecute = nameof(CanStopTrigger))]
    private async Task OnStopTrigger()
    {
        await _gameRuntimeService.StopAsync();
    }

    /// <summary>
    /// Runtime environment binding completed (UI thread): display mask; only Win32 instances subscribe to keyboard and mouse monitoring
    /// </summary>
    private void OnRuntimeStarted(object? sender, EventArgs e)
    {
        var runtime = _gameRuntimeService.Current!;
        var handle = runtime.Window.Handle;
        _maskWindowHost.Attach(handle);
        _customHtmlMaskService.ShowIfEnabled();
        if (_gameRuntimeService.Kind != GameRuntimeKind.WebPage)
        {
            _mouseKeyMonitor.Subscribe(handle);
        }
        else if (_isPageVisible)
        {
            StartCloudWebPreview();
        }
        TaskDispatcherEnabled = true;
        PrintSystemInfo(runtime);
    }

    /// <summary>
    /// After the screenshot is started, the running environment information is output and common identification interference items are checked.
    /// </summary>
    /// <param name="runtime">The newly bound operating environment</param>
    private void PrintSystemInfo(GameRuntime runtime)
    {
        _logger.LogInformation("Better Genshin Impact {Version}", Global.Version);
        var systemInfo = runtime.SystemInfo;
        var width = systemInfo.GameScreenSize.Width;
        var height = systemInfo.GameScreenSize.Height;
        var dpiScale = systemInfo.DpiScale;
        _logger.LogInformation("Mask window has been started, game size{Width}x{Height}, material scaling{Scale}, DPI scaling{Dpi}",
            width, height, systemInfo.AssetScale.ToString("F"), dpiScale);

        if (width * 9 != height * 16)
        {
            _logger.LogError("The current game resolution is not 16:9, and all independent missions and fully automatic mission-related functions such as one-stop, team recognition, map transmission, map tracking, etc. will not work properly!");
        }

        // MSIAfterburner.exe in the upper left corner causes recognition failure
        if (Process.GetProcessesByName("MSIAfterburner").Length > 0)
        {
            _logger.LogWarning("It is detected that MSI Afterburner is running. If the information is located on a specific UI and covers the image recognition elements, it may cause recognition failure. Please close MSI Afterburner or adjust the position of the information and try again!");
        }

        // Read the game registry configuration. The game settings of the web version are saved in the cloud, and the local Genshin Impact settings are in the local registry. The check results will mislead users.
        if (_gameRuntimeService.Kind != GameRuntimeKind.WebPage)
        {
            Genshin.Settings2.GameSettingsChecker.LoadGameSettingsAndCheck();
        }
    }

    /// <summary>
    /// Runtime environment unbinding completed (UI thread): Hide mask, cancel keyboard and mouse monitoring
    /// </summary>
    private void OnRuntimeStopped(object? sender, EventArgs e)
    {
        _maskWindowHost.Detach();

        StopCloudWebPreview();
        CloudWebPreviewImageSource = null;

        TaskDispatcherEnabled = false;
        _mouseKeyMonitor.Unsubscribe();
    }

    private void OnRuntimeStartingChanged(object? sender, EventArgs e)
    {
        IsRuntimeStarting = _gameRuntimeService.IsStarting;
    }

    #region 云原神网页版实例（Primary 首页）

    /// <summary>
    /// Open an independent Yuanshen management window, and instance creation, startup, and deletion are completed in the window.
    /// </summary>
    [RelayCommand]
    private void OpenCloudWebInstanceWindow()
    {
        if (!IsCloudWebEntryVisible)
        {
            return;
        }

        var window = _cloudWebInstanceWindowFactory();
        window.Owner = UIDispatcherHelper.MainWindow;
        window.ShowDialog();
    }

    #endregion

    [RelayCommand]
    public void OnGoToWikiUrl()
    {
        Process.Start(new ProcessStartInfo("https://www.bettergi.com/doc.html") { UseShellExecute = true });
    }

    [RelayCommand]
    private void OnTest()
    {
        // var result = OcrFactory.Paddle.OcrResult(new Mat(@"E:\HuiTask\Better Genshin Impact\Automatic Secret Realm\Automatic Combat\Team Identification\x2.png", ImreadModes.Grayscale));
        // foreach (var region in result.Regions)
        // {
        //     Debug.WriteLine($"{region.Text}");
        // }

        //try
        //{
        //    YoloV8 predictor = new(Global.Absolute("Assets\\Model\\Fish\\bgi_fish.onnx"));
        //    using var memoryStream = new MemoryStream();
        //    new Bitmap(Global.Absolute("test_yolo.png")).Save(memoryStream, ImageFormat.Bmp);
        //    memoryStream.Seek(0, SeekOrigin.Begin);
        //    var result = predictor.Detect(memoryStream);
        //    ThemedMessageBox.Show(JsonSerializer.Serialize(result));
        //}
        //catch (Exception e)
        //{
        //    ThemedMessageBox.Show(e.StackTrace);
        //}

        // Mat tar = new(@"E:\HuiTask\Better Genshin Impact\Automatic Plot\Automatic Invitation\selected.png", ImreadModes.Grayscale);
        //  var mask = OpenCvCommonHelper.CreateMask(tar, new Scalar(0, 0, 0));
        // var src = new Mat(@"E:\HuiTask\Better Genshin Impact\Automatic Plot\Automatic Invitation\Clip_20240309_135839.png", ImreadModes.Grayscale);
        // var src2 = src.Clone();
        // var res = MatchTemplateHelper.MatchOnePicForOnePic(src, mask);
        // // Draw the result onto the original image
        // foreach (var t in res)
        // {
        //     Cv2.Rectangle(src2, t, new Scalar(0, 0, 255));
        // }
        //
        // Cv2.ImWrite(@"E:\HuiTask\Better Genshin Impact\Automatic Plot\Automatic Invitation\x1.png", src2);
    }

    /// <summary>
    /// Summary of startup parameters displayed on the home page
    /// </summary>
    [ObservableProperty]
    private string _genshinStartArgsSummary = string.Empty;

    private void RefreshGenshinStartArgsSummary()
    {
        GenshinStartArgsSummary = GenshinStartArgsViewModel.GetSummary(Config.GenshinStartConfig.GenshinStartArgs);
    }

    [RelayCommand]
    private void OpenGenshinStartArgsWindow()
    {
        var window = new GenshinStartArgsWindow(new GenshinStartArgsViewModel(Config.GenshinStartConfig))
        {
            Owner = Application.Current.MainWindow
        };
        window.ShowDialog();
        RefreshGenshinStartArgsSummary();
    }

    [RelayCommand]
    public void SelectInstallPath()
    {
        var dialog = new OpenFileDialog
        {
            Filter = "原神|YuanShen.exe;GenshinImpact.exe|可执行文件|*.exe|所有文件|*.*"
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var path = dialog.FileName;
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        Config.GenshinStartConfig.InstallPath = path;
    }

    private void ReadGameInstallPath()
    {
        // Check whether the user has configured the Genshin Impact installation directory. If not, try to read it from the registry.
        if (string.IsNullOrEmpty(Config.GenshinStartConfig.InstallPath))
        {
            Task.Run(async () =>
            {
                var p1 = RegistryGameLocator.GetDefaultGameInstallPath();
                if (!string.IsNullOrEmpty(p1))
                {
                    Config.GenshinStartConfig.InstallPath = p1;
                }
                else
                {
                    var p2 = await UnityLogGameLocator.LocateSingleGamePathAsync();
                    if (!string.IsNullOrEmpty(p2))
                    {
                        Config.GenshinStartConfig.InstallPath = p2;
                    }
                }
            });
        }
    }

    [RelayCommand]
    public void OnOpenHardwareAccelerationSettings()
    {
        var viewModel = _hardwareAccelerationFactory.Create();
        var dialogWindow = new FluentWindow
        {
            Title = "Inference engine settings",
            Content = new HardwareAccelerationView(viewModel),
            // There are two engine cards in a row (card size 300 + spacing 12), leaving some extra horizontal space to avoid the card content from appearing crowded.
            Width = 1000,
            Height = 800,
            MinWidth = 760,
            MinHeight = 650,
            Owner = Application.Current.MainWindow,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ExtendsContentIntoTitleBar = true,
            WindowBackdropType = WindowBackdropType.Auto,
        };
        dialogWindow.SourceInitialized += (s, e) => WindowHelper.TryApplySystemBackdrop(dialogWindow);
        var closing = false;
        dialogWindow.Closing += async (_, args) =>
        {
            if (!viewModel.IsBusy) return;
            args.Cancel = true;
            if (closing) return;
            closing = true;
            await viewModel.StopAsync();
            dialogWindow.Close();
        };
        dialogWindow.Closed += (_, _) => viewModel.Dispose();
        var result = dialogWindow.ShowDialog();
    }

    public string InferenceRuntimeStatusText
    {
        get
        {
            var text = _inferenceRuntime.IsReady ? _inferenceRuntime.Current.Description : "Reasoning initializing";
            return _inferenceRuntime.HasPendingRestart
                ? text + "(The settings have been saved and will be verified after restarting)" : text;
        }
    }

    private void OnInferenceSettingsChanged(object? sender, EventArgs e)
        => UIDispatcherHelper.BeginInvoke(() =>
        {
            if (!_disposed) OnPropertyChanged(nameof(InferenceRuntimeStatusText));
        });

    #region 背景图片管理

    private void InitializeBannerImage()
    {
        LoadFallbackBannerImage();
        try
        {
            // Check url file
            var url = _bannerImageService.ReadConfiguredUrl();
            // Determine whether there is content
            if (!string.IsNullOrEmpty(url))
            {
                _ = DownloadAndApplyBannerImageAsync(url, true);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to initialize background image, use existing background image");
        }
    }

    private void LoadFallbackBannerImage()
    {
        IsCustomNetworkBanner = false;
        try
        {
            // Check if custom image exists
            if (File.Exists(_customBannerImagePath))
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.UriSource = new Uri(Path.GetFullPath(_customBannerImagePath));
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.EndInit();
                BannerImageSource = bitmap;
                _logger.LogInformation("Custom background image loaded");
            }
            else
            {
                // Use default image
                BannerImageSource = new BitmapImage(new Uri(DefaultBannerImagePath, UriKind.Absolute));
                _logger.LogInformation("Default background image loaded");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to initialize background image, use default image");
            BannerImageSource = new BitmapImage(new Uri(DefaultBannerImagePath, UriKind.Absolute));
        }
    }

    private async Task DownloadAndApplyBannerImageAsync(string url, bool showErrorToast)
    {
        CancelBannerDownload();
        var cancellationTokenSource = new CancellationTokenSource();
        _bannerDownloadCancellationTokenSource = cancellationTokenSource;

        try
        {
            if (!await _bannerImageService.DownloadAndSaveAsync(url, cancellationTokenSource.Token))
            {
                return;
            }

            cancellationTokenSource.Token.ThrowIfCancellationRequested();
            RefreshBannerImage();
        }
        catch (OperationCanceledException) when (cancellationTokenSource.IsCancellationRequested)
        {
            // No prompts are required when new operations replace old downloads or restore default images.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to download custom background image url, use existing background image");
            if (showErrorToast)
            {
                Toast.Error($"Failed to download custom background image url: {ex.Message}");
            }

            LoadFallbackBannerImage();
        }
        finally
        {
            if (ReferenceEquals(_bannerDownloadCancellationTokenSource, cancellationTokenSource))
            {
                _bannerDownloadCancellationTokenSource = null;
            }

            cancellationTokenSource.Dispose();
        }
    }

    private void RefreshBannerImage()
    {
        IsCustomNetworkBanner = true;
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.UriSource = new Uri(Path.GetFullPath(_bannerImageService.NetworkImagePath));
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
        bitmap.EndInit();
        BannerImageSource = bitmap;
        _logger.LogInformation("Loaded custom background image url");
    }

    private void CancelBannerDownload()
    {
        var cancellationTokenSource = _bannerDownloadCancellationTokenSource;
        _bannerDownloadCancellationTokenSource = null;
        cancellationTokenSource?.Cancel();
        _bannerImageService.InvalidatePendingDownloads();
    }

    [RelayCommand]
    private void ChangeBannerImage()
    {
        try
        {
            var openFileDialog = new OpenFileDialog
            {
                Title = "Select background image",
                Filter = "图片文件|*.jpg;*.jpeg;*.png;*.bmp;*.gif|所有文件|*.*",
                Multiselect = false
            };

            if (openFileDialog.ShowDialog() == true)
            {
                ResetBannerImage();
                
                var selectedFile = openFileDialog.FileName;

                // Make sure the target directory exists
                var directory = Path.GetDirectoryName(_customBannerImagePath);
                if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                // Copy the image to a custom path
                File.Copy(selectedFile, _customBannerImagePath, true);

                // Update UI
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.UriSource = new Uri(Path.GetFullPath(_customBannerImagePath));
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.CreateOptions = BitmapCreateOptions.IgnoreImageCache; 
                bitmap.EndInit();
                BannerImageSource = bitmap;
                Toast.Success("The background image was changed successfully!");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to change background image");
            Toast.Error($"Failed to change background image: {ex.Message}");
        }
    }

    [RelayCommand]
    private void ChangeWebBannerImage()
    {
        try
        {
            CancelBannerDownload();
            // open window
            var vm = App.GetService<WebImageInputViewModel>();
            var webImageInput = new WebImageInput(vm!);
            webImageInput.Owner = Application.Current.MainWindow;
            vm!.SubmitCompleted += RefreshBannerImage;
            try
            {
                webImageInput.ShowDialog();
            }
            finally
            {
                vm.SubmitCompleted -= RefreshBannerImage;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to change background image");
            Toast.Error($"Failed to change background image: {ex.Message}");
        }
    }

    [RelayCommand]
    private async Task RefreshWebBannerImageAsync()
    {
        try
        {
            // Check url file
            var url = _bannerImageService.ReadConfiguredUrl();
            // Determine whether there is content
            if (!string.IsNullOrEmpty(url))
            {
                await DownloadAndApplyBannerImageAsync(url, true);
            }
            else
            {
                CancelBannerDownload();
                LoadFallbackBannerImage();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to refresh background image");
            Toast.Error($"Failed to refresh background image: {ex.Message}");
        }
    }

    [RelayCommand]
    private void ResetBannerImage()
    {
        try
        {
            CancelBannerDownload();
            // Get the full path of a custom image
            var customImageFullPath = Path.GetFullPath(_customBannerImagePath);
            _logger.LogInformation("Try to restore the default background image, customize the image path: {CustomPath}", customImageFullPath);

            // First switch to the default image and release the file lock of the custom image.
            var defaultBitmap = new BitmapImage();
            defaultBitmap.BeginInit();
            defaultBitmap.UriSource = new Uri(DefaultBannerImagePath, UriKind.Absolute);
            defaultBitmap.CacheOption = BitmapCacheOption.OnLoad;
            defaultBitmap.CreateOptions = BitmapCreateOptions.IgnoreImageCache; 
            defaultBitmap.EndInit();
            BannerImageSource = defaultBitmap;
            
            if (File.Exists(customImageFullPath))
            {
                File.Delete(customImageFullPath);
            }
            _bannerImageService.ResetNetworkImage();
            IsCustomNetworkBanner = false;
            Toast.Success("Restored to default background image!");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to restore default background image");
            Toast.Warning("Restored to default background image! But clearing the custom picture failed, please delete the file manually.");
        }
    }

    #endregion
}
