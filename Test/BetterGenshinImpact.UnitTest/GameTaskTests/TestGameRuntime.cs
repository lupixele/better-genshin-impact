using BetterGenshinImpact.Core.Input.Backends.Win32;
using BetterGenshinImpact.Core.Mask;
using BetterGenshinImpact.GameTask.Model;
using BetterGenshinImpact.GameTask.Runtime;
using Fischless.GameCapture;
using System;
using System.Collections.Generic;

namespace BetterGenshinImpact.UnitTest.GameTaskTests
{
    /// <summary>
    /// Construct a running environment for unit testing that is not connected to the real game: the window is always alive, does not rely on the foreground, and the screenshot maker does not produce images.
    /// </summary>
    internal static class TestGameRuntime
    {
        /// <summary>
        /// Construct a runtime environment using specified screen information
        /// </summary>
        /// <param name="systemInfo">Screen information used for testing, such as <see cref="FakeSystemInfo"/></param>
        public static GameRuntime Create(ISystemInfo systemInfo)
        {
            return new GameRuntime(
                GameRuntimeKind.Win32Window,
                new FakeGameWindow(systemInfo),
                new FakeGameCapture(),
                new Win32InputBackend(IntPtr.Zero),
                systemInfo,
                NullMaskWindowDrawingBoard.Instance,
                new MaskWindowMapState());
        }

        /// <summary>
        /// Game window for testing: The screen area is taken from the screen information and does not monitor window events.
        /// </summary>
        private sealed class FakeGameWindow(ISystemInfo systemInfo) : IGameWindow
        {
            /// <summary>
            /// no real window
            /// </summary>
            public nint Handle => 0;

            /// <summary>
            /// Current test process
            /// </summary>
            public int ProcessId => Environment.ProcessId;

            /// <summary>
            /// The screen area is consistent with the capture area of ​​the screen information.
            /// </summary>
            public GameViewport Viewport => new(systemInfo.CaptureAreaRect, systemInfo.DpiScale);

            /// <summary>
            /// Always alive
            /// </summary>
            public bool IsAlive => true;

            /// <summary>
            /// Always at the front desk
            /// </summary>
            public bool IsForeground => true;

            /// <summary>
            /// never minimized
            /// </summary>
            public bool IsMinimized => false;

            /// <summary>
            /// Does not rely on the foreground and does not perform focus recovery while waiting.
            /// </summary>
            public bool RequiresForeground => false;

            /// <summary>
            /// No action
            /// </summary>
            public void Activate()
            {
            }

            /// <summary>
            /// The screen area will not change and no event will be triggered.
            /// </summary>
            public event EventHandler? ViewportChanged
            {
                add { }
                remove { }
            }

            /// <summary>
            /// No need to release
            /// </summary>
            public void Dispose()
            {
            }
        }

        /// <summary>
        /// Screenshotter for testing: no screen is generated, and the test directly constructs the screenshot area
        /// </summary>
        private sealed class FakeGameCapture : IGameCapture
        {
            /// <summary>
            /// Hengwei is running
            /// </summary>
            public bool IsCapturing => true;

            /// <summary>
            /// No action
            /// </summary>
            public void Start(nint hWnd, Dictionary<string, object>? settings = null)
            {
            }

            /// <summary>
            /// No screen produced
            /// </summary>
            public GameCaptureFrame? Capture() => null;

            /// <summary>
            /// No action
            /// </summary>
            public void Stop()
            {
            }

            /// <summary>
            /// No need to release
            /// </summary>
            public void Dispose()
            {
            }
        }
    }
}
