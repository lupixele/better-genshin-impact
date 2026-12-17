using BetterGenshinImpact.GameTask.Model;
using BetterGenshinImpact.GameTask.Model.Area;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Vanara.PInvoke;

namespace BetterGenshinImpact.UnitTest.GameTaskTests
{
    internal class FakeSystemInfo : ISystemInfo
    {
        public FakeSystemInfo(RECT gameScreenSize, double assetScale)
        {
            DesktopRectArea = new(gameScreenSize.Width, gameScreenSize.Height);

            GameScreenSize = gameScreenSize;
            // 0.28 changes, the material scaling ratio cannot exceed 1, that is, when the resolution of image recognition is greater than 1920x1080, it is scaled directly.
            // Take the smaller value of the width and height relative to the scaling ratio of 1920x1080, consistent with SystemInfo
            ScaleTo1080PRatio = Math.Min(GameScreenSize.Width / 1920d, GameScreenSize.Height / 1080d); // 1080P as standard
            if (ScaleTo1080PRatio < 1)
            {
                ZoomOutMax1080PRatio = ScaleTo1080PRatio;
                AssetScale = ZoomOutMax1080PRatio;
            }
        }

        public System.Drawing.Size DisplaySize => throw new NotImplementedException();

        public RECT GameScreenSize { get; }

        public double AssetScale { get; } = 1;

        public double ZoomOutMax1080PRatio { get; }

        public double ScaleTo1080PRatio { get; }

        public RECT CaptureAreaRect { get ; set ; }
        public Rect ScaleMax1080PCaptureRect { get; set; } = new Rect(0, 0, 1920, 1080);

        public DesktopRegion DesktopRectArea { get; set; }

        /// <summary>
        /// Fixed to 1 during testing
        /// </summary>
        public float DpiScale { get; } = 1;
    }
}
