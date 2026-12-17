using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Xaml.Behaviors;
using Vanara.PInvoke;

namespace BetterGenshinImpact.View.Behavior;

/// <summary>
/// Window that the mouse penetrates does not receive mouse events. When enabled, it polls the cursor position and reports whether the visible mouse pointer is on the window.
/// When the game hides the pointer (such as the 3D perspective of Genshin Impact), it is regarded as not being on the window to avoid being accidentally triggered by the pointer locked in the center of the screen.
/// </summary>
public sealed class CursorInsideWindowBehavior : Behavior<Window>
{
    /// <summary>
    /// Polling interval
    /// </summary>
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(80);

    /// <summary>
    /// Whether to enable polling
    /// </summary>
    public static readonly DependencyProperty IsActiveProperty =
        DependencyProperty.Register(nameof(IsActive), typeof(bool), typeof(CursorInsideWindowBehavior),
            new PropertyMetadata(false, OnIsActiveChanged));

    /// <summary>
    /// Whether the visible mouse pointer is over the window (output)
    /// </summary>
    public static readonly DependencyProperty IsCursorInsideProperty =
        DependencyProperty.Register(nameof(IsCursorInside), typeof(bool), typeof(CursorInsideWindowBehavior),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    /// <summary>
    /// Poll timer
    /// </summary>
    private DispatcherTimer? _timer;

    /// <summary>
    /// Whether to enable polling
    /// </summary>
    public bool IsActive
    {
        get => (bool)GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    /// <summary>
    /// Whether the visible mouse pointer is over the window
    /// </summary>
    public bool IsCursorInside
    {
        get => (bool)GetValue(IsCursorInsideProperty);
        set => SetValue(IsCursorInsideProperty, value);
    }

    /// <inheritdoc />
    protected override void OnAttached()
    {
        base.OnAttached();
        _timer = new DispatcherTimer(PollInterval, DispatcherPriority.Background, OnTick, AssociatedObject.Dispatcher);
        _timer.Stop();
        UpdateTimer();
    }

    /// <inheritdoc />
    protected override void OnDetaching()
    {
        _timer?.Stop();
        _timer = null;
        base.OnDetaching();
    }

    /// <summary>
    /// Enable start-stop polling on status change
    /// </summary>
    private static void OnIsActiveChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        ((CursorInsideWindowBehavior)d).UpdateTimer();
    }

    /// <summary>
    /// Start and stop polling according to the enabled status. When stopped, the report is not on the window.
    /// </summary>
    private void UpdateTimer()
    {
        if (_timer is null)
        {
            return;
        }

        if (IsActive)
        {
            _timer.Start();
            return;
        }

        _timer.Stop();
        if (IsCursorInside)
        {
            IsCursorInside = false;
        }
    }

    /// <summary>
    /// Checks if the cursor is visible and within the window rectangle
    /// </summary>
    private void OnTick(object? sender, EventArgs e)
    {
        var inside = false;
        var hWnd = AssociatedObject is null ? IntPtr.Zero : new WindowInteropHelper(AssociatedObject).Handle;
        if (hWnd != IntPtr.Zero && AssociatedObject!.IsVisible && User32.GetWindowRect(hWnd, out var rect))
        {
            var info = new User32.CURSORINFO { cbSize = (uint)Marshal.SizeOf<User32.CURSORINFO>() };
            if (User32.GetCursorInfo(ref info) && info.flags.HasFlag(User32.CursorState.CURSOR_SHOWING))
            {
                var point = info.ptScreenPos;
                inside = point.X >= rect.Left && point.X < rect.Right && point.Y >= rect.Top && point.Y < rect.Bottom;
            }
        }

        if (inside != IsCursorInside)
        {
            IsCursorInside = inside;
        }
    }
}
