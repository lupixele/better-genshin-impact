using Microsoft.Extensions.Logging;
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Vanara.PInvoke;

namespace BetterGenshinImpact.View.Controls;

internal sealed class TrayIcon : IDisposable
{
    private const uint IconId = 1;
    private const int CallbackMessage = (int)User32.WindowMessage.WM_APP + 1;
    private const int MaxRegistrationRetries = 8;

    private readonly ILogger<TrayIcon> _logger = App.GetLogger<TrayIcon>();
    private readonly ContextMenu _menu;
    private readonly Action _onLeftDoubleClick;
    private readonly HwndSource _messageWindow;
    private NotifyIconData _iconData;
    private nint _iconHandle;
    private readonly uint _taskbarCreatedMessage;
    private readonly DispatcherTimer _registrationTimer;
    private int _registrationRetriesRemaining;
    private bool _disposed;

    /// <param name="menu">The menu that opens when you right-click the tray icon</param>
    /// <param name="onLeftDoubleClick">Callback when double-clicking the tray icon</param>
    /// <param name="icon">The tray icon changes with the instance identity under multiple instances, and then updates </param> through <see cref="Update"/>
    /// <param name="tooltip">Tray prompt text</param>
    public TrayIcon(ContextMenu menu, Action onLeftDoubleClick, ImageSource icon, string tooltip)
    {
        _menu = menu;
        _onLeftDoubleClick = onLeftDoubleClick;
        _iconHandle = CreateIconHandle(icon);

        // TaskbarCreated is broadcast to the top-level window. The main window still needs to receive this message after it is retracted into the tray.
        _messageWindow = new HwndSource(new HwndSourceParameters("BetterGI Tray Icon")
        {
            WindowStyle = unchecked((int)User32.WindowStyles.WS_POPUP),
            ExtendedWindowStyle = (int)User32.WindowStylesEx.WS_EX_TOOLWINDOW,
        });
        _iconData = new NotifyIconData
        {
            Size = (uint)Marshal.SizeOf<NotifyIconData>(),
            Window = _messageWindow.Handle,
            Id = IconId,
            Flags = NotifyIconFlags.Message | NotifyIconFlags.Icon | NotifyIconFlags.Tip,
            CallbackMessage = CallbackMessage,
            Icon = _iconHandle,
            Tip = TrimTooltip(tooltip),
        };

        _taskbarCreatedMessage = User32.RegisterWindowMessage("TaskbarCreated");
        var filter = new User32.CHANGEFILTERSTRUCT { cbSize = (uint)Marshal.SizeOf<User32.CHANGEFILTERSTRUCT>() };
        // BetterGI runs with administrator privileges, allowing only Explorer's taskbar rebuild messages to pass this window's UIPI filter.
        if (_taskbarCreatedMessage == 0 || !User32.ChangeWindowMessageFilterEx(
                _messageWindow.Handle, _taskbarCreatedMessage, User32.MessageFilterExAction.MSGFLT_ALLOW, ref filter))
        {
            _logger.LogWarning("Unable to enable TaskbarCreated message for tray window, Win32 error code {Error}", Marshal.GetLastWin32Error());
        }

        _registrationTimer = new DispatcherTimer(DispatcherPriority.Background, _messageWindow.Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(500),
        };
        _registrationTimer.Tick += OnRegistrationTick;
        _messageWindow.AddHook(WindowProc);
        if (!TryRegisterIcon())
        {
            ScheduleRegistration();
        }
    }

    /// <summary>
    /// Update tray icon and tooltip text. Must be called on the UI thread.
    /// </summary>
    public void Update(ImageSource icon, string tooltip)
    {
        if (_disposed)
        {
            return;
        }

        var oldIconHandle = _iconHandle;
        _iconHandle = CreateIconHandle(icon);
        _iconData.Icon = _iconHandle;
        _iconData.Tip = TrimTooltip(tooltip);
        if (!Shell_NotifyIconW(NotifyIconCommand.Modify, in _iconData))
        {
            // When the taskbar is not ready, it is handed over to the retry logic to re-register.
            ScheduleRegistration();
        }

        DestroyIconHandle(oldIconHandle);
    }

    private nint WindowProc(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (_taskbarCreatedMessage != 0 && message == _taskbarCreatedMessage)
        {
            // After the taskbar is initialized, re-register using the original window and icon IDs.
            ScheduleRegistration();
        }
        else if (message == CallbackMessage && wParam == IconId)
        {
            switch ((User32.WindowMessage)(uint)lParam)
            {
                case User32.WindowMessage.WM_LBUTTONDBLCLK:
                    _onLeftDoubleClick();
                    break;
                case User32.WindowMessage.WM_RBUTTONDOWN:
                    _ = User32.SetForegroundWindow(hwnd);
                    _menu.UpdateDefaultStyle();
                    _menu.IsOpen = true;
                    break;
            }

            handled = true;
        }

        return 0;
    }

    private void ScheduleRegistration()
    {
        _registrationRetriesRemaining = MaxRegistrationRetries;
        _registrationTimer.Start();
    }

    private bool TryRegisterIcon()
    {
        // The taskbar may also broadcast messages when the DPI changes, in which case updating existing icons is enough.
        return Shell_NotifyIconW(NotifyIconCommand.Modify, in _iconData)
               || Shell_NotifyIconW(NotifyIconCommand.Add, in _iconData);
    }

    private void OnRegistrationTick(object? sender, EventArgs e)
    {
        if (TryRegisterIcon())
        {
            _registrationTimer.Stop();
        }
        else if (--_registrationRetriesRemaining == 0)
        {
            _registrationTimer.Stop();
            _logger.LogWarning("Taskbar is not accepting tray icon registration");
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _registrationTimer.Stop();
        _registrationTimer.Tick -= OnRegistrationTick;
        _messageWindow.RemoveHook(WindowProc);
        _menu.IsOpen = false;
        _ = Shell_NotifyIconW(NotifyIconCommand.Delete, in _iconData);
        _messageWindow.Dispose();
        DestroyIconHandle(_iconHandle);
        _iconHandle = 0;
    }

    /// <summary>
    /// Render WPF images into HICONs with system small icon size. The caller is responsible for releasing with <see cref="DestroyIconHandle"/>.
    /// </summary>
    private static nint CreateIconHandle(ImageSource source)
    {
        var size = System.Windows.Forms.SystemInformation.SmallIconSize;
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var drawingContext = visual.RenderOpen())
        {
            drawingContext.DrawImage(source, new Rect(0d, 0d, size.Width, size.Height));
        }

        var bitmap = new RenderTargetBitmap(size.Width, size.Height, 96d, 96d, PixelFormats.Pbgra32);
        bitmap.Render(visual);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        stream.Position = 0;
        using var drawingBitmap = new System.Drawing.Bitmap(stream);
        return drawingBitmap.GetHicon();
    }

    private static void DestroyIconHandle(nint iconHandle)
    {
        if (iconHandle != 0)
        {
            _ = DestroyIcon(iconHandle);
        }
    }

    /// <summary>
    /// NOTIFYICONDATA.szTip can be up to 128 characters (including the trailing \0).
    /// </summary>
    private static string TrimTooltip(string tooltip)
    {
        return tooltip.Length > 127 ? tooltip[..127] : tooltip;
    }

    private enum NotifyIconCommand : uint
    {
        Add = 0,
        Modify = 1,
        Delete = 2,
    }

    [Flags]
    private enum NotifyIconFlags : uint
    {
        Message = 1,
        Icon = 2,
        Tip = 4,
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint Size;
        public nint Window;
        public uint Id;
        public NotifyIconFlags Flags;
        public int CallbackMessage;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State;
        public uint StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string? Info;
        public uint TimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string? InfoTitle;
        public uint InfoFlags;
        public Guid Guid;
        public nint BalloonIcon;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(nint iconHandle);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIconW(NotifyIconCommand command, in NotifyIconData data);
}
