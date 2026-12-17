using BetterGenshinImpact.GameTask.Model.Area;
using OpenCvSharp;
using Vanara.PInvoke;
using Size = System.Drawing.Size;

namespace BetterGenshinImpact.GameTask.Model
{
    public interface ISystemInfo
    {
        /// <summary>
        /// Monitor resolution No scaling
        /// </summary>
        public Size DisplaySize { get; }

        /// <summary>
        /// In-game window resolution
        /// </summary>
        public RECT GameScreenSize { get; }

        /// <summary>
        /// The material scaling ratio based on 1080P as the standard will not be greater than 1
        /// Equivalent to ZoomOutMax1080PRatio
        /// </summary>
        public double AssetScale { get; }

        /// <summary>
        /// The game area is reduced compared to 1080P
        /// The maximum value is 1
        /// </summary>
        public double ZoomOutMax1080PRatio { get; }

        /// <summary>
        /// Capture game area scaled to 1080P
        /// </summary>
        public double ScaleTo1080PRatio { get; }

        /// <summary>
        /// The capture window area is consistent with the actual game screen
        /// CaptureAreaRect = GameScreenSize or GameWindowRect
        /// </summary>
        public RECT CaptureAreaRect { get; set; }

        /// <summary>
        /// Capture window area is 1920x1080 if it is larger than 1080P
        /// </summary>
        public Rect ScaleMax1080PCaptureRect { get; set; }

        public DesktopRegion DesktopRectArea { get; }

        /// <summary>
        /// Enter the coordinate scaling (snapshot of monitor scaling when bound). Win32 scales for monitor, web version is fixed at 1
        /// </summary>
        public float DpiScale { get; }
    }
}
