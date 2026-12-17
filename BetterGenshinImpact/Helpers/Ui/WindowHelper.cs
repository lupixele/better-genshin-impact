using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Media;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.Service;
using Wpf.Ui.Controls;
using BetterGenshinImpact.Platform.Wine;

namespace BetterGenshinImpact.Helpers.Ui;

public class WindowHelper
{
    private const uint DesktopCompositionDisabledHResult = 0x80263001;

    public static void TryApplySystemBackdrop(System.Windows.Window window)
    {
        // Static methods that have no creator can pass parameters and temporarily read the configuration root (see section 5 of task-context-removal.md)
        var themeType = ConfigService.Config!.CommonConfig.CurrentThemeType;

        // Wine platform adaptation
        if (WinePlatformAddon.IsRunningOnWine)
        {
            try
            {
                ApplyThemeToWindow(window, themeType);
            }
            catch
            {
                Debug.WriteLine($"Failed to apply theme in Wine");
            }
        }
        else
        {
            ApplyThemeToWindow(window, themeType);
        }
    }

    /// <summary>
    /// Apply themes to specified windows based on theme type
    /// </summary>
    /// <param name="window">The window to which the theme is to be applied</param>
    /// <param name="themeType">Topic Type</param>
    public static void ApplyThemeToWindow(System.Windows.Window window, ThemeType themeType)
    {
        try
        {
            ApplyThemeCore(window, themeType);
        }
        catch (COMException ex) when ((uint)ex.HResult == DesktopCompositionDisabledHResult)
        {
            ApplyFallbackTheme(window, themeType);
        }
        catch
        {
            ApplyFallbackTheme(window, themeType);
        }
    }

    private static void ApplyThemeCore(System.Windows.Window window, ThemeType themeType)
    {
        switch (themeType)
        {
            case ThemeType.DarkNone:
                window.Background = new SolidColorBrush(Color.FromArgb(255, 32, 32, 32));
                WindowBackdrop.ApplyBackdrop(window, WindowBackdropType.None);
                break;

            case ThemeType.LightNone:
                window.Background = new SolidColorBrush(Color.FromArgb(255, 243, 243, 243));
                WindowBackdrop.ApplyBackdrop(window, WindowBackdropType.None);
                break;

            case ThemeType.DarkMica:
                window.Background = new SolidColorBrush(Colors.Transparent);
                WindowBackdrop.ApplyBackdrop(window, WindowBackdropType.Mica);
                break;

            case ThemeType.LightMica:
                window.Background = new SolidColorBrush(Colors.Transparent);
                WindowBackdrop.ApplyBackdrop(window, WindowBackdropType.Mica);
                break;

            case ThemeType.DarkAcrylic:
                window.Background = new SolidColorBrush(Color.FromArgb(100, 0, 0, 0));
                WindowBackdrop.ApplyBackdrop(window, WindowBackdropType.Acrylic);
                break;

            case ThemeType.LightAcrylic:
                window.Background = new SolidColorBrush(Color.FromArgb(100, 255, 255, 255));
                WindowBackdrop.ApplyBackdrop(window, WindowBackdropType.Acrylic);
                break;

            default:
                window.Background = new SolidColorBrush(Colors.Transparent);
                WindowBackdrop.ApplyBackdrop(window, WindowBackdropType.Mica);
                break;
        }
    }

    private static void ApplyFallbackTheme(System.Windows.Window window, ThemeType themeType)
    {
        window.Background = new SolidColorBrush(GetFallbackBackgroundColor(themeType));
        WindowBackdrop.ApplyBackdrop(window, WindowBackdropType.None);
    }

    private static Color GetFallbackBackgroundColor(ThemeType themeType)
    {
        return themeType switch
        {
            ThemeType.LightNone => Color.FromArgb(255, 243, 243, 243),
            ThemeType.LightMica => Color.FromArgb(255, 243, 243, 243),
            ThemeType.LightAcrylic => Color.FromArgb(255, 243, 243, 243),
            _ => Color.FromArgb(255, 32, 32, 32)
        };
    }

    /// <summary>
    /// Centered by the currently visible area of ​​the parent window. If it has not yet been loaded, it will be executed after Loaded.
    /// </summary>
    public static void CenterOnVisibleOwner(System.Windows.Window window)
    {
        if (!window.IsLoaded)
        {
            window.Loaded += (_, _) => CenterOnVisibleOwner(window);
            return;
        }

        var owner = window.Owner ?? System.Windows.Application.Current?.MainWindow;
        if (owner is null || !owner.IsVisible || owner.WindowState == System.Windows.WindowState.Minimized)
        {
            return;
        }

        if (System.Windows.PresentationSource.FromVisual(owner)?.CompositionTarget is not { } ct)
        {
            return;
        }

        var origin = ct.TransformFromDevice.Transform(owner.PointToScreen(default));
        window.Left = origin.X + (owner.ActualWidth - window.ActualWidth) / 2;
        window.Top = origin.Y + (owner.ActualHeight - window.ActualHeight) / 2;
    }
}