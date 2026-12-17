using BetterGenshinImpact.Core.Mask;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Helpers;
using OpenCvSharp;
using System;
using Vanara.PInvoke;
using Size = System.Drawing.Size;

namespace BetterGenshinImpact.GameTask.Model
{
    public class SystemInfo : ISystemInfo
    {
        /// <summary>
        /// Current capture window area; all resolution-derived data is refreshed synchronously when setting a new area
        /// </summary>
        private RECT _captureAreaRect;

        /// <summary>
        /// Monitor resolution No scaling
        /// </summary>
        public Size DisplaySize { get; }

        /// <summary>
        /// In-game window resolution
        /// </summary>
        public RECT GameScreenSize { get; private set; }

        /// <summary>
        /// The material scaling ratio based on 1080P as the standard will not be greater than 1
        /// Equivalent to ZoomOutMax1080PRatio
        /// </summary>
        public double AssetScale { get; private set; } = 1;

        /// <summary>
        /// The game area is reduced compared to 1080P
        /// The maximum value is 1
        /// </summary>
        public double ZoomOutMax1080PRatio { get; private set; } = 1;

        /// <summary>
        /// Capture game area scaled to 1080P
        /// </summary>
        public double ScaleTo1080PRatio { get; private set; }

        /// <summary>
        /// The capture window area is consistent with the actual game screen
        /// CaptureAreaRect = GameScreenSize or GameWindowRect
        /// </summary>
        public RECT CaptureAreaRect
        {
            get => _captureAreaRect;
            set
            {
                _captureAreaRect = value;
                RefreshResolutionData(value);
            }
        }

        /// <summary>
        /// Capture window area is 1920x1080 if it is larger than 1080P
        /// </summary>
        public Rect ScaleMax1080PCaptureRect { get; set; }

        public DesktopRegion DesktopRectArea { get; }

        /// <summary>
        /// Enter the coordinate scaling ratio, the snapshot recorded by the screen area when binding
        /// </summary>
        public float DpiScale { get; }

        /// <param name="viewport">The game screen area is provided by the running environment. Minimization check is done when attaching window </param>
        /// <param name="drawingBoard">The mask window drawing entry borrowed from the running environment, the screenshot area tree is inherited from the root; when it is empty, the drawing on the area will not take effect</param>
        public SystemInfo(GameViewport viewport, IMaskWindowDrawingBoard? drawingBoard = null)
        {
            DisplaySize = PrimaryScreen.WorkingArea;
            DesktopRectArea = new DesktopRegion(drawingBoard);
            DpiScale = viewport.DpiScale;

            // Note that the screenshot area must be consistent with the actual area of ​​the game window.
            CaptureAreaRect = viewport.ScreenRect;
            if (GameScreenSize.Width < 800 || GameScreenSize.Height < 600)
            {
                throw new ArgumentException("The game window resolution must be no less than 800x600!");
            }
        }

        /// <summary>
        /// Unified refresh of game resolution, material scaling and normalized capture area based on current capture area
        /// </summary>
        /// <param name="captureAreaRect">Current capture window area</param>
        private void RefreshResolutionData(RECT captureAreaRect)
        {
            GameScreenSize = new RECT(0, 0, captureAreaRect.Width, captureAreaRect.Height);

            // 0.28 changes, the material scaling ratio cannot exceed 1, that is, when the resolution of image recognition is greater than 1920x1080, it is scaled directly.
            // Take the smaller value of the width and height relative to the scaling ratio of 1920x1080 to maintain the aspect ratio at non-16:9 resolutions without distortion.
            ScaleTo1080PRatio = Math.Min(GameScreenSize.Width / 1920d, GameScreenSize.Height / 1080d); // 1080P as standard
            ZoomOutMax1080PRatio = Math.Min(ScaleTo1080PRatio, 1d);
            AssetScale = ZoomOutMax1080PRatio;

            if (captureAreaRect.Width <= 0 || captureAreaRect.Height <= 0)
            {
                ScaleMax1080PCaptureRect = new Rect(captureAreaRect.X, captureAreaRect.Y, 0, 0);
            }
            else if (captureAreaRect.Width > 1920 || captureAreaRect.Height > 1080)
            {
                var scale = Math.Min(captureAreaRect.Width / 1920d, captureAreaRect.Height / 1080d);
                ScaleMax1080PCaptureRect = new Rect(captureAreaRect.X, captureAreaRect.Y, (int)(captureAreaRect.Width / scale), (int)(captureAreaRect.Height / scale));
            }
            else
            {
                ScaleMax1080PCaptureRect = new Rect(captureAreaRect.X, captureAreaRect.Y, captureAreaRect.Width, captureAreaRect.Height);
            }
        }
    }
}
