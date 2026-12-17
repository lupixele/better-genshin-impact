using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Input;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.Helpers;
using Vanara.PInvoke;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.AutoMusicGame;

/// <summary>
/// Automatic music game: press the key position to pick up the color and play automatically until canceled
/// </summary>
[SoloTaskInfo(TaskId, "Automatic audio game", Group = "mini games", Order = 520, Scopes = SoloTaskScopes.Standalone,
    WaitForMainUi = false)]
public class AutoMusicGameTask : ISoloTask<AutoMusicGameParam, NoData>
{
    /// <summary>
    /// Stable task ID
    /// </summary>
    public const string TaskId = "auto_music_game";

    /// <summary>
    /// The running environment used in this run: only use it for screenshots, window handles and screen information.
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Configuration root, passed in by the creator
    /// </summary>
    private readonly AllConfig _config;

    /// <summary>
    /// The task parameters for this run are assigned at the beginning of <see cref="RunAsync"/>
    /// </summary>
    private AutoMusicGameParam _taskParam = null!;

    /// <summary>
    /// Create automatic audio game tasks
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    /// <param name="config">Configure root </param>
    public AutoMusicGameTask(GameRuntime runtime, AllConfig config)
    {
        _runtime = runtime;
        _config = config;
        _hWnd = runtime.Window.Handle;
    }


    // private readonly ConcurrentDictionary<User32.VK, int> _keyX = new()
    // {
    //     [User32.VK.VK_A] = 417,
    //     [User32.VK.VK_S] = 632,
    //     [User32.VK.VK_D] = 846,
    //     [User32.VK.VK_J] = 1065,
    //     [User32.VK.VK_K] = 1282,
    //     [User32.VK.VK_L] = 1500
    // };
    //
    // private readonly int _keyY = 916;


    private readonly ConcurrentDictionary<User32.VK, int> _keyX = new()
    {
        [User32.VK.VK_A] = 417,
        [User32.VK.VK_S] = 628,
        [User32.VK.VK_D] = 844,
        [User32.VK.VK_J] = 1061,
        [User32.VK.VK_K] = 1277,
        [User32.VK.VK_L] = 1493
    };

    private readonly int _keyY = 921;

    /// <summary>
    /// Game window handle, taken from this running environment, used for GDI color picking
    /// </summary>
    private readonly IntPtr _hWnd;

    /// <summary>
    /// Run an automatic music game: check the resolution and continue playing until cancelled. Throws exception when canceling
    /// </summary>
    /// <param name="param">Task parameters</param>
    /// <param name="ct">Cancel the token and stop playing after cancellation </param>
    /// <returns>Task result; there is no confirmation method for the performance, and unconfirmed </returns> will be returned when it ends normally.
    public async Task<SoloTaskResult<NoData>> RunAsync(AutoMusicGameParam param, CancellationToken ct)
    {
        _taskParam = param;
        Init(_runtime);
        await StartWithOutInit(ct);

        // The performance loop will only end when canceled, and will be thrown upward when cancelled.
        ct.ThrowIfCancellationRequested();
        return SoloTaskResult.Unverified("End autoplay");
    }

    /// <summary>
    /// No resolution check is performed, just start playing until cancelled.
    /// </summary>
    /// <param name="ct">Cancel token</param>
    private async Task StartWithOutInit(CancellationToken ct)
    {
        try
        {
            Logger.LogInformation("Start playing automatically");
            var assetScale = _runtime.SystemInfo.AssetScale;
            // var taskFactory = new TaskFactory();
            var taskList = new List<Task>();

            // Calculate key position
            using var gameCaptureRegion = _runtime.CaptureToRectArea();

            if (_config.AutoMusicGameConfig.UseCapturePipeline)
            {
                // Screenshot pipeline mode: a single acquisition loop drives all keys (replacing independent GDI polling for each key)
                // Note: The SrcMat returned by CaptureToRectArea has been normalized to 1920x1080 when the capture width is greater than 1920.
                // The coordinates must stay in the assetScale scaling space, and ConvertPositionToGameCaptureRegion cannot be used anymore.
                // Convert back to the original capture resolution (otherwise, everything under 2K/4K will be out of bounds and the keys will be skipped)
                var keys = new List<(User32.VK Key, int X, int Y)>();
                foreach (var keyValuePair in _keyX)
                {
                    keys.Add((keyValuePair.Key, (int)(keyValuePair.Value * assetScale), (int)(_keyY * assetScale)));
                }

                taskList.Add(Task.Run(() => DoWhitePressPipeline(ct, keys), ct));
            }
            else
            {
                foreach (var keyValuePair in _keyX)
                {
                    var (x, y) = gameCaptureRegion.ConvertPositionToGameCaptureRegion((int)(keyValuePair.Value * assetScale), (int)(_keyY * assetScale));
                    // Add task
                    taskList.Add(Task.Run(async () => await DoWhitePressWin32(ct, keyValuePair.Key, new Point(x, y)), ct));
                }
            }

            await Task.WhenAll(taskList);
        }
        finally
        {
            InputHub.ReleaseAll();
            Logger.LogInformation("End autoplay");
        }
    }

    private async Task DoWhitePressWin32(CancellationToken ct, User32.VK key, Point point)
    {
        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(5, ct);
            // Stopwatch sw = new();
            // sw.Start();
            var hdc = User32.GetDC(_hWnd);
            var c = Gdi32.GetPixel(hdc, point.X, point.Y);
            Gdi32.DeleteDC(hdc);

            if (c.B < 220)
            {
                KeyDown(key);
                while (!ct.IsCancellationRequested)
                {
                    await Task.Delay(5, ct);
                    hdc = User32.GetDC(_hWnd);
                    c = Gdi32.GetPixel(hdc, point.X, point.Y);
                    Gdi32.DeleteDC(hdc);
                    if (c.B >= 220)
                    {
                        break;
                    }
                }

                KeyUp(key);
            }

            // sw.Stop();
            // Debug.WriteLine($"GetPixel time-consuming: {sw.ElapsedMilliseconds} ({point.X},{point.Y}) color {c.R},{c.G},{c.B}");
        }
    }

    /// <summary>
    ///     Screenshot pipeline mode: a single acquisition loop drives all keys.
    ///     A thread takes screenshots once at a fixed rhythm, checks the B channels of all keys inline and maintains them
    ///     Press state machine of each key (minimum press minHoldMs to prevent connection point jitter).
    /// </summary>
    private async Task DoWhitePressPipeline(CancellationToken ct,
        IReadOnlyList<(User32.VK Key, int X, int Y)> keys)
    {
        const int minHoldMs = 80;
        var states = new bool[keys.Count];
        var pressTicks = new long[keys.Count];

        void SampleKey(int i, (User32.VK Key, int X, int Y) key, Mat mat)
        {
            var px = key.X;
            var py = key.Y;
            if ((uint)px >= (uint)mat.Width || (uint)py >= (uint)mat.Height) return;

            var b = mat.At<Vec3b>(py, px).Item0;   // BGR The first byte in memory order is B
            if (states[i])
            {
                if (b >= 220 && Environment.TickCount64 - pressTicks[i] >= minHoldMs)
                {
                    states[i] = false;
                    KeyUp(key.Key);
                }
            }
            else if (b < 220)
            {
                states[i] = true;
                pressTicks[i] = Environment.TickCount64;
                KeyDown(key.Key);
            }
        }

        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(5, ct);

            using var cap = _runtime.CaptureToRectArea();
            if (cap == null || cap.SrcMat == null || cap.SrcMat.Empty()) continue;

            for (var i = 0; i < keys.Count; i++)
            {
                SampleKey(i, keys[i], cap.SrcMat);
            }
        }
    }

    // private async Task DoWhitePressWin32Default(CancellationToken ct, User32.VK key, Point point)
    // {
    //     while (!ct.IsCancellationRequested)
    //     {
    //         await Task.Delay(10, ct);
    //         var c = GetPixel(point.X, point.Y);
    //
    //         if (c.G < 220)
    //         {
    //             KeyDown(key);
    //             while (!ct.IsCancellationRequested)
    //             {
    //                 Thread.Sleep(10);
    //                 c = GetPixel(point.X, point.Y);
    //                 if (c.G >= 230 && c.G != 255)
    //                 {
    //                     if (point.X == 417)
    //                     {
    //                         Debug.WriteLine("Interrupt color: " + c.R + "," + c.G + "," + c.B);
    //                     }
    //
    //                     break;
    //                 }
    //             }
    //
    //             KeyUp(key);
    //         }
    //     }
    // }

    // private async Task DoWhitePressWin32Default(CancellationToken ct, User32.VK key, Point point)
    // {
    //     while (!ct.IsCancellationRequested)
    //     {
    //         await Task.Delay(5, ct);
    //         var color = GetPixel(point.X, point.Y);
    //         int r = color.R, g = color.G, b = color.B;
    //
    //         if (r >= 140 && r <= 255 && g >= 100 && g <= 170 && b >= 230 && b <= 255)
    //         {
    //             // press button
    //             KeyDown(key);
    //
    //             int z1 = 0;
    //             while (z1 < 3)
    //             {
    //                 await Task.Delay(5, ct);
    //                 color = GetPixel(point.X, point.Y);
    //                 int r1 = color.R, g1 = color.G, b1 = color.B;
    //                 var color2 = GetPixel(point.X + 2, point.Y + 2);
    //                 int r11 = color2.R, g11 = color2.G, b11 = color2.B;
    //
    //                 if ((r1 >= 140 && r1 <= 255 && g1 >= 100 && g1 <= 170) || (r11 >= 140 && r11 <= 255 && g11 >= 100 && g11 <= 170))
    //                 {
    //                     continue;
    //                 }
    //
    //                 z1++;
    //             }
    //
    //             Console.WriteLine($"{key} purple1 {r} {g} {b}");
    //
    //             int z2 = 0;
    //             while (z2 < 10)
    //             {
    //                 await Task.Delay(5, ct);
    //                 color = GetPixel(point.X, point.Y);
    //                 int r1 = color.R, g1 = color.G, b1 = color.B;
    //                 var color2 = GetPixel(point.X + 2, point.Y + 2);
    //                 int r11 = color2.R, g11 = color2.G, b11 = color2.B;
    //
    //                 if (g1 >= 100 && g1 <= 170 || g11 >= 100 && g11 <= 170)
    //                 {
    //                     continue;
    //                 }
    //
    //                 z2++;
    //             }
    //
    //             Console.WriteLine($"{key} purple - Purple key ends {r} {g} {b}");
    //             KeyUp(key);
    //         }
    //
    //         if (r >= 230 && r <= 255 && g >= 170 && g <= 210 && b >= 50 && b <= 120)
    //         {
    //             KeyDown(key);
    //
    //             var color2 = GetPixel(point.X, point.Y);
    //             int r2 = color2.R, g2 = color2.G, b2 = color2.B;
    //
    //             
    //             while (g2 >= 170 && g2 <= 210 && b2 >= 50 && b2 <= 120)
    //             {
    //                 
    //                 await Task.Delay(5, ct);
    //                 color2 = GetPixel(point.X, point.Y);
    //                 r2 = color2.R;
    //                 g2 = color2.G;
    //                 b2 = color2.B;
    //             }
    //
    //             KeyUp(key);
    //         }
    //     }
    // }

    private COLORREF GetPixel(int x, int y)
    {
        var hdc = User32.GetDC(_hWnd);
        var c = Gdi32.GetPixel(hdc, x, y);
        Gdi32.DeleteDC(hdc);
        return c;
    }


    private void KeyUp(User32.VK key)
    {
        InputHub.Foreground.Keyboard.KeyUp(key);
    }

    private void KeyDown(User32.VK key)
    {
        InputHub.Foreground.Keyboard.KeyDown(key);
    }

    /// <summary>
    /// Check resolution and output prompts before starting to play
    /// </summary>
    /// <param name="runtime">The operating environment to be checked</param>
    public static void Init(GameRuntime runtime)
    {
        LogScreenResolution(runtime);
    }

    /// <summary>
    /// Check the game resolution and output the usage tips for automatic audio games
    /// </summary>
    /// <param name="runtime">The operating environment to be checked</param>
    public static void LogScreenResolution(GameRuntime runtime)
    {
        AssertUtils.CheckGameResolution(runtime, "Automatic audio game");

        Logger.LogInformation("{Name}: Remember to turn off automatic audio game tasks when returning to the main game interface!", "Qianyin Yaji");
        Logger.LogWarning("{Name}: The default style 'Light Ripple' is {No}! You need to manually complete a few tracks to get {Money}Thousand Sound Coins, then redeem them and use the Walnut style '{Hutao}'!", "Qianyin Yaji", "Not available", 600, "Sparse shadows attract butterflies and reflect plum blossoms");
    }
}
