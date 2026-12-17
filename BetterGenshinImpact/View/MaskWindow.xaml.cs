using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Helpers.DpiAwareness;
using BetterGenshinImpact.View.Windows;
using BetterGenshinImpact.ViewModel;
using Microsoft.Extensions.Logging;
using Serilog.Sinks.RichTextBox.Abstraction;
using System;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Vanara.PInvoke;

namespace BetterGenshinImpact.View;

/// <summary>
/// The mask window covering the game window is used to display recognition results, logs, status, indicators, map points, etc.
/// Can only be created by IMaskWindowHost via DI; code outside the View layer should not reference this type.
/// </summary>
public partial class MaskWindow : Window
{
    private readonly MaskWindowViewModel _viewModel;
    private readonly IRichTextBox _richTextBox;
    private readonly ILogger<MaskWindow> _logger;
    /// The <summary> window has merged scheduled log maintenance to avoid synchronous recursive pruning of TextChanged. </summary>
    private readonly OverlayLogDocument _logDocument;

    /// <summary>
    /// Game running environment services. Read the window handle of <see cref="GameRuntimeService.Current"/> when calculating DPI, without caching.
    /// This window is created lazily by Func&lt;MaskWindow&gt;. Injecting it will not form a DI loop with the scheduler.
    /// </summary>
    private readonly GameRuntimeService _runtimeService;

    private MapLabelSearchWindow? _mapLabelSearchWindow;
    private CancellationTokenSource? _mapLabelCategorySelectCts;

    static MaskWindow()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(MaskWindow), new FrameworkPropertyMetadata(typeof(MaskWindow)));
    }

    public MaskWindow(MaskWindowViewModel viewModel, IRichTextBox richTextBox, ILogger<MaskWindow> logger, GameRuntimeService runtimeService)
    {
        _viewModel = viewModel;
        _richTextBox = richTextBox;
        _logger = logger;
        _runtimeService = runtimeService;
        DataContext = viewModel;

        this.SetResourceReference(StyleProperty, typeof(MaskWindow));
        InitializeComponent();
        this.InitializeDpiAwareness(applySuggestedBounds: false);

        _logDocument = new OverlayLogDocument(LogTextBox);
        Loaded += OnLoaded;
        _viewModel.PropertyChanged += ViewModelOnPropertyChanged;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // The host has set the size before Show. The first SizeChanged may be earlier than the Event Subscription of Behaviors, and the width and height required for layout saving will be filled in when loading.
        _viewModel.WindowSizeChangedCommand.Execute(RenderSize);
        _richTextBox.RichTextBox = LogTextBox;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        // Set the window style first, then trigger SourceInitialized to ensure that WindowClickThroughBehavior finally applies the click through state.
        this.SetLayeredWindow();
        this.SetChildWindow();
        this.HideFromAltTab();
        base.OnSourceInitialized(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _viewModel.PropertyChanged -= ViewModelOnPropertyChanged;
        _logDocument.Dispose();
        // Closed windows no longer receive background queue logs; the target of another new window cannot be cleared.
        if (ReferenceEquals(_richTextBox.RichTextBox, LogTextBox)) _richTextBox.RichTextBox = null!;

        _mapLabelCategorySelectCts?.Cancel();
        _mapLabelCategorySelectCts?.Dispose();
        _mapLabelCategorySelectCts = null;

        if (_mapLabelSearchWindow != null)
        {
            _mapLabelSearchWindow.Close();
            _mapLabelSearchWindow = null;
        }

        base.OnClosed(e);
    }

    /// <summary>
    /// When the point selector is closed, the search window that pops up is synchronously hidden (the search window is a sub-window held by this view)
    /// </summary>
    private void ViewModelOnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MaskWindowViewModel.IsMapPointPickerOpen)
            && !_viewModel.IsMapPointPickerOpen
            && _mapLabelSearchWindow != null)
        {
            _ = Dispatcher.InvokeAsync(() => _mapLabelSearchWindow?.Hide());
        }
    }

    private void MapLabelSearchTextBox_OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_mapLabelSearchWindow == null)
        {
            _mapLabelSearchWindow = new MapLabelSearchWindow();
            _mapLabelSearchWindow.AttachViewModel(_viewModel);
        }

        var textbox = (FrameworkElement)sender;
        var point = textbox.PointToScreen(new Point(0, 0));
        var popupHeight = _mapLabelSearchWindow.ActualHeight > 0 ? _mapLabelSearchWindow.ActualHeight : _mapLabelSearchWindow.Height;

        var scaleY = DpiHelper.GetScaleY(_runtimeService.Current?.Window.Handle ?? 0);
        _mapLabelSearchWindow.Left = point.X / scaleY;
        _mapLabelSearchWindow.Top = (point.Y - 4) / scaleY - popupHeight;

        if (!_mapLabelSearchWindow.IsVisible)
        {
            _mapLabelSearchWindow.Show();
        }

        _mapLabelSearchWindow.Topmost = true;
        _mapLabelSearchWindow.FocusSearch();

        e.Handled = true;
    }

    private void MapLabelCategoriesListView_OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var container = ItemsControl.ContainerFromElement(MapLabelCategoriesListView, e.OriginalSource as DependencyObject) as ListViewItem;
        if (container == null)
        {
            return;
        }

        var item = MapLabelCategoriesListView.ItemContainerGenerator.ItemFromContainer(container) as MapLabelCategoryVm;
        if (item == null)
        {
            return;
        }

        if (ReferenceEquals(MapLabelCategoriesListView.SelectedItem, item))
        {
            return;
        }

        MapLabelCategoriesListView.SelectedItem = item;

        _mapLabelCategorySelectCts?.Cancel();
        _mapLabelCategorySelectCts?.Dispose();
        _mapLabelCategorySelectCts = new CancellationTokenSource();
        _ = SelectMapLabelCategoryAsync(item, _mapLabelCategorySelectCts.Token);
    }

    private async Task SelectMapLabelCategoryAsync(MapLabelCategoryVm item, CancellationToken ct)
    {
        try
        {
            await _viewModel.SelectMapLabelCategoryCommand.ExecuteAsync(item);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "An exception occurred when switching map point categories");
        }
    }
}

file static class MaskWindowExtension
{
    public static void HideFromAltTab(this Window window)
    {
        var hWnd = new WindowInteropHelper(window).Handle;
        int style = User32.GetWindowLong(hWnd, User32.WindowLongFlags.GWL_EXSTYLE);
        style |= (int)User32.WindowStylesEx.WS_EX_TOOLWINDOW;
        User32.SetWindowLong(hWnd, User32.WindowLongFlags.GWL_EXSTYLE, style);
    }

    public static void SetLayeredWindow(this Window window)
    {
        var hWnd = new WindowInteropHelper(window).Handle;
        int style = User32.GetWindowLong(hWnd, User32.WindowLongFlags.GWL_EXSTYLE);
        style |= (int)User32.WindowStylesEx.WS_EX_TRANSPARENT;
        style |= (int)User32.WindowStylesEx.WS_EX_LAYERED;
        _ = User32.SetWindowLong(hWnd, User32.WindowLongFlags.GWL_EXSTYLE, style);
    }

    public static void SetChildWindow(this Window window)
    {
        var hWnd = new WindowInteropHelper(window).Handle;
        int style = User32.GetWindowLong(hWnd, User32.WindowLongFlags.GWL_STYLE);
        style |= (int)User32.WindowStyles.WS_CHILD;
        _ = User32.SetWindowLong(hWnd, User32.WindowLongFlags.GWL_STYLE, style);
    }
}
