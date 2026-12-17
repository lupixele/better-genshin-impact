using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.Common;
using Fischless.GameCapture;
using System;
using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BetterGenshinImpact.Helpers.Extensions;
using BetterGenshinImpact.Service;
using Wpf.Ui.Violeta.Controls;
using Size = OpenCvSharp.Size;

namespace BetterGenshinImpact.View;

public partial class CaptureTestWindow
{
    private IGameCapture? _capture;
    private Size _cacheSize;

    private long _captureTime;
    private long _transferTime;
    private long _captureCount;

    public CaptureTestWindow()
    {
        _captureTime = 0;
        _transferTime = 0;
        _captureCount = 0;
        InitializeComponent();
        Closed += (sender, args) =>
        {
            CompositionTarget.Rendering -= Loop;
            _capture?.Stop();

            Debug.WriteLine("Average screenshot time:" + _captureTime * 1.0 / _captureCount);
            Debug.WriteLine("Average conversion time:" + _transferTime * 1.0 / _captureCount);
            Debug.WriteLine("Average total time:" + (_captureTime + _transferTime) * 1.0 / _captureCount);
        };
    }

    public void StartCapture(IntPtr hWnd, CaptureModes captureMode)
    {
        if (hWnd == IntPtr.Zero)
        {
            Toast.Warning("Please select a window");
            return;
        }

        // The test window is directly new by the caller, there is no injection entry, and the configuration root is temporarily read (see task-context-removal.md Section 5)
        // When the screenshot method is BitBlt, the window optimization of Genshin Impact is turned off, and it will only take effect on the next launch of the game.
        WindowedOptimizationRegistryHelper.DisableIfEnabled(ConfigService.Config!, TaskControl.Logger,
            SystemControl.GetProcessImagePath(hWnd));

        _capture = GameCaptureFactory.Create(captureMode);
        //_capture.IsClientEnabled = true;
        _capture.Start(hWnd);

        CompositionTarget.Rendering += Loop;
    }

    private void Loop(object? sender, EventArgs e)
    {
        var sw = new Stopwatch();
        sw.Start();
        using var captureFrame = _capture?.Capture();
        var mat = captureFrame?.Frame;
        sw.Stop();
        Debug.WriteLine("Time taken to take a screenshot:" + sw.ElapsedMilliseconds);
        _captureTime += sw.ElapsedMilliseconds;

        if (mat != null)
        {
            Debug.WriteLine($"Bitmap:{mat.Width}x{mat.Height}");
            _captureCount++;
            sw.Reset();
            sw.Start();
            if (_cacheSize != mat.Size())
            {
                DisplayCaptureResultImage.Source = mat.ToWriteableBitmap();
                _cacheSize = mat.Size();
            }
            else
            {
                mat.UpdateWriteableBitmap((WriteableBitmap)DisplayCaptureResultImage.Source);
            }
            sw.Stop();
            Debug.WriteLine("Conversion time:" + sw.ElapsedMilliseconds);
            _transferTime += sw.ElapsedMilliseconds;
        }
        else
        {
            Debug.WriteLine("Screenshot failed");
        }
    }
}
