using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.View.Windows;
using OpenCvSharp;
using System;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.AutoSkip;
using BetterGenshinImpact.GameTask.Runtime;

namespace BetterGenshinImpact.Service;

public static class PictureInPictureService
{
    private static PictureInPictureWindow? _window;
    private static bool _manualClosed;

    public static bool IsManuallyClosed => _manualClosed;

    public static void Update(Mat frame)
    {
        if (_manualClosed || !IsWindowAllowed())
        {
            return;
        }

        Mat? copy = null;
        // Static services do not have a creator that can pass parameters and temporarily read the configuration root (see section 5 of task-context-removal.md)
        if (ConfigService.Config!.AutoSkipConfig.PictureInPictureSourceType == nameof(PictureSourceType.TriggerDispatcher))
        {
            copy = frame.Clone();
        }
        UIDispatcherHelper.BeginInvoke(() =>
        {
            EnsureWindow();
            if (_window == null)
            {
                copy?.Dispose();
                return;
            }

            if (!_window.IsVisible)
            {
                _window.Show();
            }

            _window.SetFrame(copy);
        });
    }

    public static void Hide(bool resetManual = false)
    {
        UIDispatcherHelper.BeginInvoke(() =>
        {
            if (resetManual)
            {
                _manualClosed = false;
            }

            if (_window != null && _window.IsVisible)
            {
                _window.Hide();
            }
        });
    }

    public static void ResetManualClose()
    {
        _manualClosed = false;
    }

    private static void EnsureWindow()
    {
        if (_window != null || !IsWindowAllowed())
        {
            return;
        }

        _window = new PictureInPictureWindow();
        _window.ClosedByUser += () =>
        {
            _manualClosed = true;
        };
        _window.Closed += (_, _) =>
        {
            _window = null;
        };
    }

    /// <summary>
    /// Yuanyuanshen WebView2 sub-instances only display previews in the main interface Banner, and are prohibited from creating independent picture-in-picture windows.
    /// </summary>
    private static bool IsWindowAllowed()
    {
        return App.GetService<GameRuntimeService>()?.Kind != GameRuntimeKind.WebPage;
    }
}
