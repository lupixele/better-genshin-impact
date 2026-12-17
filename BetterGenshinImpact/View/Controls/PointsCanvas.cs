using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using BetterGenshinImpact.Model.MaskMap;
using BetterGenshinImpact.Service.I18n;
using BetterGenshinImpact.ViewModel;
using CommunityToolkit.Mvvm.Input;
using Vanara.PInvoke;

namespace BetterGenshinImpact.View.Controls;

/// <summary>
/// High-performance point drawing control, using DrawingVisual
/// </summary>
public class PointsCanvas : FrameworkElement
{
    private readonly VisualCollection _children;
    private readonly DrawingVisual _drawingVisual;
    private readonly Dictionary<string, Brush> _colorBrushCache;
    private readonly Random _random;
    private int _refreshQueued;

    /// <summary>The click circle is 1 DIP smaller than the icon circle radius to avoid borders and shadows from expanding the click range. </summary>
    private const double HitRadiusInset = 1;

    /// <summary>The currently expanded overlapping point menu will be closed when the viewport or point changes. </summary>
    private ContextMenu? _selectionMenu;

    // private field
    private ObservableCollection<MaskMapPoint>? _points;
    private List<MaskMapPoint> _allPoints = new();
    private Dictionary<string, MaskMapPointLabel> _labelMap = new();
    private Rect _viewportRect = Rect.Empty;

    public event EventHandler? ViewportChanged;

    #region 依赖属性

    public static readonly DependencyProperty PointsSourceProperty =
        DependencyProperty.Register(
            nameof(PointsSource),
            typeof(ObservableCollection<MaskMapPoint>),
            typeof(PointsCanvas),
            new PropertyMetadata(null, OnPointsSourceChanged));

    public static readonly DependencyProperty LabelsSourceProperty =
        DependencyProperty.Register(
            nameof(LabelsSource),
            typeof(IEnumerable<MaskMapPointLabel>),
            typeof(PointsCanvas),
            new PropertyMetadata(null, OnLabelsSourceChanged));

    public static readonly DependencyProperty PointClickCommandProperty =
        DependencyProperty.Register(
            nameof(PointClickCommand),
            typeof(ICommand),
            typeof(PointsCanvas),
            new PropertyMetadata(null));

    public static readonly DependencyProperty PointRightClickCommandProperty =
        DependencyProperty.Register(
            nameof(PointRightClickCommand),
            typeof(ICommand),
            typeof(PointsCanvas),
            new PropertyMetadata(null));

    public static readonly DependencyProperty PointHoverCommandProperty =
        DependencyProperty.Register(
            nameof(PointHoverCommand),
            typeof(ICommand),
            typeof(PointsCanvas),
            new PropertyMetadata(null));

    /// <summary>
    /// Viewable area (2048-level map coordinates), bound by VM
    /// </summary>
    public static readonly DependencyProperty ViewportProperty =
        DependencyProperty.Register(
            nameof(Viewport),
            typeof(Rect),
            typeof(PointsCanvas),
            new PropertyMetadata(Rect.Empty, OnViewportChanged));

    public Rect Viewport
    {
        get => (Rect)GetValue(ViewportProperty);
        set => SetValue(ViewportProperty, value);
    }

    private static void OnViewportChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        ((PointsCanvas)d).UpdateViewport((Rect)e.NewValue);
    }

    /// <summary>
    /// click command
    /// </summary>
    public ICommand PointClickCommand
    {
        get => (ICommand)GetValue(PointClickCommandProperty);
        set => SetValue(PointClickCommandProperty, value);
    }

    public ObservableCollection<MaskMapPoint>? PointsSource
    {
        get => (ObservableCollection<MaskMapPoint>?)GetValue(PointsSourceProperty);
        set => SetValue(PointsSourceProperty, value);
    }

    public IEnumerable<MaskMapPointLabel>? LabelsSource
    {
        get => (IEnumerable<MaskMapPointLabel>?)GetValue(LabelsSourceProperty);
        set => SetValue(LabelsSourceProperty, value);
    }

    /// <summary>
    /// Right click command
    /// </summary>
    public ICommand PointRightClickCommand
    {
        get => (ICommand)GetValue(PointRightClickCommandProperty);
        set => SetValue(PointRightClickCommandProperty, value);
    }

    /// <summary>
    /// hover command
    /// </summary>
    public ICommand PointHoverCommand
    {
        get => (ICommand)GetValue(PointHoverCommandProperty);
        set => SetValue(PointHoverCommandProperty, value);
    }

    #endregion

    private static void OnPointsSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var canvas = (PointsCanvas)d;
        canvas.UpdatePoints(e.NewValue as ObservableCollection<MaskMapPoint>);
    }

    private static void OnLabelsSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var canvas = (PointsCanvas)d;
        canvas.UpdateLabels(e.NewValue as IEnumerable<MaskMapPointLabel>);
    }

    public PointsCanvas()
    {
        _children = new VisualCollection(this);
        _drawingVisual = new DrawingVisual();
        _children.Add(_drawingVisual);
        _colorBrushCache = new Dictionary<string, Brush>();
        _random = new Random();

        // Register mouse events
        MouseLeftButtonDown += OnMouseLeftButtonDown;
        MouseRightButtonDown += OnMouseRightButtonDown;
        MouseMove += OnMouseMove;
        IsVisibleChanged += (_, _) => CloseSelectionMenu();
        Unloaded += (_, _) => CloseSelectionMenu();
        
        // Enable hit testing
        IsHitTestVisible = true;

        MapIconImageCache.ImageUpdated += PointImageCacheManagerOnImageUpdated;
    }

    protected override void OnVisualParentChanged(DependencyObject oldParent)
    {
        base.OnVisualParentChanged(oldParent);
        if (VisualParent == null)
        {
            MapIconImageCache.ImageUpdated -= PointImageCacheManagerOnImageUpdated;
        }
    }

    private void PointImageCacheManagerOnImageUpdated(object? sender, string e)
    {
        if (Interlocked.Exchange(ref _refreshQueued, 1) != 0)
        {
            return;
        }

        Dispatcher.BeginInvoke(() =>
        {
            Interlocked.Exchange(ref _refreshQueued, 0);
            Refresh();
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    #region 集合和属性变更处理

    private void OnPointsCollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
        CloseSelectionMenu();
        if (e.OldItems != null)
        {
            foreach (MaskMapPoint point in e.OldItems)
                UnsubscribePoint(point);
        }

        if (e.NewItems != null)
        {
            foreach (MaskMapPoint point in e.NewItems)
                SubscribePoint(point);
        }

        // Update internal point list
        _allPoints = _points?.ToList() ?? new List<MaskMapPoint>();
        Refresh();
    }

    private void SubscribePoint(MaskMapPoint point)
    {
        if (point is INotifyPropertyChanged notifyPoint)
        {
            notifyPoint.PropertyChanged += OnPointPropertyChanged;
        }
    }

    private void UnsubscribePoint(MaskMapPoint point)
    {
        if (point is INotifyPropertyChanged notifyPoint)
        {
            notifyPoint.PropertyChanged -= OnPointPropertyChanged;
        }
    }

    private void OnPointPropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        CloseSelectionMenu();
        // Redraw when point attributes change
        // More fine-grained optimization can be done based on e.PropertyName
        Refresh();
    }

    #endregion

    #region Visual 相关

    protected override int VisualChildrenCount => _children.Count;

    protected override Visual GetVisualChild(int index)
    {
        if (index < 0 || index >= _children.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        return _children[index];
    }

    #endregion

    #region 渲染逻辑

    /// <summary>Hidden icons are placed at the bottom, and the source order is maintained in the same hidden state; hits and menus are traversed in the reverse order of drawing. </summary>
    private IEnumerable<MaskMapPoint> EnumeratePointsByStackingOrder(bool topFirst)
    {
        var start = topFirst ? _allPoints.Count - 1 : 0;
        var step = topFirst ? -1 : 1;
        for (var layer = 0; layer < 2; layer++)
        {
            var hiddenLayer = topFirst ? layer == 1 : layer == 0;
            for (var i = start; i >= 0 && i < _allPoints.Count; i += step)
            {
                var point = _allPoints[i];
                if (point.IsHidden == hiddenLayer) yield return point;
            }
        }
    }

    /// <summary>
    /// Render all points
    /// </summary>
    private void RenderPoints()
    {
        using var dc = _drawingVisual.RenderOpen();
        if (_allPoints.Count == 0)
        {
            return;
        }

        // Drawing and hitting share the screen projection; circles with only part of the edge exposed are also retained, and the icon size does not scale with the map.
        foreach (var point in EnumeratePointsByStackingOrder(topFirst: false))
        {
            if (TryGetVisiblePointCenter(point, out var center))
            {
                DrawPoint(dc, point, center.X, center.Y, MaskMapPointStatic.Width, MaskMapPointStatic.Height);
            }
        }
    }

    /// <summary>
    /// Draw a single point
    /// </summary>
    private void DrawPoint(DrawingContext dc, MaskMapPoint point, double centerX, double centerY, double width, double height)
    {
        if (point.IsHidden)
        {
            dc.PushOpacity(0.35);
        }

        double radius = width / 2.0;
        double strokeThickness = 2.0;

        Point circleCenter = new Point(centerX, centerY);

        var fillBrush = new SolidColorBrush(
            (Color)ColorConverter.ConvertFromString("#323947"));
        fillBrush.Freeze();

        // Border color #D3BC8E
        var borderBrush = new SolidColorBrush(Color.FromRgb(0xD3, 0xBC, 0x8E));
        borderBrush.Freeze();

        var borderPen = new Pen(borderBrush, strokeThickness);
        borderPen.Freeze();

        var shadowBrush = new SolidColorBrush(Color.FromArgb(30, 0, 0, 0));
        shadowBrush.Freeze();

        var shadowOffset = new Point(2, 2);

        // Draw a circular shadow
        var shadowCircleGeometry = new EllipseGeometry(
            new Point(circleCenter.X + shadowOffset.X, circleCenter.Y + shadowOffset.Y),
            radius, radius);
        dc.DrawGeometry(shadowBrush, null, shadowCircleGeometry);

        var circleGeometry = new EllipseGeometry(circleCenter, radius, radius);
        dc.DrawGeometry(fillBrush, borderPen, circleGeometry);

        if (_labelMap.TryGetValue(point.LabelId, out var label))
        {
            var image = MapIconImageCache.TryGet(label.IconUrl);
            if (image != null)
            {
                Rect imageRect = new Rect(
                    circleCenter.X - radius,
                    circleCenter.Y - radius,
                    width,
                    height
                );

                dc.PushClip(circleGeometry);
                dc.DrawImage(image, imageRect);
                dc.Pop();
            }
            else
            {
                _ = MapIconImageCache.GetAsync(label.IconUrl, CancellationToken.None);
                
                var brush = GetColorBrush(label);
                dc.DrawEllipse(brush, null, new Point(centerX, centerY), width / 2.0, height / 2.0);
            }
        }
        else
        {
            // Without label information, draw default random color dots
            var color = GenerateRandomColor(point.Id);
            var brush = new SolidColorBrush(color);
            brush.Freeze();

            dc.DrawEllipse(brush, null, new Point(centerX, centerY), width / 2.0, height / 2.0);
        }

        if (point.IsHidden)
        {
            dc.Pop();
        }
    }

    /// <summary>
    /// Get color brush (with cache)
    /// </summary>
    private Brush GetColorBrush(MaskMapPointLabel label)
    {
        if (_colorBrushCache.TryGetValue(label.LabelId, out var cachedBrush))
            return cachedBrush;

        Color color;
        if (label.Color.HasValue)
        {
            var c = label.Color.Value;
            color = Color.FromArgb(c.A, c.R, c.G, c.B);
        }
        else
        {
            color = GenerateRandomColor(label.LabelId);
        }

        var brush = new SolidColorBrush(color);
        brush.Freeze();
        _colorBrushCache[label.LabelId] = brush;

        return brush;
    }

    /// <summary>
    /// Generate consistent random colors based on a string
    /// </summary>
    private Color GenerateRandomColor(string seed)
    {
        var hash = seed?.GetHashCode() ?? 0;
        var random = new Random(hash);
        return Color.FromRgb(
            (byte)random.Next(80, 256),
            (byte)random.Next(80, 256),
            (byte)random.Next(80, 256));
    }

    #endregion

    #region 鼠标交互

    private static async Task ExecuteAsyncRelayCommandSafe(IAsyncRelayCommand command, object? parameter)
    {
        try
        {
            await command.ExecuteAsync(parameter);
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
    }

    /// <summary> Project map coordinates to the control's DIP coordinates; do not retain old coordinate hits when not positioned. </summary>
    private bool TryGetPointCenterPosition(MaskMapPoint point, out Point center)
    {
        center = default;

        if (_viewportRect.IsEmpty || _viewportRect.Width <= 0 || _viewportRect.Height <= 0)
        {
            return false;
        }

        var aw = ActualWidth;
        var ah = ActualHeight;
        if (aw <= 0 || ah <= 0)
        {
            return false;
        }

        var scaleX = aw / _viewportRect.Width;
        var scaleY = ah / _viewportRect.Height;
        center = new Point(
            (point.ImageX - _viewportRect.X) * scaleX,
            (point.ImageY - _viewportRect.Y) * scaleY);
        return true;
    }

    /// <summary>Left click to first determine the overlapping points, expand the menu when disambiguation is needed, and then reuse the original detail command. </summary>
    private async void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var position = e.GetPosition(this);
        if (HitTest(position) == null) return;
        // Mark processed before the asynchronous details request starts to prevent the same click from continuing to propagate outward.
        e.Handled = true;
        await HandlePointClickAsync(position, false);
    }

    /// <summary>Right-clicking also allows selection of occluded points. After selection, the original hidden switching command is executed. </summary>
    private async void OnMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        var position = e.GetPosition(this);
        if (HitTest(position) == null) return;
        e.Handled = true;
        await HandlePointClickAsync(position, true);
    }

    /// <summary>Unified click entry; single-click execution directly, multi-click menus keep the user deciding the specific goal. </summary>
    internal async Task<bool> HandlePointClickAsync(Point position, bool rightClick)
    {
        CloseSelectionMenu();
        var points = GetPointsAt(position.X, position.Y);
        if (points.Count == 0)
        {
            return false;
        }

        var command = rightClick ? PointRightClickCommand : PointClickCommand;
        if (points.Count > 1)
        {
            _selectionMenu = CreateSelectionMenu(points, rightClick);
            _selectionMenu.Closed += OnSelectionMenuClosed;
            _selectionMenu.IsOpen = true;
            return true;
        }

        var parameter = GetClickParameter(points[0], rightClick);
        return await ExecutePointCommandAsync(command, parameter);
    }

    /// <summary>Keep the existing command parameter protocol for the left and right keys, and the details pop-up window is anchored to the final selected icon instead of the list position. </summary>
    private object GetClickParameter(MaskMapPoint point, bool rightClick)
    {
        TryGetPointCenterPosition(point, out var center);
        return rightClick ? point : new MaskMapPointClickArgs(point, center);
    }

    /// The <summary> command is still handled by the ViewModel, and the control is only responsible for input disambiguation and asynchronous exception isolation. </summary>
    private static async Task<bool> ExecutePointCommandAsync(ICommand? command, object parameter)
    {
        if (command?.CanExecute(parameter) != true)
        {
            return false;
        }

        if (command is IAsyncRelayCommand asyncCommand)
            await ExecuteAsyncRelayCommandSafe(asyncCommand, parameter);
        else
            command.Execute(parameter);
        return true;
    }

    /// <summary>Inherit WPF-UI’s menu style, keyboard navigation, click-to-close outside the menu, and long list scrolling. </summary>
    internal ContextMenu CreateSelectionMenu(IReadOnlyList<MaskMapPoint> points, bool rightClick)
    {
        TryGetPointCenterPosition(points[0], out var center);
        var radius = MaskMapPointStatic.Width / 2d;
        var menu = new ContextMenu
        {
            PlacementTarget = this,
            Placement = PlacementMode.Right,
            PlacementRectangle = new Rect(center.X - radius, center.Y - radius, radius * 2, radius * 2),
            HorizontalOffset = 8,
            MinWidth = 220,
            MaxHeight = 360,
            StaysOpen = false
        };
        // The closing animation may occur later than IsOpen=false; use a real Closed event to confirm that the native popup has completed focus restoration.
        TaskCompletionSource? menuClosed = null;
        menu.Opened += (_, _) => menuClosed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        menu.Closed += (_, _) => menuClosed?.TrySetResult();

        var i18n = I18nService.Instance;
        foreach (var point in points)
        {
            _labelMap.TryGetValue(point.LabelId, out var label);
            var title = string.IsNullOrWhiteSpace(label?.Name) ? i18n.Translate("point") : label.Name;
            var header = new StackPanel { Margin = new Thickness(0, 2, 0, 2) };
            header.Children.Add(new TextBlock { Text = title, MaxWidth = 260, TextTrimming = TextTrimming.CharacterEllipsis });
            // Similar points must also be distinguishable; hidden points can still be selected to restore display.
            var status = point.IsHidden ? $" · {i18n.Translate("Hidden")}" : string.Empty;
            header.Children.Add(new TextBlock
            {
                Text = $"#{point.Id}{status}",
                FontSize = 11,
                Opacity = 0.65,
                MaxWidth = 260,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            var command = rightClick ? PointRightClickCommand : PointClickCommand;
            var parameter = GetClickParameter(point, rightClick);
            var item = new MenuItem
            {
                Header = header,
                ToolTip = $"{title} #{point.Id}",
                Command = new AsyncRelayCommand(() => ExecuteSelectionAsync(menu,
                        menuClosed?.Task ?? Task.CompletedTask, command, parameter),
                    () => command?.CanExecute(parameter) == true)
            };
            var icon = label == null ? null : MapIconImageCache.TryGet(label.IconUrl);
            if (icon != null)
            {
                item.Icon = new Image
                {
                    Source = icon,
                    Width = 24,
                    Height = 24,
                    Clip = new EllipseGeometry(new Point(12, 12), 12, 12)
                };
            }
            menu.Items.Add(item);
        }

        return menu;
    }

    /// <summary>First complete the native menu closing and focus restoration, and then return the interaction to the mask, maintaining the same foreground state as directly clicking the icon. </summary>
    private async Task ExecuteSelectionAsync(ContextMenu menu, Task menuClosed, ICommand? command, object parameter)
    {
        menu.IsOpen = false;
        await menuClosed;
        // Closing the ContextMenu restores focus to the previous window. Delay until the end of input event processing to prevent it from handing the front desk to the game again.
        await Dispatcher.InvokeAsync(ActivateInteractionWindow, DispatcherPriority.Background);
        await ExecutePointCommandAsync(command, parameter);
    }

    /// <summary>Let the mask continue the menu interaction; after the game loses the foreground, the scheduler will continue to use the pause behavior when directly clicking on the point. </summary>
    protected virtual void ActivateInteractionWindow()
    {
        var window = Window.GetWindow(this);
        if (window?.IsVisible != true) return;
        window.Activate();
        _ = User32.SetForegroundWindow(new WindowInteropHelper(window).Handle);
        window.Focus();
    }

    /// <summary> Release candidate snapshots after the menu is closed and do not retain references across map viewports. </summary>
    private void OnSelectionMenuClosed(object sender, RoutedEventArgs e)
    {
        if (sender is ContextMenu menu)
        {
            menu.Closed -= OnSelectionMenuClosed;
            if (ReferenceEquals(_selectionMenu, menu)) _selectionMenu = null;
        }
    }

    /// <summary>Undo unconfirmed point selection when map, candidate or layout changes. </summary>
    private void CloseSelectionMenu()
    {
        if (_selectionMenu != null) _selectionMenu.IsOpen = false;
    }

    /// <summary>The control size affects the screen projection. After adjusting the window, redraw and close the menu at the old location. </summary>
    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        CloseSelectionMenu();
        Refresh();
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        var position = e.GetPosition(this);
        var point = HitTest(position);

        if (point != null)
        {
            Cursor = Cursors.Hand;
            
            if (PointHoverCommand is IAsyncRelayCommand asyncCommand)
            {
                if (asyncCommand.CanExecute(point))
                {
                    _ = ExecuteAsyncRelayCommandSafe(asyncCommand, point);
                }
            }
            else if (PointHoverCommand?.CanExecute(point) == true)
            {
                PointHoverCommand.Execute(point);
            }
        }
        else
        {
            Cursor = Cursors.Arrow;
        }
    }

    /// <summary>
    /// Hit Test - Find where the point was clicked
    /// </summary>
    private MaskMapPoint? HitTest(Point position)
    {
        // The click radius uses fixed screen units to avoid expanding the hit range when the map is zoomed.
        var radius = Math.Min(MaskMapPointStatic.Width, MaskMapPointStatic.Height) / 2d - HitRadiusInset;
        foreach (var point in EnumeratePointsByStackingOrder(topFirst: true))
        {
            if (TryGetVisiblePointCenter(point, out var center) && (position - center).LengthSquared <= radius * radius)
                return point;
        }

        return null;
    }

    /// <summary>Draw and hit use the same visible range, including the icon exposed at the edge of the control. </summary>
    private bool TryGetVisiblePointCenter(MaskMapPoint point, out Point center)
    {
        // Expand the viewing area and avoid edge flickering.
        return TryGetPointCenterPosition(point, out center) &&
               center.X >= -MaskMapPointStatic.Width / 2d && center.X <= ActualWidth + MaskMapPointStatic.Width / 2d &&
               center.Y >= -MaskMapPointStatic.Height / 2d && center.Y <= ActualHeight + MaskMapPointStatic.Height / 2d;
    }

    /// <summary>After hitting, only points that overlap more than half of the circle clicked on the icon will be collected, and will not expand infinitely along adjacent points. </summary>
    internal IReadOnlyList<MaskMapPoint> GetPointsAt(double x, double y)
    {
        var point = HitTest(new Point(x, y));
        if (point == null) return Array.Empty<MaskMapPoint>();
        TryGetPointCenterPosition(point, out var center);
        var radius = Math.Min(MaskMapPointStatic.Width, MaskMapPointStatic.Height) / 2d - HitRadiusInset;
        var points = new List<MaskMapPoint> { point };
        foreach (var candidate in EnumeratePointsByStackingOrder(topFirst: true))
        {
            if (ReferenceEquals(candidate, point) || !TryGetVisiblePointCenter(candidate, out var other)) continue;
            var distance = (other - center).Length;
            if (distance >= radius * 2) continue;

            // The overlapping area of ​​two circles of equal radius: 2r²acos(d/2r) - d/2√(4r²-d²), with the area of ​​a single circle as the denominator.
            var overlap = 2 * radius * radius * Math.Acos(distance / (2 * radius)) -
                          distance / 2 * Math.Sqrt(4 * radius * radius - distance * distance);
            if (overlap > Math.PI * radius * radius / 2) points.Add(candidate);
        }
        return points;
    }

    #endregion

    #region 公共方法

    /// <summary>
    /// Update point data
    /// </summary>
    public void UpdatePoints(ObservableCollection<MaskMapPoint>? points)
    {
        CloseSelectionMenu();
        // Unsubscribe from old collection
        if (_points != null)
        {
            _points.CollectionChanged -= OnPointsCollectionChanged;
            foreach (var point in _points)
                UnsubscribePoint(point);
        }

        // Set up a new collection
        _points = points;

        // Subscribe to new collection
        if (_points != null)
        {
            _points.CollectionChanged += OnPointsCollectionChanged;
            foreach (var point in _points)
                SubscribePoint(point);
            
            _allPoints = _points.ToList();
        }
        else
        {
            _allPoints.Clear();
        }

        Refresh();
    }

    /// <summary>
    /// Update label data
    /// </summary>
    public void UpdateLabels(IEnumerable<MaskMapPointLabel>? labels)
    {
        CloseSelectionMenu();
        if (labels != null)
        {
            _labelMap = labels.ToDictionary(l => l.LabelId, l => l);
            _colorBrushCache.Clear(); // Clear color cache
        }
        else
        {
            _labelMap.Clear();
            _colorBrushCache.Clear();
        }

        Refresh();
    }

    /// <summary>
    /// Update visible area
    /// </summary>
    private void UpdateViewport(Rect newRect)
    {
        if (newRect.Equals(_viewportRect))
        {
            return;
        }
        _viewportRect = newRect;
        CloseSelectionMenu();
        Debug.WriteLine($"Viewport updated: {_viewportRect}");
        ViewportChanged?.Invoke(this, EventArgs.Empty);
        Refresh();
    }

    /// <summary>
    /// force redraw
    /// </summary>
    public void Refresh()
    {
        RenderPoints();
    }

    /// <summary>
    /// Get the point at a specified location
    /// </summary>
    public MaskMapPoint? GetPointAt(double x, double y)
    {
        return HitTest(new Point(x, y));
    }

    #endregion
}
