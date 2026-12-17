using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Mask;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.AutoSkip;
using BetterGenshinImpact.GameTask.SkillCd;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Helpers.Ui;
using System.ComponentModel;
using BetterGenshinImpact.Model;
using BetterGenshinImpact.Service.Interface;
using BetterGenshinImpact.View.Controls.Overlay;
using BetterGenshinImpact.GameTask.MapMask;
using BetterGenshinImpact.GameTask.Runtime;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using CommunityToolkit.Mvvm.Messaging.Messages;
using Microsoft.Extensions.Logging;
using PresentMonFps;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.Model.MaskMap;
using BetterGenshinImpact.Service.Model;
using BetterGenshinImpact.Service.Model.OverlayMetric;
using Vanara.PInvoke;
using MaskMapPoint = BetterGenshinImpact.Model.MaskMap.MaskMapPoint;
using MaskMapPointLabel = BetterGenshinImpact.Model.MaskMap.MaskMapPointLabel;
using Rect = System.Windows.Rect;

namespace BetterGenshinImpact.ViewModel
{
    public partial class MaskWindowViewModel : ObservableRecipient
    {
        /// <summary>
        /// Paint layer redraw is capped at approximately 30 fps
        /// </summary>
        private static readonly TimeSpan DrawingRefreshInterval = TimeSpan.FromMilliseconds(33);

        private readonly ILogger<MaskWindowViewModel> _logger;
        private readonly OverlayMetricsService _overlayMetricsService;
        private readonly IMaskMapPointService _maskMapPointService;
        private readonly IMaskWindowSnapshotSource<MaskWindowDrawingSnapshot> _drawingSource;
        private readonly IMaskWindowSnapshotSource<MaskWindowMapSnapshot> _mapSource;
        private readonly UiCoalescer _drawingCoalescer;
        private readonly UiCoalescer _mapCoalescer;
        private readonly UiCoalescer _metricsCoalescer;
        private OverlayMetricsSnapshot? _pendingMetricsSnapshot;
        private string? _pendingFps;

        [ObservableProperty] private Rect _windowRect;

        [ObservableProperty] private ObservableCollection<StatusItem> _statusList = [];

        public AllConfig Config { get; }

        /// <summary>
        /// Snapshot of the drawing layer, merged and refreshed after being written by <see cref="IMaskWindowDrawingBoard"/>
        /// </summary>
        [ObservableProperty] private MaskWindowDrawingSnapshot _drawing = MaskWindowDrawingSnapshot.Empty;

        /// <summary>
        /// Global style for the draw layer, only updated when Recognition* configuration or resolution scaling changes
        /// </summary>
        [ObservableProperty] private MaskWindowDrawingStyle _drawingStyle = MaskWindowDrawingStyle.Default;

        /// <summary>
        /// Large map point viewport (level 2048 map coordinates)
        /// </summary>
        [ObservableProperty] private Rect _bigMapViewport;

        /// <summary>
        /// Minimap point viewport
        /// </summary>
        [ObservableProperty] private Rect _miniMapViewport;

        /// <summary>
        /// The layout editing mode or the large map interface requires interaction, and the mouse penetrates into the game at other times.
        /// </summary>
        public bool IsClickThrough => !(Config.MaskWindowConfig.OverlayLayoutEditEnabled || IsInBigMapUi);

        /// <summary>
        /// When the click penetration is turned off and the layered window is hit tested by pixel, the crosshair pixel will intercept the click, so the crosshair is hidden at this time.
        /// </summary>
        public bool IsCrosshairVisible => Config.MaskWindowConfig.CrosshairEnabled && IsClickThrough;

        /// <summary>
        /// The plot synopsis display area is only displayed in edit mode and can be dragged to adjust the position and size; it is not displayed when the plot synopsis is not turned on.
        /// </summary>
        public bool IsSynopsisLayoutVisible => Config.MaskWindowConfig.OverlayLayoutEditEnabled && Config.AutoSkipConfig.SynopsisEnabled;

        /// <summary>
        /// Minimap point mask: hidden in mask layout editing mode to avoid interference with drag adjustments
        /// </summary>
        public bool IsMiniMapMaskVisible => Config.MapMaskConfig.MiniMapMaskEnabled && !Config.MaskWindowConfig.OverlayLayoutEditEnabled;

        /// <summary>
        /// Large map point mask (point, point selector): displayed when in the large map interface and not in mask layout editing mode
        /// </summary>
        public bool IsBigMapMaskVisible => IsInBigMapUi && !Config.MaskWindowConfig.OverlayLayoutEditEnabled;

        /// <summary>
        /// Point loading tips: hidden in mask layout editing mode
        /// </summary>
        public bool IsMapPointsLoadingVisible => IsMapPointsLoading && !Config.MaskWindowConfig.OverlayLayoutEditEnabled;

        /// <summary>
        /// The skill cooling timer is only displayed in edit mode as an example for dragging and adjusting the position; it is not displayed when the cooling prompt is not turned on.
        /// </summary>
        public bool IsSkillCdLayoutVisible => Config.MaskWindowConfig.OverlayLayoutEditEnabled && Config.SkillCdConfig.Enabled;

        /// <summary>
        /// The enclosing rectangle (mask window unit) of the 4 skill cooling timers in edit mode, that is, the drag area
        /// </summary>
        public Rect SkillCdLayoutRect { get; private set; }

        /// <summary>
        /// The overall allowed movement range of the skill cooldown timer (mask window unit) is limited to the vicinity of the character's avatar.
        /// </summary>
        public Rect SkillCdDragArea { get; private set; }

        /// <summary>
        /// Example timer in edit mode, coordinates relative to <see cref="SkillCdLayoutRect"/> upper left corner
        /// </summary>
        public IReadOnlyList<MaskWindowDrawingBadge> SkillCdPreviewBadges { get; private set; } = [];

        [ObservableProperty] private string _fps = "0";

        [ObservableProperty] private string _overlayMetricsText = string.Empty;

        [ObservableProperty] private IReadOnlyList<OverlayMetricDisplayGroup> _overlayMetricDisplayGroups = [];

        public bool HasOverlayMetricsText => OverlayMetricDisplayGroups.Count > 0;

        public bool IsOverlayMetricsVisible => Config?.MaskWindowConfig.ShowOverlayMetrics == true && HasOverlayMetricsText;
        
        [ObservableProperty] private double _maskWindowWidth;

        [ObservableProperty] private double _maskWindowHeight;

        /// <summary>
        /// Game resolution runtime scaling relative to 1080P.
        /// </summary>
        [ObservableProperty] private double _scaleTo1080PRatio = 1.0;

        /// <summary>
        /// The runtime DPI scaling of the monitor where the mask window is located.
        /// </summary>
        [ObservableProperty] private double _displayDpiScale = 1.0;

        [ObservableProperty] private bool _isInBigMapUi;

        [ObservableProperty] private bool _isMapPointPickerOpen;

        [ObservableProperty] private bool _isMapLabelTreeLoading;

        [ObservableProperty] private bool _isMapLabelItemsLoading;

        [ObservableProperty] private string _mapLabelSearchText = string.Empty;

        [ObservableProperty] private ObservableCollection<MapLabelCategoryVm> _mapLabelCategories = [];

        [ObservableProperty] private ObservableCollection<MapLabelItemVm> _mapLabelItems = [];

        [ObservableProperty] private MapLabelCategoryVm? _selectedMapLabelCategory;

        [ObservableProperty] private ObservableCollection<MapLabelItemVm> _selectedMapLabelItems = [];

        [ObservableProperty] private ObservableCollection<MaskMapPoint> _mapPoints = [];

        [ObservableProperty] private ObservableCollection<MaskMapPointLabel> _mapPointLabels = [];

        [ObservableProperty] private bool _isMapPointsLoading;

        [ObservableProperty] private string _mapPointsLoadingText = "Loading points...";

        public int MapPointTotalCount => MapPoints.Count;

        public int VisibleMapPointCount => MapPoints.Count(x => !x.IsHidden);

        public int HiddenMapPointCount => MapPoints.Count(IsMapPointHidden);

        public bool HasMapPoints => MapPointTotalCount > 0;

        public bool HasHiddenMapPoints => HiddenMapPointCount > 0;

        public string MapPointVisibilitySummary => HasMapPoints
            ? $"{VisibleMapPointCount}/{MapPointTotalCount}"
            : "0/0";

        public double MiniMapOverlayLeftRatio => MapAssets.MimiMapRect1080P.X / 1920d;

        public double MiniMapOverlayTopRatio => MapAssets.MimiMapRect1080P.Y / 1080d;

        public double MiniMapOverlaySizeRatio => MapAssets.MimiMapRect1080P.Width / 1080d;

        public sealed record MapPointApiProviderOption(MapPointApiProvider Provider, string DisplayName);

        public sealed record MapLanguageOption(string Code, string DisplayName);

        public IReadOnlyList<MapPointApiProviderOption> MapPointApiProviderOptions { get; } =
        [
            new(MapPointApiProvider.MihoyoMap, "Miyoushe big map"),
            new(MapPointApiProvider.KongyingTavern, "empty tavern"),
            new(MapPointApiProvider.HoYoLab, "HoYoLab")
        ];

        public IReadOnlyList<MapLanguageOption> HoYoLabLanguageOptions { get; } =
        [
            new(MapMaskConfig.HoYoLabLanguageEnUs, "English (en-us)"),
            new(MapMaskConfig.HoYoLabLanguagePtPt, "Português (pt-pt)"),
            new(MapMaskConfig.HoYoLabLanguageEsEs, "Español (es-es)")
        ];

        [ObservableProperty] private MapPointApiProviderOption? _selectedMapPointApiProviderOption;

        [ObservableProperty] private MapLanguageOption? _selectedHoYoLabLanguageOption;

        public bool IsHoYoLabProviderSelected => SelectedMapPointApiProviderOption?.Provider == MapPointApiProvider.HoYoLab;

        public MaskMapPointInfoPopupViewModel PointInfoPopup { get; } = new();

        private bool _isMapLabelTreeLoaded;
        private int _mapLabelTreeLoadVersion;
        private CancellationTokenSource? _mapLabelItemsCts;
        private CancellationTokenSource? _mapPointListCts;
        private int _mapLabelItemsLoadVersion;
        private int _mapPointsLoadVersion;
        private readonly HashSet<string> _hiddenMapPointIds = new(StringComparer.Ordinal);
        private readonly SemaphoreSlim _iconLoadSemaphore = new(10, 10);
        private bool _isRestoringMapMaskState;
        private bool _metricsSubscribed;

        /// <summary>
        /// Whether the user has turned on game frame rate sampling (check it to keep it turned on, and the process will start and stop when the screenshot is taken)
        /// </summary>
        private bool _fpsStarted;

        /// <summary>
        /// Cancellation source for the current FPS sampling session; canceled when Snatcher is stopped or rebound. Read and write only on the UI thread
        /// </summary>
        private CancellationTokenSource? _fpsCts;

        /// <summary>
        /// The task for the current FPS sampling session. Wait for it to end before restarting to avoid conflicting ETW sessions with the same name
        /// </summary>
        private Task _fpsTask = Task.CompletedTask;

        /// <summary>
        /// Game running environment services. Take <see cref="GameRuntimeService.Current"/> when reading the current game window, no caching
        /// </summary>
        private readonly GameRuntimeService _runtimeService;

        /// <summary>
        /// Mask drawing layer, clear the old recognition results when the mask configuration changes
        /// </summary>
        private readonly IMaskWindowDrawingBoard _drawingBoard;

        public MaskWindowViewModel(
            IConfigService configService,
            OverlayMetricsService overlayMetricsService,
            IMaskMapPointService maskMapPointService,
            IMaskWindowSnapshotSource<MaskWindowDrawingSnapshot> drawingSource,
            IMaskWindowSnapshotSource<MaskWindowMapSnapshot> mapSource,
            ILogger<MaskWindowViewModel> logger,
            GameRuntimeService runtimeService,
            IMaskWindowDrawingBoard drawingBoard)
        {
            Config = configService.Get();
            _overlayMetricsService = overlayMetricsService;
            _maskMapPointService = maskMapPointService;
            _drawingSource = drawingSource;
            _mapSource = mapSource;
            _logger = logger;
            _runtimeService = runtimeService;
            _drawingBoard = drawingBoard;
            // Mask scaling, DPI and FPS process numbers follow binding changes (Started / Stopped are triggered on the UI thread)
            _runtimeService.Started += OnRuntimeStarted;
            _runtimeService.Stopped += OnRuntimeStopped;

            _drawingCoalescer = new UiCoalescer(() => Drawing = _drawingSource.Current, DrawingRefreshInterval);
            _mapCoalescer = new UiCoalescer(ApplyMapSnapshot);
            _metricsCoalescer = new UiCoalescer(ApplyPendingMetrics, priority: DispatcherPriority.Background);
            _drawingSource.Changed += _drawingCoalescer.Request;
            _mapSource.Changed += _mapCoalescer.Request;
            Config.MaskWindowConfig.PropertyChanged += OnMaskWindowConfigPropertyChanged;
            Config.AutoSkipConfig.PropertyChanged += OnAutoSkipConfigPropertyChanged;
            Config.SkillCdConfig.PropertyChanged += OnSkillCdConfigPropertyChanged;
            Config.MapMaskConfig.PropertyChanged += OnMapMaskConfigPropertyChanged;
            DrawingStyle = CreateDrawingStyle();

            PointInfoPopup.ToggleHiddenRequested += (_, point) => ToggleMapPointHidden(point);

            WeakReferenceMessenger.Default.Register<PropertyChangedMessage<object>>(this, (sender, msg) =>
            {
                if (msg.PropertyName == "RefreshSettings")
                {
                    UIDispatcherHelper.Invoke(RefreshSettings);
                }
            });

            // There may have been writes before the VM was created, so synchronize it first.
            _drawingCoalescer.Request();
            _mapCoalescer.Request();
        }

        private void ApplyMapSnapshot()
        {
            var snapshot = _mapSource.Current;
            IsInBigMapUi = snapshot.IsInBigMap;
            BigMapViewport = snapshot.BigMapViewport;
            MiniMapViewport = snapshot.MiniMapViewport;
        }

        private void OnMaskWindowConfigPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            // Clear the old recognition results when any attribute of the mask configuration changes (the original logic is in AllConfig.OnConfigChanged, see task-context-removal.md Section 6.2)
            _drawingBoard.ClearAll();

            switch (e.PropertyName)
            {
                case nameof(MaskWindowConfig.OverlayLayoutEditEnabled):
                    OnPropertyChanged(nameof(IsClickThrough));
                    OnPropertyChanged(nameof(IsCrosshairVisible));
                    OnPropertyChanged(nameof(IsSynopsisLayoutVisible));
                    OnPropertyChanged(nameof(IsSkillCdLayoutVisible));
                    OnLayoutEditModeChangedForMap();
                    break;
                case nameof(MaskWindowConfig.CrosshairEnabled):
                    OnPropertyChanged(nameof(IsCrosshairVisible));
                    break;
                case nameof(MaskWindowConfig.RecognitionUseDrawableStyle):
                case nameof(MaskWindowConfig.RecognitionRectStrokeColor):
                case nameof(MaskWindowConfig.RecognitionRectStrokeThickness):
                case nameof(MaskWindowConfig.RecognitionLineStrokeColor):
                case nameof(MaskWindowConfig.RecognitionLineStrokeThickness):
                case nameof(MaskWindowConfig.RecognitionTextColor):
                case nameof(MaskWindowConfig.RecognitionTextFontSize):
                    DrawingStyle = CreateDrawingStyle();
                    break;
            }
        }

        /// <summary>
        /// Refresh the visibility of the display area in edit mode when the synopsis switch changes
        /// </summary>
        private void OnAutoSkipConfigPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(AutoSkipConfig.SynopsisEnabled))
            {
                OnPropertyChanged(nameof(IsSynopsisLayoutVisible));
            }
        }

        /// <summary>
        /// Refresh the visibility of the map mask when entering or exiting mask layout editing mode; close the point selector and point details pop-up window when entering
        /// </summary>
        private void OnLayoutEditModeChangedForMap()
        {
            OnPropertyChanged(nameof(IsMiniMapMaskVisible));
            OnPropertyChanged(nameof(IsBigMapMaskVisible));
            OnPropertyChanged(nameof(IsMapPointsLoadingVisible));

            if (Config.MaskWindowConfig.OverlayLayoutEditEnabled)
            {
                IsMapPointPickerOpen = false;
                PointInfoPopup.Close();
            }
        }

        /// <summary>
        /// Refresh visibility when minimap point mask switch changes
        /// </summary>
        private void OnMapMaskConfigPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(MapMaskConfig.MiniMapMaskEnabled))
            {
                OnPropertyChanged(nameof(IsMiniMapMaskVisible));
            }
        }

        partial void OnIsMapPointsLoadingChanged(bool value)
        {
            OnPropertyChanged(nameof(IsMapPointsLoadingVisible));
        }

        /// <summary>
        /// Example of refreshing the timer in edit mode when the switch, position, or size of the skill cooldown prompt changes.
        /// </summary>
        private void OnSkillCdConfigPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(SkillCdConfig.Enabled):
                    OnPropertyChanged(nameof(IsSkillCdLayoutVisible));
                    break;
                case nameof(SkillCdConfig.OffsetX):
                case nameof(SkillCdConfig.OffsetY):
                case nameof(SkillCdConfig.Scale):
                    UpdateSkillCdLayout();
                    break;
            }
        }

        /// <summary>
        /// Recalculate timer position, movable range and sample in edit mode based on current mask size and skill cooldown configuration.
        /// Notify binding refresh every time: even if the result remains unchanged after dragging and dropping, the position temporarily set during dragging must be corrected back to the corresponding position of the configuration
        /// </summary>
        private void UpdateSkillCdLayout()
        {
            var area = new Size(Math.Max(0, MaskWindowWidth), Math.Max(0, MaskWindowHeight));
            var config = Config.SkillCdConfig;
            var group = SkillCdOverlayLayout.GetGroupBounds(area, config.OffsetX, config.OffsetY, config.Scale);

            SkillCdLayoutRect = group;
            SkillCdDragArea = SkillCdOverlayLayout.GetDragArea(area, config.Scale);
            // The example logo is converted to the coordinates relative to the upper left corner of the enclosing rectangle and moves with the drag area
            SkillCdPreviewBadges = SkillCdOverlayRenderer.CreatePreviewBadges(area, config)
                .Select(b => b with { Bounds = new Rect(b.Bounds.X - group.X, b.Bounds.Y - group.Y, b.Bounds.Width, b.Bounds.Height) })
                .ToArray();

            OnPropertyChanged(nameof(SkillCdLayoutRect));
            OnPropertyChanged(nameof(SkillCdDragArea));
            OnPropertyChanged(nameof(SkillCdPreviewBadges));
        }

        private MaskWindowDrawingStyle CreateDrawingStyle()
        {
            var config = Config.MaskWindowConfig;
            return new MaskWindowDrawingStyle(
                config.RecognitionUseDrawableStyle,
                new MaskWindowDrawingStroke(
                    OverlayStyleHelper.ParseColorOrDefault(config.RecognitionRectStrokeColor, Colors.Red),
                    Math.Max(0, config.RecognitionRectStrokeThickness)),
                new MaskWindowDrawingStroke(
                    OverlayStyleHelper.ParseColorOrDefault(config.RecognitionLineStrokeColor, Colors.Red),
                    Math.Max(0, config.RecognitionLineStrokeThickness)),
                OverlayStyleHelper.ParseColorOrDefault(config.RecognitionTextColor, Colors.Black),
                Math.Max(1, config.RecognitionTextFontSize) * ScaleTo1080PRatio);
        }

        partial void OnScaleTo1080PRatioChanged(double value)
        {
            DrawingStyle = CreateDrawingStyle();
        }

        /// <summary>
        /// Close the point information pop-up window and point selector when the mask is hidden, minimized or the map viewport changes.
        /// </summary>
        [RelayCommand]
        private void CloseTransientPopups()
        {
            PointInfoPopup.CloseCommand.Execute(null);
            IsMapPointPickerOpen = false;
        }

        private void InitializeStatusList()
        {
            // VM is a singleton. Loaded will be triggered again after the window is rebuilt to avoid repeated additions.
            if (StatusList.Count == 0)
            {
                StatusList.Add(new StatusItem("\uf256 Pick up", Config.AutoPickConfig));
                StatusList.Add(new StatusItem("\uf075 Plot", Config.AutoSkipConfig));
                StatusList.Add(new StatusItem("\ue5c8 Invitation", Config.AutoSkipConfig, "AutoHangoutEventEnabled"));
                StatusList.Add(new StatusItem("\uf578 Fishing", Config.AutoFishingConfig));
                StatusList.Add(new StatusItem("\uf3c5 Teleport", Config.QuickTeleportConfig));
            }
        }

        [RelayCommand]
        private void OnLoaded()
        {
            RefreshSettings();
            InitializeStatusList();
            InitMetrics();
        }

        [RelayCommand]
        private async Task ToggleMapPointPickerAsync()
        {
            if (!IsInBigMapUi)
            {
                IsMapPointPickerOpen = false;
                return;
            }

            IsMapPointPickerOpen = !IsMapPointPickerOpen;
            if (IsMapPointPickerOpen)
            {
                await EnsureLabelTreeLoadedAsync();
            }
        }

        [RelayCommand(AllowConcurrentExecutions = true)]
        private async Task SelectMapLabelCategory(MapLabelCategoryVm? category)
        {
            SelectedMapLabelCategory = category;
            await StartPopulateRightListAsync(category, MapLabelSearchText);
        }

        [RelayCommand]
        private async Task SelectMapLabelItem(MapLabelItemVm? item)
        {
            if (item == null)
            {
                return;
            }

            var existing = SelectedMapLabelItems.FirstOrDefault(x => x.Id == item.Id);
            if (existing != null)
            {
                SelectedMapLabelItems.Remove(existing);
            }
            else
            {
                SelectedMapLabelItems.Add(item);
                await EnsureIconLoadedAsync(item, CancellationToken.None);
            }

            SaveSelectedMapLabelItemsToStorage();
            StartRefreshSelectedMapPoints();
        }

        [RelayCommand]
        private void ResetSelectedMapLabelSelection()
        {
            if (SelectedMapLabelItems.Count == 0)
            {
                return;
            }

            SelectedMapLabelItems.Clear();
            SaveSelectedMapLabelItemsToStorage();
            StartRefreshSelectedMapPoints();
        }

        private void RefreshSettings()
        {
            Config.MaskWindowConfig.EnsureOverlayMetricItems();
            RecalculateScaleTo1080PRatio();
            RefreshDisplayDpiScale();
            OnPropertyChanged(nameof(Config));
            OnPropertyChanged(nameof(IsOverlayMetricsVisible));
            DrawingStyle = CreateDrawingStyle();

            SyncSelectedMapPointApiProviderFromConfig();
            SyncSelectedHoYoLabLanguageFromConfig();
            LoadHiddenMapPointKeysFromStorage();
            InitMetrics();
        }

        /// <summary>
        /// Called when the monitor DPI changes, refreshing the runtime scaling of the mask UI.
        /// </summary>
        [RelayCommand]
        private void OnDpiChanged(double dpiScale)
        {
            DisplayDpiScale = double.IsFinite(dpiScale) && dpiScale > 0 ? dpiScale : 1.0;
        }

        private void RefreshDisplayDpiScale()
        {
            try
            {
                OnDpiChanged(DpiHelper.GetScaleY(_runtimeService.Current?.Window.Handle ?? 0));
            }
            catch
            {
                OnDpiChanged(1.0);
            }
        }

        /// <summary>
        /// Get the game window resolution in real time and calculate the scaling ratio relative to 1080P.
        /// When the game window handle is temporarily invalid, the last valid value is retained to prevent the mask text from shrinking to a minimum.
        /// </summary>
        private void RecalculateScaleTo1080PRatio()
        {
            // When the screenshot is not started, the handle is 0, the client area cannot be obtained, and the last value is retained.
            var gameScreenRect = SystemControl.GetGameScreenRect(_runtimeService.Current?.Window.Handle ?? 0);
            if (gameScreenRect.Width > 0 && gameScreenRect.Height > 0)
            {
                // Take the smaller value of the aspect ratio, consistent with SystemInfo.ScaleTo1080PRatio / GameCaptureRegion.DeriveTo1080P
                ScaleTo1080PRatio = Math.Min(gameScreenRect.Width / 1920d, gameScreenRect.Height / 1080d);
            }
        }

        private void SyncSelectedMapPointApiProviderFromConfig()
        {
            var provider = Config.MapMaskConfig.MapPointApiProvider;
            SelectedMapPointApiProviderOption = MapPointApiProviderOptions.FirstOrDefault(x => x.Provider == provider)
                                                ?? MapPointApiProviderOptions.FirstOrDefault();
        }

        partial void OnSelectedMapPointApiProviderOptionChanged(MapPointApiProviderOption? value)
        {
            OnPropertyChanged(nameof(IsHoYoLabProviderSelected));
            if (value == null)
            {
                return;
            }

            _ = SwitchMapPointApiProviderAsync(value.Provider);
        }

        partial void OnSelectedHoYoLabLanguageOptionChanged(MapLanguageOption? value)
        {
            if (value == null)
            {
                return;
            }

            _ = SwitchHoYoLabLanguageAsync(value.Code);
        }

        private void SyncSelectedHoYoLabLanguageFromConfig()
        {
            var lang = HoYoLabMapApiService.NormalizeLanguage(Config.MapMaskConfig.HoYoLabLanguage);
            SelectedHoYoLabLanguageOption = HoYoLabLanguageOptions.FirstOrDefault(x => x.Code == lang)
                                         ?? HoYoLabLanguageOptions.FirstOrDefault();
        }

        private async Task SwitchHoYoLabLanguageAsync(string language)
        {
            try
            {
                var normalized = HoYoLabMapApiService.NormalizeLanguage(language);
                var mapMaskConfig = Config.MapMaskConfig;
                if (mapMaskConfig.HoYoLabLanguage == normalized)
                {
                    return;
                }

                mapMaskConfig.HoYoLabLanguage = normalized;
                if (Config != null)
                {
                    Config.MapMaskConfig.HoYoLabLanguage = normalized;
                }

                if (mapMaskConfig.MapPointApiProvider == MapPointApiProvider.HoYoLab)
                {
                    await ResetAndReloadMapPointPickerAsync();
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Exception occurred when switching HoYoLab language");
            }
        }

        private async Task SwitchMapPointApiProviderAsync(MapPointApiProvider provider)
        {
            try
            {
                var mapMaskConfig = Config.MapMaskConfig;
                if (mapMaskConfig.MapPointApiProvider == provider)
                {
                    return;
                }

                mapMaskConfig.MapPointApiProvider = provider;
                if (Config != null)
                {
                    Config.MapMaskConfig.MapPointApiProvider = provider;
                }

                await ResetAndReloadMapPointPickerAsync();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "An exception occurred when switching map point sources");
            }
        }

        private async Task ResetAndReloadMapPointPickerAsync()
        {
            _mapLabelItemsCts?.Cancel();
            _mapPointListCts?.Cancel();
            PointInfoPopup.Close();

            Interlocked.Increment(ref _mapLabelTreeLoadVersion);
            _isMapLabelTreeLoaded = false;
            MapLabelSearchText = string.Empty;

            await Application.Current.Dispatcher.InvokeAsync(() =>
            {
                SelectedMapLabelItems.Clear();
                SelectedMapLabelCategory = null;
                MapLabelCategories = [];
                MapLabelItems = [];
                MapPointLabels = [];
                ReplaceMapPoints(Array.Empty<MaskMapPoint>());
            }, DispatcherPriority.Background);

            if (IsMapPointPickerOpen)
            {
                await EnsureLabelTreeLoadedAsync();
            }
        }

        private void InitMetrics()
        {
            if (!_metricsSubscribed)
            {
                _overlayMetricsService.MetricsUpdated += OverlayMetricsServiceOnMetricsUpdated;
                _metricsSubscribed = true;
                OverlayMetricDisplayGroups = _overlayMetricsService.CurrentSnapshot.Groups;
                OverlayMetricsText = _overlayMetricsService.CurrentSnapshot.CombinedText;
            }

            if (Config?.MaskWindowConfig.ShowOverlayMetrics == true
                && Config.MaskWindowConfig.IsOverlayMetricEnabled(OverlayMetricItem.GameFps) == true
                && !_fpsStarted)
            {
                // FPS is continuously sampled by the PresentMon long task, which is only started when the user selects the game frame rate to avoid meaningless background sampling.
                // Then switch the sampled game process with the start/stop of the screenshotter
                _fpsStarted = true;
                RestartFpsSampling();
            }

            _overlayMetricsService.Refresh();
        }

        /// <summary>
        /// After the screenshot is started: Press the newly bound game window to refresh the zoom and DPI, and switch the process of FPS sampling.
        /// The mask window may have been loaded before the binding is completed. Please make up for it here.
        /// </summary>
        private void OnRuntimeStarted(object? sender, EventArgs e)
        {
            RecalculateScaleTo1080PRatio();
            RefreshDisplayDpiScale();
            RestartFpsSampling();
        }

        /// <summary>
        /// After Snatcher stops: End FPS sampling. Unbinding means there is no game and the old process will no longer be used.
        /// </summary>
        private void OnRuntimeStopped(object? sender, EventArgs e)
        {
            StopFpsSampling();
        }

        /// <summary>
        /// Restart FPS sampling according to the game process of the current running environment. Only old sessions are stopped when the user does not enable the game frame rate or the screenshot maker is not started.
        /// Only called on the UI thread
        /// </summary>
        private void RestartFpsSampling()
        {
            StopFpsSampling();
            var pid = _runtimeService.Current?.Window.ProcessId ?? 0;
            if (!_fpsStarted || pid <= 0)
            {
                return;
            }

            var cts = new CancellationTokenSource();
            _fpsCts = cts;
            var token = cts.Token;
            var previous = _fpsTask;
            _fpsTask = Task.Run(async () =>
            {
                try
                {
                    // PresentMon's ETW session name is fixed and will be restarted after the previous session has completely exited.
                    await previous;
                    if (token.IsCancellationRequested)
                    {
                        return;
                    }

                    await FpsInspector.StartForeverAsync(new FpsRequest((uint)pid), result =>
                    {
                        // PresentMon callback is in the background thread, only records the latest value, and updates it in the UI thread after merging.
                        Volatile.Write(ref _pendingFps, $"{result.Fps:0}");
                        _metricsCoalescer.Request();
                        _overlayMetricsService.UpdateGameFps(result.Fps);
                    }, token);
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Game frame rate sampling ends");
                }
            });
        }

        /// <summary>
        /// Stops the current FPS sampling session. The session task only reads the cancellation token, and the cancellation source is released directly here
        /// </summary>
        private void StopFpsSampling()
        {
            var cts = _fpsCts;
            _fpsCts = null;
            if (cts == null)
            {
                return;
            }

            cts.Cancel();
            cts.Dispose();
        }

        private void OverlayMetricsServiceOnMetricsUpdated(object? sender, OverlayMetricsSnapshot snapshot)
        {
            // OverlayMetricsService may publish events on the timer thread: only the latest snapshot is recorded, and the publisher is not blocked.
            Volatile.Write(ref _pendingMetricsSnapshot, snapshot);
            _metricsCoalescer.Request();
        }

        private void ApplyPendingMetrics()
        {
            var snapshot = Interlocked.Exchange(ref _pendingMetricsSnapshot, null);
            if (snapshot != null)
            {
                OverlayMetricDisplayGroups = snapshot.Groups;
                OverlayMetricsText = snapshot.CombinedText;
            }

            var fps = Interlocked.Exchange(ref _pendingFps, null);
            if (fps != null)
            {
                Fps = fps;
            }
        }

        [RelayCommand]
        private void OnOverlayLayoutCommitted(OverlayLayoutCommittedEventArgs args)
        {
            if (Config == null)
            {
                return;
            }

            if (args.Width <= 0 || args.Height <= 0)
            {
                return;
            }

            if (MaskWindowWidth <= 0 || MaskWindowHeight <= 0)
            {
                return;
            }

            var leftRatio = ToRatio(args.Left, MaskWindowWidth);
            var topRatio = ToRatio(args.Top, MaskWindowHeight);
            var widthRatio = ToRatio(args.Width, MaskWindowWidth);
            var heightRatio = ToRatio(args.Height, MaskWindowHeight);

            switch (args.LayoutKey)
            {
                case "LogTextBox":
                    Config.MaskWindowConfig.LogTextBoxLeftRatio = leftRatio;
                    Config.MaskWindowConfig.LogTextBoxTopRatio = topRatio;
                    Config.MaskWindowConfig.LogTextBoxWidthRatio = widthRatio;
                    Config.MaskWindowConfig.LogTextBoxHeightRatio = heightRatio;
                    break;
                case "StatusList":
                    Config.MaskWindowConfig.StatusListLeftRatio = leftRatio;
                    Config.MaskWindowConfig.StatusListTopRatio = topRatio;
                    Config.MaskWindowConfig.StatusListWidthRatio = widthRatio;
                    Config.MaskWindowConfig.StatusListHeightRatio = heightRatio;
                    break;
                case "Synopsis":
                    Config.MaskWindowConfig.SynopsisLeftRatio = leftRatio;
                    Config.MaskWindowConfig.SynopsisTopRatio = topRatio;
                    Config.MaskWindowConfig.SynopsisWidthRatio = widthRatio;
                    Config.MaskWindowConfig.SynopsisHeightRatio = heightRatio;
                    break;
                case "SkillCd":
                    // The skill cooldown timer only saves the offset relative to the avatar, the size is determined by the scaling configuration
                    var skillCdConfig = Config.SkillCdConfig;
                    var (offsetX, offsetY) = SkillCdOverlayLayout.ToOffset(
                        new Size(MaskWindowWidth, MaskWindowHeight), new Point(args.Left, args.Top), skillCdConfig.Scale);
                    skillCdConfig.OffsetX = offsetX;
                    skillCdConfig.OffsetY = offsetY;
                    UpdateSkillCdLayout();
                    break;
            }
        }

        [RelayCommand]
        private void OnWindowSizeChanged(Size size)
        {
            MaskWindowWidth = size.Width;
            MaskWindowHeight = size.Height;
            UpdateSkillCdLayout();

            // When the game resolution changes, recalculate ScaleTo1080PRatio
            // Adapt log font size to new game resolution in real time
            RecalculateScaleTo1080PRatio();
        }

        [RelayCommand]
        private void OnExitOverlayLayoutEditMode()
        {
            if (Config == null)
            {
                return;
            }

            Config.MaskWindowConfig.OverlayLayoutEditEnabled = false;
            _runtimeService.Current?.Window.Activate();
        }

        private static double ToRatio(double value, double baseSize)
        {
            if (double.IsNaN(value) || double.IsNaN(baseSize) || baseSize <= 0)
            {
                return 0;
            }

            var ratio = value / baseSize;
            return ratio switch
            {
                < 0 => 0,
                > 1 => 1,
                _ => ratio
            };
        }

        partial void OnOverlayMetricsTextChanged(string value)
        {
            OnPropertyChanged(nameof(IsOverlayMetricsVisible));
        }

        partial void OnOverlayMetricDisplayGroupsChanged(IReadOnlyList<OverlayMetricDisplayGroup> value)
        {
            OnPropertyChanged(nameof(HasOverlayMetricsText));
            OnPropertyChanged(nameof(IsOverlayMetricsVisible));
        }

        partial void OnIsInBigMapUiChanged(bool value)
        {
            OnPropertyChanged(nameof(IsClickThrough));
            OnPropertyChanged(nameof(IsCrosshairVisible));
            OnPropertyChanged(nameof(IsBigMapMaskVisible));

            if (!value)
            {
                IsMapPointPickerOpen = false;
                PointInfoPopup.Close();
                return;
            }

            if (!_isMapLabelTreeLoaded && HasSavedMapLabelSelection())
            {
                _ = EnsureLabelTreeLoadedAsync();
            }
        }

        partial void OnMapLabelSearchTextChanged(string value)
        {
            _ = StartPopulateRightListAsync(SelectedMapLabelCategory, value);
        }

        private async Task EnsureLabelTreeLoadedAsync()
        {
            if (_isMapLabelTreeLoaded || IsMapLabelTreeLoading)
            {
                return;
            }

            var loadVersion = _mapLabelTreeLoadVersion;
            IsMapLabelTreeLoading = true;
            try
            {
                var service = _maskMapPointService;
                if (service == null)
                {
                    MapLabelCategories = [];
                    MapLabelItems = [];
                    SelectedMapLabelCategory = null;
                    return;
                }

                var categories = await service.GetLabelCategoriesAsync();
                if (loadVersion != _mapLabelTreeLoadVersion)
                {
                    return;
                }
                if (categories.Count == 0)
                {
                    MapLabelCategories = [];
                    MapLabelItems = [];
                    SelectedMapLabelCategory = null;
                    return;
                }

                var vms = categories.Select(x => new MapLabelCategoryVm(x)).ToList();
                MapLabelCategories = new ObservableCollection<MapLabelCategoryVm>(vms);
                await SelectMapLabelCategory(MapLabelCategories.FirstOrDefault());
                await RestoreSelectedMapLabelItemsFromStorageAsync();
                _isMapLabelTreeLoaded = true;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "An exception occurred while loading the map point tree");
            }
            finally
            {
                IsMapLabelTreeLoading = false;
                // if (!_isMapLabelTreeLoaded && IsMapPointPickerOpen && loadVersion != _mapLabelTreeLoadVersion)
                // {
                //     _ = EnsureLabelTreeLoadedAsync();
                // }
            }
        }

        private bool HasSavedMapLabelSelection()
        {
            return MapMaskStateStorage.Read(GetMapMaskDataSourceKey()).SelectedLabelItems.Count > 0;
        }

        private async Task RestoreSelectedMapLabelItemsFromStorageAsync()
        {
            var savedItems = MapMaskStateStorage.Read(GetMapMaskDataSourceKey()).SelectedLabelItems;
            if (savedItems.Count == 0)
            {
                return;
            }

            _isRestoringMapMaskState = true;
            try
            {
                SelectedMapLabelItems.Clear();
                foreach (var savedItem in savedItems)
                {
                    var item = FindMapLabelItem(savedItem.Id)
                               ?? new MapLabelItemVm(new MaskMapPointLabel
                               {
                                   LabelId = savedItem.Id,
                                   LabelIds = savedItem.LabelIds ?? [],
                                   ParentId = savedItem.ParentId,
                                   Name = savedItem.Name,
                                   IconUrl = savedItem.IconUrl,
                                   PointCount = savedItem.PointCount
                               });

                    if (SelectedMapLabelItems.Any(x => x.Id == item.Id))
                    {
                        continue;
                    }

                    SelectedMapLabelItems.Add(item);
                    await EnsureIconLoadedAsync(item, CancellationToken.None);
                }
            }
            finally
            {
                _isRestoringMapMaskState = false;
            }

            if (SelectedMapLabelItems.Count > 0)
            {
                StartRefreshSelectedMapPoints();
            }
        }

        private MapLabelItemVm? FindMapLabelItem(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return null;
            }

            return MapLabelCategories
                .SelectMany(x => x.Items)
                .FirstOrDefault(x => x.Id == id);
        }

        private void SaveSelectedMapLabelItemsToStorage()
        {
            if (_isRestoringMapMaskState)
            {
                return;
            }

            var selectedItems = SelectedMapLabelItems
                .Select(x => new MapMaskSelectedLabelState
                {
                    Id = x.Id,
                    LabelIds = x.LabelIds.ToList(),
                    ParentId = x.ParentId,
                    Name = x.Name,
                    IconUrl = x.IconUrl,
                    PointCount = x.PointCount
                })
                .ToList();
            MapMaskStateStorage.Update(GetMapMaskDataSourceKey(), state => state.SelectedLabelItems = selectedItems);
        }

        private void StartRefreshSelectedMapPoints()
        {
            var loadVersion = Interlocked.Increment(ref _mapPointsLoadVersion);
            _mapPointListCts?.Cancel();
            _mapPointListCts = new CancellationTokenSource();
            var ct = _mapPointListCts.Token;
            _ = RefreshSelectedMapPointsAsync(loadVersion, ct);
        }

        private async Task RefreshSelectedMapPointsAsync(int loadVersion, CancellationToken ct)
        {
            try
            {
                if (loadVersion == _mapPointsLoadVersion)
                {
                    IsMapPointsLoading = true;
                }

                var selectedItems = await Application.Current.Dispatcher.InvokeAsync(
                    () => SelectedMapLabelItems.ToList(),
                    DispatcherPriority.Background);
                ct.ThrowIfCancellationRequested();
                if (selectedItems.Count == 0)
                {
                    await Application.Current.Dispatcher.InvokeAsync(() =>
                    {
                        MapPointLabels = [];
                        ReplaceMapPoints(Array.Empty<MaskMapPoint>());
                    }, DispatcherPriority.Background);
                    return;
                }

                var service = _maskMapPointService;
                if (service == null)
                {
                    return;
                }

                var selectedModels = selectedItems.Select(x => x.ToModel()).ToList();
                var result = await service.GetPointsAsync(selectedModels, ct);
                ct.ThrowIfCancellationRequested();

                await Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    MapPointLabels = new ObservableCollection<MaskMapPointLabel>(result.Labels);
                    ReplaceMapPoints(result.Points);
                }, DispatcherPriority.Background);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "An exception occurred when refreshing the map point list");
            }
            finally
            {
                if (loadVersion == _mapPointsLoadVersion)
                {
                    IsMapPointsLoading = false;
                }
            }
        }

        private Task StartPopulateRightListAsync(MapLabelCategoryVm? category, string? searchText)
        {
            var loadVersion = Interlocked.Increment(ref _mapLabelItemsLoadVersion);
            _mapLabelItemsCts?.Cancel();
            _mapLabelItemsCts?.Dispose();
            _mapLabelItemsCts = new CancellationTokenSource();
            var ct = _mapLabelItemsCts.Token;
            return PopulateRightListAsync(loadVersion, category, searchText, ct);
        }

        private async Task PopulateRightListAsync(int loadVersion, MapLabelCategoryVm? category, string? searchText, CancellationToken ct)
        {
            try
            {
                if (loadVersion == _mapLabelItemsLoadVersion)
                {
                    IsMapLabelItemsLoading = true;
                }
                await Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    if (loadVersion == _mapLabelItemsLoadVersion)
                    {
                        MapLabelItems = [];
                    }
                }, DispatcherPriority.Background);

                if (category?.Items == null)
                {
                    return;
                }

                var src = category.Items.AsEnumerable();
                if (!string.IsNullOrWhiteSpace(searchText))
                {
                    var q = searchText.Trim();
                    src = src.Where(x => x.Name.Contains(q, StringComparison.OrdinalIgnoreCase));
                }

                const int batchSize = 24;
                var batch = new List<MapLabelItemVm>(batchSize);

                foreach (var item in src)
                {
                    ct.ThrowIfCancellationRequested();
                    if (loadVersion != _mapLabelItemsLoadVersion)
                    {
                        return;
                    }
                    batch.Add(item);
                    if (batch.Count < batchSize)
                    {
                        continue;
                    }

                    var snapshot = batch.ToArray();
                    batch.Clear();
                    await Application.Current.Dispatcher.InvokeAsync(() =>
                    {
                        if (loadVersion != _mapLabelItemsLoadVersion)
                        {
                            return;
                        }
                        foreach (var it in snapshot)
                        {
                            MapLabelItems.Add(it);
                        }
                    }, DispatcherPriority.Background);

                    foreach (var it in snapshot)
                    {
                        _ = EnsureIconLoadedAsync(it, ct);
                    }

                    await Task.Delay(1, ct);
                }

                if (batch.Count > 0)
                {
                    var snapshot = batch.ToArray();
                    await Application.Current.Dispatcher.InvokeAsync(() =>
                    {
                        if (loadVersion != _mapLabelItemsLoadVersion)
                        {
                            return;
                        }
                        foreach (var it in snapshot)
                        {
                            MapLabelItems.Add(it);
                        }
                    }, DispatcherPriority.Background);

                    foreach (var it in snapshot)
                    {
                        _ = EnsureIconLoadedAsync(it, ct);
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                if (loadVersion == _mapLabelItemsLoadVersion)
                {
                    IsMapLabelItemsLoading = false;
                }
            }
        }

        private async Task EnsureIconLoadedAsync(MapLabelItemVm item, CancellationToken ct)
        {
            if (item.IconImage != null || string.IsNullOrEmpty(item.IconUrl))
            {
                return;
            }


            try
            {
                await _iconLoadSemaphore.WaitAsync(ct);
                try
                {
                    await item.LoadIconAsync(ct);
                }
                finally
                {
                    _iconLoadSemaphore.Release();
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Failed to load map point icon");
            }
        }

        [RelayCommand]
        private async Task OnPointClick(MaskMapPointClickArgs? args)
        {
            var point = args?.Point;
            if (point == null || !IsInBigMapUi)
            {
                return;
            }

            await PointInfoPopup.ShowAsync(point, args!.AnchorPosition, ResolvePointTitle(point), IsMapPointHidden(point));
        }

        private string ResolvePointTitle(MaskMapPoint point)
        {
            var labelName = MapPointLabels.FirstOrDefault(x => x.LabelId == point.LabelId)?.Name;
            if (!string.IsNullOrWhiteSpace(labelName))
            {
                return labelName;
            }

            return $"Point {point.Id}";
        }

        [RelayCommand]
        private Task OnPointRightClick(MaskMapPoint? point)
        {
            ToggleMapPointHidden(point);
            return Task.CompletedTask;
        }

        [RelayCommand]
        private Task OnPointHover(MaskMapPoint? point)
        {
            if (point != null)
            {
                // hover logic
            }

            return Task.CompletedTask;
        }

        [RelayCommand]
        private void ToggleMapPointHidden(MaskMapPoint? point)
        {
            if (point == null)
            {
                return;
            }

            var key = GetMapPointKey(point);
            if (!_hiddenMapPointIds.Add(key))
            {
                _hiddenMapPointIds.Remove(key);
            }

            ApplyMapPointHiddenStates();
            SaveHiddenMapPointKeysToStorage();
            SyncPointInfoPopupHiddenState();
        }

        [RelayCommand]
        private void HideAllMapPoints()
        {
            if (MapPoints.Count == 0)
            {
                return;
            }

            _hiddenMapPointIds.Clear();
            foreach (var point in MapPoints)
            {
                _hiddenMapPointIds.Add(GetMapPointKey(point));
            }

            ApplyMapPointHiddenStates();
            SaveHiddenMapPointKeysToStorage();
            SyncPointInfoPopupHiddenState();
        }

        [RelayCommand]
        private void ShowAllMapPoints()
        {
            if (_hiddenMapPointIds.Count == 0)
            {
                return;
            }

            _hiddenMapPointIds.Clear();
            ApplyMapPointHiddenStates();
            SaveHiddenMapPointKeysToStorage();
            SyncPointInfoPopupHiddenState();
        }

        private void ReplaceMapPoints(IEnumerable<MaskMapPoint> points)
        {
            LoadHiddenMapPointKeysFromStorage();
            var pointList = points.ToList();
            foreach (var point in pointList)
            {
                point.IsHidden = IsMapPointHidden(point);
            }

            MapPoints = new ObservableCollection<MaskMapPoint>(pointList);
            NotifyMapPointVisibilityPropertiesChanged();
            SyncPointInfoPopupHiddenState();
        }

        private void ApplyMapPointHiddenStates()
        {
            var pointList = MapPoints.ToList();
            foreach (var point in pointList)
            {
                point.IsHidden = IsMapPointHidden(point);
            }

            MapPoints = new ObservableCollection<MaskMapPoint>(pointList);
            NotifyMapPointVisibilityPropertiesChanged();
        }

        private bool IsMapPointHidden(MaskMapPoint point)
        {
            return _hiddenMapPointIds.Contains(GetMapPointKey(point));
        }

        private string GetMapPointKey(MaskMapPoint point)
        {
            var mapMaskConfig = Config.MapMaskConfig;
            var provider = mapMaskConfig.MapPointApiProvider.ToString();
            if (mapMaskConfig.MapPointApiProvider != MapPointApiProvider.HoYoLab)
            {
                return $"{provider}:{point.Id}";
            }

            var language = HoYoLabMapApiService.NormalizeLanguage(mapMaskConfig.HoYoLabLanguage);
            return $"{provider}:{language}:{point.Id}";
        }

        private string GetMapMaskDataSourceKey()
        {
            var mapMaskConfig = Config.MapMaskConfig;
            var provider = mapMaskConfig.MapPointApiProvider.ToString();
            if (mapMaskConfig.MapPointApiProvider != MapPointApiProvider.HoYoLab)
            {
                return provider;
            }

            var language = HoYoLabMapApiService.NormalizeLanguage(mapMaskConfig.HoYoLabLanguage);
            return $"{provider}_{language}";
        }

        private void LoadHiddenMapPointKeysFromStorage()
        {
            _hiddenMapPointIds.Clear();

            var keys = MapMaskStateStorage.Read(GetMapMaskDataSourceKey()).HiddenMapPointKeys;
            foreach (var key in keys)
            {
                if (!string.IsNullOrWhiteSpace(key))
                {
                    _hiddenMapPointIds.Add(key);
                }
            }
        }

        private void SaveHiddenMapPointKeysToStorage()
        {
            if (_isRestoringMapMaskState)
            {
                return;
            }

            var hiddenMapPointKeys = _hiddenMapPointIds
                .OrderBy(x => x, StringComparer.Ordinal)
                .ToList();
            MapMaskStateStorage.Update(GetMapMaskDataSourceKey(), state => state.HiddenMapPointKeys = hiddenMapPointKeys);
        }

        private void SyncPointInfoPopupHiddenState()
        {
            var currentPoint = PointInfoPopup.CurrentPoint;
            if (currentPoint != null)
            {
                PointInfoPopup.SetHiddenState(IsMapPointHidden(currentPoint));
            }
        }

        partial void OnMapPointsChanged(ObservableCollection<MaskMapPoint> value)
        {
            NotifyMapPointVisibilityPropertiesChanged();
        }

        private void NotifyMapPointVisibilityPropertiesChanged()
        {
            OnPropertyChanged(nameof(MapPointTotalCount));
            OnPropertyChanged(nameof(VisibleMapPointCount));
            OnPropertyChanged(nameof(HiddenMapPointCount));
            OnPropertyChanged(nameof(HasMapPoints));
            OnPropertyChanged(nameof(HasHiddenMapPoints));
            OnPropertyChanged(nameof(MapPointVisibilitySummary));
        }
    }

    public partial class MapLabelCategoryVm : ObservableObject
    {
        public string Id { get; }
        public string Name { get; }
        public string IconUrl { get; }
        public ObservableCollection<MapLabelItemVm> Items { get; }

        public MapLabelCategoryVm(MaskMapPointLabel category)
        {
            Id = category.LabelId;
            Name = category.Name;
            IconUrl = category.IconUrl;
            Items = new ObservableCollection<MapLabelItemVm>((category.Children ?? Array.Empty<MaskMapPointLabel>()).Select(x => new MapLabelItemVm(x)));
        }
    }

    public partial class MapLabelItemVm : ObservableObject
    {
        public string Id { get; }
        public IReadOnlyList<string> LabelIds { get; }
        public string Name { get; }
        public string IconUrl { get; }
        public int PointCount { get; }
        public string ParentId { get; }

        [ObservableProperty] private ImageSource? _iconImage;

        public MapLabelItemVm(MaskMapPointLabel item)
        {
            Id = item.LabelId;
            LabelIds = item.LabelIds is { Count: > 0 } ? item.LabelIds : new[] { item.LabelId };
            Name = item.Name;
            IconUrl = item.IconUrl;
            PointCount = item.PointCount;
            ParentId = item.ParentId;
        }

        public MaskMapPointLabel ToModel()
        {
            return new MaskMapPointLabel
            {
                LabelId = Id,
                LabelIds = LabelIds,
                ParentId = ParentId,
                Name = Name,
                IconUrl = IconUrl,
                PointCount = PointCount
            };
        }

        public async Task LoadIconAsync(CancellationToken ct)
        {
            if (IconImage != null || string.IsNullOrEmpty(IconUrl))
            {
                return;
            }

            var img = await MapIconImageCache.GetAsync(IconUrl, ct);
            if (img == null)
            {
                return;
            }

            await Application.Current.Dispatcher.InvokeAsync(() => { IconImage = img; }, DispatcherPriority.Background);
        }
    }
}
