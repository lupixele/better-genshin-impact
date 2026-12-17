using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.ComponentModel;

namespace BetterGenshinImpact.View.Controls.Drawer;

public class CustomDrawer : ContentControl
{
    #region 依赖属性

    public static readonly DependencyProperty IsOpenProperty =
        DependencyProperty.Register(nameof(IsOpen), typeof(bool), typeof(CustomDrawer),
            new PropertyMetadata(false, OnIsOpenChanged));

    public static readonly DependencyProperty DrawerPositionProperty =
        DependencyProperty.Register(nameof(DrawerPosition), typeof(DrawerPosition), typeof(CustomDrawer),
            new PropertyMetadata(DrawerPosition.Right, OnDrawerPositionChanged));

    public static readonly DependencyProperty OpenWidthProperty =
        DependencyProperty.Register(nameof(OpenWidth), typeof(double), typeof(CustomDrawer),
            new PropertyMetadata(400.0));

    public static readonly DependencyProperty OpenHeightProperty =
        DependencyProperty.Register(nameof(OpenHeight), typeof(double), typeof(CustomDrawer),
            new PropertyMetadata(300.0));

    public static readonly DependencyProperty AnimationDurationProperty =
        DependencyProperty.Register(nameof(AnimationDuration), typeof(TimeSpan), typeof(CustomDrawer),
            new PropertyMetadata(TimeSpan.FromMilliseconds(200)));

    public static readonly DependencyProperty BackgroundOpacityProperty =
        DependencyProperty.Register(nameof(BackgroundOpacity), typeof(double), typeof(CustomDrawer),
            new PropertyMetadata(0.6));

    public static readonly DependencyProperty DrawerBackgroundProperty =
        DependencyProperty.Register(nameof(DrawerBackground), typeof(Brush), typeof(CustomDrawer),
            new PropertyMetadata(Brushes.Black));

    #endregion

    #region 事件

    /// <summary>
    /// Event triggered after the drawer is opened
    /// </summary>
    public event EventHandler Opened;

    /// <summary>
    /// Event triggered before the drawer is closed, which can cancel the closing operation
    /// </summary>
    public event CancelEventHandler Closing;

    /// <summary>
    /// Raises the Opened event
    /// </summary>
    protected virtual void OnOpened()
    {
        Opened?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Raises the Closing event
    /// </summary>
    /// <returns>Returns true if the shutdown is cancelled; otherwise returns false</returns>
    protected virtual bool OnClosing()
    {
        if (Closing != null)
        {
            CancelEventArgs args = new CancelEventArgs();
            Closing(this, args);
            return args.Cancel;
        }
        return false;
    }

    #endregion

    #region 属性

    public bool IsOpen
    {
        get => (bool)GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    public DrawerPosition DrawerPosition
    {
        get => (DrawerPosition)GetValue(DrawerPositionProperty);
        set => SetValue(DrawerPositionProperty, value);
    }

    public double OpenWidth
    {
        get => (double)GetValue(OpenWidthProperty);
        set => SetValue(OpenWidthProperty, value);
    }

    public double OpenHeight
    {
        get => (double)GetValue(OpenHeightProperty);
        set => SetValue(OpenHeightProperty, value);
    }

    public TimeSpan AnimationDuration
    {
        get => (TimeSpan)GetValue(AnimationDurationProperty);
        set => SetValue(AnimationDurationProperty, value);
    }

    public double BackgroundOpacity
    {
        get => (double)GetValue(BackgroundOpacityProperty);
        set => SetValue(BackgroundOpacityProperty, value);
    }

    public Brush DrawerBackground
    {
        get => (Brush)GetValue(DrawerBackgroundProperty);
        set => SetValue(DrawerBackgroundProperty, value);
    }

    #endregion

    private Border _backgroundOverlay;
    private Border _drawerContainer;
    private Grid _mainGrid;

    static CustomDrawer()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(CustomDrawer),
            new FrameworkPropertyMetadata(typeof(CustomDrawer)));
    }

    public CustomDrawer()
    {
        this.Loaded += CustomDrawer_Loaded;
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        _mainGrid = GetTemplateChild("PART_MainGrid") as Grid;
        _backgroundOverlay = GetTemplateChild("PART_BackgroundOverlay") as Border;
        _drawerContainer = GetTemplateChild("PART_DrawerContainer") as Border;

        if (_backgroundOverlay != null)
        {
            _backgroundOverlay.MouseDown += BackgroundOverlay_MouseDown;
        }

        UpdateDrawerPosition();
        UpdateOpenState(false);
    }

    private void CustomDrawer_Loaded(object sender, RoutedEventArgs e)
    {
        UpdateOpenState(false);
    }

    private void BackgroundOverlay_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        CloseDrawer();
    }

    private static void OnIsOpenChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is CustomDrawer drawer)
        {
            bool newValue = (bool)e.NewValue;
            bool oldValue = (bool)e.OldValue;

            // If it is from open to closed state, the pre-close event needs to be triggered.
            if (oldValue && !newValue)
            {
                bool cancel = drawer.OnClosing();
                if (cancel)
                {
                    // If the shutdown is cancelled, restore IsOpen to true
                    drawer.IsOpen = true;
                    return;
                }
            }

            // Update drawer state (animation)
            drawer.UpdateOpenState(true);

        }
    }

    private static void OnDrawerPositionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is CustomDrawer drawer)
        {
            drawer.UpdateDrawerPosition();
            drawer.UpdateOpenState(false);
        }
    }

    private void UpdateDrawerPosition()
    {
        if (_drawerContainer == null) return;

        switch (DrawerPosition)
        {
            case DrawerPosition.Left:
                _drawerContainer.HorizontalAlignment = HorizontalAlignment.Left;
                _drawerContainer.VerticalAlignment = VerticalAlignment.Stretch;
                _drawerContainer.Width = OpenWidth;
                _drawerContainer.Height = double.NaN;
                break;
            case DrawerPosition.Right:
                _drawerContainer.HorizontalAlignment = HorizontalAlignment.Right;
                _drawerContainer.VerticalAlignment = VerticalAlignment.Stretch;
                _drawerContainer.Width = OpenWidth;
                _drawerContainer.Height = double.NaN;
                break;
            case DrawerPosition.Top:
                _drawerContainer.HorizontalAlignment = HorizontalAlignment.Stretch;
                _drawerContainer.VerticalAlignment = VerticalAlignment.Top;
                _drawerContainer.Width = double.NaN;
                _drawerContainer.Height = OpenHeight;
                break;
            case DrawerPosition.Bottom:
                _drawerContainer.HorizontalAlignment = HorizontalAlignment.Stretch;
                _drawerContainer.VerticalAlignment = VerticalAlignment.Bottom;
                _drawerContainer.Width = double.NaN;
                _drawerContainer.Height = OpenHeight;
                break;
        }
    }

    private void UpdateOpenState(bool animate)
    {
        if (_drawerContainer == null || _backgroundOverlay == null) return;

        _backgroundOverlay.IsHitTestVisible = IsOpen;
        
        _drawerContainer.Opacity = 1;

        if (IsOpen)
        {
            Visibility = Visibility.Visible;
        }
        
        // Reapply width and height every time the state is updated
        switch (DrawerPosition)
        {
            case DrawerPosition.Left:
            case DrawerPosition.Right:
                _drawerContainer.Width = OpenWidth;
                _drawerContainer.Height = double.NaN;
                break;
            case DrawerPosition.Top:
            case DrawerPosition.Bottom:
                _drawerContainer.Width = double.NaN;
                _drawerContainer.Height = OpenHeight;
                break;
        }

        if (animate)
        {
            // Animated background mask
            DoubleAnimation backgroundAnimation = new DoubleAnimation
            {
                To = IsOpen ? BackgroundOpacity : 0,
                Duration = AnimationDuration
            };
            _backgroundOverlay.BeginAnimation(OpacityProperty, backgroundAnimation);

            // Make sure RenderTransform is set
            if (_drawerContainer.RenderTransform == null || !(_drawerContainer.RenderTransform is TranslateTransform))
            {
                _drawerContainer.RenderTransform = new TranslateTransform();
            }

            TranslateTransform transform = (TranslateTransform)_drawerContainer.RenderTransform;

            // animated drawer
            DoubleAnimation drawerAnimation = new DoubleAnimation
            {
                Duration = AnimationDuration,
                // Flexible animation effect
                // EasingFunction = IsOpen 
                //     ? new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.3 }
                //     : new ExponentialEase { EasingMode = EasingMode.EaseIn, Exponent = 6 }
            };

            // If it is an opening operation, the Opened event is triggered when the animation is completed.
            if (IsOpen)
            {
                drawerAnimation.Completed += (s, e) => OnOpened();
            }

            switch (DrawerPosition)
            {
                case DrawerPosition.Left:
                    // When opening, first set the initial position
                    if (IsOpen)
                    {
                        transform.X = -OpenWidth;
                    }

                    drawerAnimation.To = IsOpen ? 0 : -OpenWidth;
                    transform.BeginAnimation(TranslateTransform.XProperty, drawerAnimation);
                    break;
                case DrawerPosition.Right:
                    // When opening, first set the initial position
                    if (IsOpen)
                    {
                        transform.X = OpenWidth;
                    }

                    drawerAnimation.To = IsOpen ? 0 : OpenWidth;
                    transform.BeginAnimation(TranslateTransform.XProperty, drawerAnimation);
                    break;
                case DrawerPosition.Top:
                    // When opening, first set the initial position
                    if (IsOpen)
                    {
                        transform.Y = -OpenHeight;
                    }

                    drawerAnimation.To = IsOpen ? 0 : -OpenHeight;
                    transform.BeginAnimation(TranslateTransform.YProperty, drawerAnimation);
                    break;
                case DrawerPosition.Bottom:
                    // When opening, first set the initial position
                    if (IsOpen)
                    {
                        transform.Y = OpenHeight;
                    }

                    drawerAnimation.To = IsOpen ? 0 : OpenHeight;
                    transform.BeginAnimation(TranslateTransform.YProperty, drawerAnimation);
                    break;
            }

            if (!IsOpen)
            {
                drawerAnimation.Completed += (s, e) =>
                {
                    if (!IsOpen)
                    {
                        Visibility = Visibility.Collapsed;
                    }
                };
            }
        }
        else
        {
            // Set directly without animation
            _backgroundOverlay.Opacity = IsOpen ? BackgroundOpacity : 0;

            TranslateTransform transform = new TranslateTransform();
            _drawerContainer.RenderTransform = transform;

            switch (DrawerPosition)
            {
                case DrawerPosition.Left:
                    transform.X = IsOpen ? 0 : -OpenWidth;
                    break;
                case DrawerPosition.Right:
                    transform.X = IsOpen ? 0 : OpenWidth;
                    break;
                case DrawerPosition.Top:
                    transform.Y = IsOpen ? 0 : -OpenHeight;
                    break;
                case DrawerPosition.Bottom:
                    transform.Y = IsOpen ? 0 : OpenHeight;
                    break;
            }

            Visibility = IsOpen ? Visibility.Visible : Visibility.Collapsed;
            
            // If it is in non-animation mode and is opening, the Opened event is triggered immediately
            if (IsOpen)
            {
                OnOpened();
            }
        }
    }

    /// <summary>
    /// The method of closing the drawer will trigger the Closing event and may be canceled
    /// </summary>
    /// <returns>Returns true if closed successfully, returns false</returns> if canceled
    public bool CloseDrawer()
    {
        if (!IsOpen)
            return true;

        if (OnClosing())
            return false;

        IsOpen = false;
        return true;
    }
}

public enum DrawerPosition
{
    Left,
    Right,
    Top,
    Bottom
}