using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace BetterGenshinImpact.GameTask.Model.GameUI
{
    /// <summary>
    /// Grid interface vertical scrolling service class
    /// </summary>
    public class GridScroller
    {
        /// <summary>
        /// The running environment to which it belongs, only use it for screenshots and waiting before and after scrolling.
        /// </summary>
        private readonly GameRuntime _runtime;
        private readonly Rect roi;
        private readonly CancellationToken ct;
        private readonly ILogger logger;
        private readonly IInputChannel input;
        private readonly int columns;
        private readonly int s1Round;
        private readonly int roundMilliseconds;
        private readonly int s2Round;
        private readonly double s3Scale;

        internal GridScroller(GameRuntime runtime, GridParams @params, ILogger logger, IInputChannel input, CancellationToken ct)
        {
            this._runtime = runtime;
            this.roi = @params.GetRoi(runtime.SystemInfo.AssetScale);
            this.ct = ct;
            this.logger = logger;
            this.input = input;
            this.columns = @params.Columns;
            this.s1Round = @params.S1Round;
            this.roundMilliseconds = @params.RoundMilliseconds;
            this.s2Round = @params.S2Round;
            this.s3Scale = @params.S3Scale;
        }

        internal async Task<bool> TryVerticalScollDown(Func<Mat, int, IEnumerable<Rect>> GetGridItems)
        {
            using var ra = this._runtime.CaptureToRectArea();
            using ImageRegion prevGrid = ra.DeriveCrop(roi);

            for (int i = 0; i < this.s1Round; i++)
            {
                this.input.Mouse.VerticalScroll(-2);
                await this._runtime.Delay(this.roundMilliseconds, this.ct);
            }
            await this._runtime.Delay(300, this.ct);
            using var ra2 = this._runtime.CaptureToRectArea();
            using ImageRegion scrolledGrid = ra2.DeriveCrop(this.roi);

            bool isScrolling = IsScrolling(prevGrid.CacheGreyMat, scrolledGrid.CacheGreyMat, out Point2d shift, logger: this.logger);

            if (isScrolling)
            {
                for (int i = 0; i < this.s2Round; i++)    // Scroll almost again (maximum number of rows - 1) rows
                {
                    input.Mouse.VerticalScroll(-2);
                    await this._runtime.Delay(this.roundMilliseconds, ct);
                }

                DateTimeOffset rollingEndTime = DateTime.Now.AddSeconds(2);
                while (DateTime.Now < rollingEndTime)
                {
                    await this._runtime.Delay(60, ct);
                    using var ra4 = this._runtime.CaptureToRectArea();
                    using ImageRegion grid2 = ra4.DeriveCrop(this.roi);
                    var gridItems2 = GetGridItems(grid2.SrcMat, this.columns).ToList();
                    if (gridItems2.Count == 0)
                    {
                        this.logger.LogDebug("No grid items have been detected during scrolling, waiting for the next frame");
                        continue;
                    }

                    if (gridItems2.Min(i => i.Y) > (ra4.Width * this.s3Scale))  // Finally, fine scrolling ensures that the most rows are displayed completely
                    {
                        input.Mouse.VerticalScroll(-1);
                    }
                    else
                    {
                        break;
                    }
                }
                using var ra3 = this._runtime.CaptureToRectArea();
                using ImageRegion grid3 = ra3.DeriveCrop(this.roi);
                grid3.MoveTo(grid3.Width, grid3.Height);
                await this._runtime.Delay(300, ct);
                return true;
            }
            else
            {
                await this._runtime.Delay(300, ct);
                this.logger.LogInformation("Scroll to the bottom");
                return false;
            }
        }

        /// <summary>
        /// Determine whether it can continue to scroll. If it reaches the bottom, it can only scroll a little and rebound quickly.
        /// </summary>
        /// <param name="prevGray">Previous grayscale image</param>
        /// <param name="nextGray">Grayscale image after trying to scroll and waiting for possible bounce </param>
        /// <param name="shift">Estimated displacement</param>
        /// If <param name="lowerThreshold"> is lower than the lower limit, there may be no translation </param>
        /// The <param name="upperThreshold"> cap is used to offset minor other differences, such as the breathing flicker of highlighted icons </param>
        /// <param name="logger"></param>
        /// <returns></returns>
        public static bool IsScrolling(Mat prevGray, Mat nextGray, out Point2d shift, double lowerThreshold = 0.5, double upperThreshold = 0.95, ILogger? logger = null)
        {
            using Mat prev = new Mat();
            prevGray.ConvertTo(prev, MatType.CV_32FC1);
            using Mat next = new Mat();
            nextGray.ConvertTo(next, MatType.CV_32FC1);

            using Mat window = new Mat();
            shift = Cv2.PhaseCorrelate(prev, next, window, out double response);
            // phase correlation
            //logger?.LogInformation($"response={response:F3}, shift=({shift.X:F2}, {shift.Y:F2})");
            return response > lowerThreshold && response < upperThreshold;
        }
    }
}
