using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Platform.Wine
{
    /// <summary>
    /// Wine/Linux compatibility enhancement plug-in
    /// Includes: global environment detection, startup configuration, scheduled polling tools
    /// </summary>
    public class WinePlatformAddon : IDisposable
    {
        // =============================================================
        //  Part 1: Static members (global detection, configuration, tool methods)
        // =============================================================

        private static bool? _isWineCached;

        /// <summary>
        /// [Global static] Check whether running in Wine environment
        /// </summary>
        public static bool IsRunningOnWine
        {
            get
            {
                _isWineCached ??= CheckIsRunningOnWine();
                return _isWineCached.Value;
            }
        }

        /// <summary>
        /// [Global static] Application startup initialization configuration (App.xaml.cs call)
        /// </summary>
        public static void ApplyApplicationConfig()
        {
            if (IsRunningOnWine)
            {
                // Force the use of software rendering to solve the black screen/crash problem of WPF hardware acceleration under Wine
                RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
                System.Diagnostics.Debug.WriteLine("[Compatibility Layer] Wine environment detection: Software rendering mode is enabled.");
            }
        }

        /// <summary>
        /// [Global static] Check physical button status (encapsulates Win32 API)
        /// </summary>
        public static bool IsKeyDown(Keys key)
        {
            // The highest bit is 1, which means pressing
            return (GetAsyncKeyState((int)key) & 0x8000) != 0;
        }

        // =============================================================
        //  Part 2: Instance members (timer life cycle management)
        // =============================================================

        private readonly System.Timers.Timer _pollingTimer;
        private Action? _pollingAction;
        private readonly ILogger? _logger;

        /// <summary>
        /// Constructor
        /// </summary>
        /// <param name="logger">Optional logger</param>
        public WinePlatformAddon(ILogger? logger = null)
        {
            _logger = logger;
            _pollingTimer = new System.Timers.Timer();
            _pollingTimer.Elapsed += OnTimerElapsed;
            // Default is AutoReset = true (loop trigger)
        }

        /// <summary>
        /// Start scheduled tasks (for example: location synchronization, key polling)
        /// </summary>
        /// <param name="action">Callback </param> executed every frame
        /// <param name="intervalMs">Interval milliseconds</param>
        public void StartPolling(Action action, int intervalMs)
        {
            if (!IsRunningOnWine)
                return; // In Windows environment, ignore it directly and do not start the timer.

            _pollingAction = action;
            _pollingTimer.Interval = intervalMs;

            if (!_pollingTimer.Enabled)
            {
                _pollingTimer.Start();
                _logger?.LogInformation($"[Compatibility layer] Polling timer started (Interval: {intervalMs}ms)");
            }
        }

        /// <summary>
        /// Stop scheduled tasks
        /// </summary>
        public void StopPolling()
        {
            if (_pollingTimer.Enabled)
            {
                _pollingTimer.Stop();
            }
        }

        private void OnTimerElapsed(object? sender, System.Timers.ElapsedEventArgs e)
        {
            try
            {
                _pollingAction?.Invoke();
            }
            catch (Exception ex)
            {
                // Avoid polling thread crashes affecting the main program
                _logger?.LogDebug(ex, "WinePlatformAddon Polling Error");
            }
        }

        public void Dispose()
        {
            StopPolling();
            _pollingTimer.Dispose();
        }

        // =============================================================
        //  Part 3: Internal P/Invoke (hidden from the outside)
        // =============================================================

        [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        [DllImport(
            "kernel32.dll",
            CharSet = CharSet.Ansi,
            ExactSpelling = true,
            SetLastError = true
        )]
        private static extern IntPtr GetProcAddress(IntPtr hModule, string procName);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        private static bool CheckIsRunningOnWine()
        {
            try
            {
                IntPtr hModule = GetModuleHandle("ntdll.dll");
                if (hModule == IntPtr.Zero)
                    return false;
                IntPtr fPtr = GetProcAddress(hModule, "wine_get_version");
                return fPtr != IntPtr.Zero;
            }
            catch
            {
                return false;
            }
        }
    }
}
