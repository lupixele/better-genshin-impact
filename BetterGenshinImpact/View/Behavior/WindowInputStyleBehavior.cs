using System;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Xaml.Behaviors;
using Vanara.PInvoke;

namespace BetterGenshinImpact.View.Behavior;

/// <summary>
/// Switch the input-related extended styles of the window according to the binding value: mouse penetration (WS_EX_TRANSPARENT), no focus (WS_EX_NOACTIVATE),
/// Does not appear in Alt+Tab(WS_EX_TOOLWINDOW).
/// Layered windows for AllowsTransparency: Do not change WS_EX_LAYERED to avoid losing drawing of layered windows
/// </summary>
public sealed class WindowInputStyleBehavior : Behavior<Window>
{
    /// <summary>
    /// Whether the mouse penetrates
    /// </summary>
    public static readonly DependencyProperty IsClickThroughProperty =
        DependencyProperty.Register(nameof(IsClickThrough), typeof(bool), typeof(WindowInputStyleBehavior),
            new PropertyMetadata(false, OnStyleChanged));

    /// <summary>
    /// Whether to allow focus
    /// </summary>
    public static readonly DependencyProperty IsActivatableProperty =
        DependencyProperty.Register(nameof(IsActivatable), typeof(bool), typeof(WindowInputStyleBehavior),
            new PropertyMetadata(false, OnStyleChanged));

    /// <summary>
    /// Whether it does not appear in Alt+Tab and taskbar
    /// </summary>
    public static readonly DependencyProperty HideFromAltTabProperty =
        DependencyProperty.Register(nameof(HideFromAltTab), typeof(bool), typeof(WindowInputStyleBehavior),
            new PropertyMetadata(true, OnStyleChanged));

    /// <summary>
    /// Whether the mouse penetrates
    /// </summary>
    public bool IsClickThrough
    {
        get => (bool)GetValue(IsClickThroughProperty);
        set => SetValue(IsClickThroughProperty, value);
    }

    /// <summary>
    /// Whether to allow focus
    /// </summary>
    public bool IsActivatable
    {
        get => (bool)GetValue(IsActivatableProperty);
        set => SetValue(IsActivatableProperty, value);
    }

    /// <summary>
    /// Whether it does not appear in Alt+Tab and taskbar
    /// </summary>
    public bool HideFromAltTab
    {
        get => (bool)GetValue(HideFromAltTabProperty);
        set => SetValue(HideFromAltTabProperty, value);
    }

    /// <inheritdoc />
    protected override void OnAttached()
    {
        base.OnAttached();
        AssociatedObject.SourceInitialized += OnWindowReady;
        AssociatedObject.Loaded += OnWindowReady;
        Apply();
    }

    /// <inheritdoc />
    protected override void OnDetaching()
    {
        AssociatedObject.SourceInitialized -= OnWindowReady;
        AssociatedObject.Loaded -= OnWindowReady;
        base.OnDetaching();
    }

    /// <summary>
    /// Reapply styles when any attribute changes
    /// </summary>
    private static void OnStyleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        ((WindowInputStyleBehavior)d).Apply();
    }

    /// <summary>
    /// Apply styles after window handle is created or loaded
    /// </summary>
    private void OnWindowReady(object? sender, EventArgs e)
    {
        Apply();
    }

    /// <summary>
    /// Set extended style by current attribute
    /// </summary>
    private void Apply()
    {
        if (AssociatedObject == null)
        {
            return;
        }

        var hWnd = new WindowInteropHelper(AssociatedObject).Handle;
        if (hWnd == IntPtr.Zero)
        {
            return;
        }

        var style = User32.GetWindowLong(hWnd, User32.WindowLongFlags.GWL_EXSTYLE);
        var newStyle = Set(style, (int)User32.WindowStylesEx.WS_EX_TRANSPARENT, IsClickThrough);
        newStyle = Set(newStyle, (int)User32.WindowStylesEx.WS_EX_NOACTIVATE, !IsActivatable);
        newStyle = Set(newStyle, (int)User32.WindowStylesEx.WS_EX_TOOLWINDOW, HideFromAltTab);
        if (newStyle != style)
        {
            _ = User32.SetWindowLong(hWnd, User32.WindowLongFlags.GWL_EXSTYLE, newStyle);
        }
    }

    /// <summary>
    /// Set or clear style bits
    /// </summary>
    private static int Set(int style, int flag, bool enabled) => enabled ? style | flag : style & ~flag;
}
