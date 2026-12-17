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
    public class ArtifactSetFilterScreen : IAsyncEnumerable<Tuple<ImageRegion, Rect>>
    {
        /// <summary>
        /// The running environment to which it belongs, only use it for screenshots, waiting and scrolling during traversal.
        /// </summary>
        private readonly GameRuntime _runtime;
        private readonly GridParams @params;
        private readonly CancellationToken ct;
        private readonly ILogger logger;
        private IInputChannel input => InputHub.Foreground;
        internal Action? OnBeforeScroll { get; set; }

        /// <summary>
        /// Operation encapsulation class for the holy relic suit screening interface
        /// Directly traverse this type of object to get all items
        /// Each screenshot is taken after the last scroll. If real-time requirements are high, you should take screenshots by yourself for each iteration.
        /// GridItem may be returned repeatedly on the last page and must be handled by yourself.
        /// </summary>
        /// <param name="runtime">Operating environment</param>
        /// <param name="@params"></param>
        /// <param name="logger"></param>
        /// <param name="ct"></param>
        public ArtifactSetFilterScreen(GameRuntime runtime, GridParams @params, ILogger logger, CancellationToken ct)
        {
            this._runtime = runtime;
            this.ct = ct;
            this.logger = logger;
            this.@params = @params;
        }
        public IAsyncEnumerator<Tuple<ImageRegion, Rect>> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        {
            return new GridEnumerator(_runtime, this, @params.GetRoi(_runtime.SystemInfo.AssetScale), @params.Columns, new GridScroller(_runtime, @params, logger, input, ct), ct);
        }

        public class GridEnumerator : IAsyncEnumerator<Tuple<ImageRegion, Rect>>
        {
            /// <summary>
            /// The operating environment to which it belongs, only use it for taking screenshots and waiting before turning the page.
            /// </summary>
            private readonly GameRuntime _runtime;
            private readonly ArtifactSetFilterScreen owner;
            private readonly Rect roi;
            private readonly CancellationToken ct;
            private readonly int columns;
            private readonly GridScroller gridScroller;
            private record Page(ImageRegion PageRegion, Queue<Rect> ItemRects);
            private Page? currentPage;
            private Tuple<ImageRegion, Rect>? current;
            Tuple<ImageRegion, Rect> IAsyncEnumerator<Tuple<ImageRegion, Rect>>.Current => current ?? throw new NullReferenceException();

            internal GridEnumerator(GameRuntime runtime, ArtifactSetFilterScreen owner, Rect roi, int columns, GridScroller gridScroller, CancellationToken ct)
            {
                this._runtime = runtime;
                this.owner = owner;
                this.roi = roi;
                this.ct = ct;
                this.columns = columns;
                this.gridScroller = gridScroller;
            }

            public async ValueTask<bool> MoveNextAsync()
            {
                if (this.currentPage == null || this.currentPage.ItemRects.Count < 1)
                {
                    if (this.currentPage != null)
                    {
                        using var ra4 = this._runtime.CaptureToRectArea();
                        ra4.MoveTo(this.roi.X + this.roi.Width / 2, this.roi.Y + this.roi.Height / 2);
                        await this._runtime.Delay(300, ct);

                        owner.OnBeforeScroll?.Invoke();
                        if (!await this.gridScroller.TryVerticalScollDown(GetGridItems))
                        {
                            return false;
                        }
                    }

                    using ImageRegion ra = this._runtime.CaptureToRectArea();

                    ImageRegion imageRegion = ra.DeriveCrop(this.roi);
                    try
                    {
                        IEnumerable<Rect> gridRects = GetGridItems(imageRegion.SrcMat, this.columns);

                        if (!gridRects.Any())
                        {
                            imageRegion.Dispose();
                            return false;
                        }

                        this.currentPage?.PageRegion?.Dispose();
                        this.currentPage = new Page(imageRegion, new Queue<Rect>(gridRects));
                    }
                    catch
                    {
                        imageRegion?.Dispose();
                        throw;
                    }
                }
                this.current = Tuple.Create(this.currentPage.PageRegion, this.currentPage.ItemRects.Dequeue());
                return true;
            }

            public ValueTask DisposeAsync()
            {
                this.currentPage?.PageRegion?.Dispose();
                return ValueTask.CompletedTask;
            }
        }

        /// <summary>
        /// By the way, the order is also arranged from left to right and top to bottom.
        /// </summary>
        /// <param name="src"></param>
        /// <param name="columns"></param>
        /// <returns></returns>
        public static IEnumerable<Rect> GetGridItems(Mat src, int columns)
        {
            using Mat grey = src.CvtColor(ColorConversionCodes.BGR2GRAY);
            using Mat canny = grey.Canny(20, 40);

            using Mat closeKernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(3, 3));
            using Mat close = canny.MorphologyEx(MorphTypes.Close, closeKernel);

            //Cv2.ImShow("grey", grey);
            //Cv2.ImShow("close", close);
            //Cv2.WaitKey();

            Cv2.FindContours(close, out Point[][] contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple, null);

            contours = contours
                    .Where(c =>
                    {
                        Rect r = Cv2.BoundingRect(c);
                        if (r.Width < src.Width / columns * 0.66)   // Remove those that are too small
                        {
                            return false;
                        }
                        if (r.Height == 0)
                        {
                            return false;
                        }
                        return Math.Abs((float)r.Width / r.Height - 8.63) < 0.4; // Filter by shape
                    }).ToArray();

            IEnumerable<Rect> boxes = contours.Select(Cv2.BoundingRect);

            List<GridCell> cells = GridCell.ClusterToCells(boxes, 10).ToList();

            GridCell.FillMissingGridCells(ref cells);

            return cells.OrderBy(c => c.RowNum).ThenBy(c => c.ColNum).Select(c => c.Rect).ToArray();
        }
    }
}
