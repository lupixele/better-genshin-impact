using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Recognition.OpenCv;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace BetterGenshinImpact.GameTask.Model.GameUI
{
    public class GridScreen : IAsyncEnumerable<Tuple<ImageRegion, Rect>>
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
        internal Action<Tuple<ImageRegion, IEnumerable<Tuple<Rect, bool>>>>? OnAfterTurnToNewPage { get; set; }

        /// <summary>
        /// Provides a default behavior for drawing all identified items on the page
        /// </summary>
        internal static readonly Action<Tuple<ImageRegion, IEnumerable<Tuple<Rect, bool>>>> DrawItemsAfterTurnToNewPage = data =>
        {
            (ImageRegion page, var items) = data;
            foreach ((Rect rect, bool isPhantom) in items)
            {
                using ImageRegion item = page.DeriveCrop(rect);
                item.DrawSelf($"GridItem{item.GetHashCode()}", isPhantom ? System.Drawing.Pens.Yellow : System.Drawing.Pens.Lime);
            }
        };

        /// <summary>
        /// Operation encapsulation class for Grid type interface
        /// Directly traverse this type of object to get all items
        /// Each screenshot is taken after the last scroll. If real-time requirements are high, you should take screenshots by yourself for each iteration.
        /// GridItem may be returned repeatedly on the last page and must be handled by yourself.
        /// </summary>
        /// <param name="runtime">Operating environment</param>
        /// <param name="@params"></param>
        /// <param name="logger"></param>
        /// <param name="ct"></param>
        public GridScreen(GameRuntime runtime, GridParams @params, ILogger logger, CancellationToken ct)
        {
            this._runtime = runtime;
            this.ct = ct;
            this.logger = logger;
            if (@params.Columns < 3)
            {
                throw new ArgumentOutOfRangeException(nameof(@params.Columns));
            }
            this.@params = @params;
        }

        public IAsyncEnumerator<Tuple<ImageRegion, Rect>> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        {
            return new GridEnumerator(_runtime, this, @params.GetRoi(_runtime.SystemInfo.AssetScale), @params.Columns, new GridScroller(_runtime, @params, logger, input, ct), ct);
        }

        public class GridEnumerator : IAsyncEnumerator<Tuple<ImageRegion, Rect>>
        {
            /// <summary>
            /// The operating environment to which it belongs, only use it for screenshots and waiting before and after turning pages.
            /// </summary>
            private readonly GameRuntime _runtime;
            private readonly GridScreen owner;
            private readonly Rect roi;
            private readonly CancellationToken ct;
            private readonly int columns;
            private readonly GridScroller gridScroller;

            /// <summary>
            /// Pages obtained by a single scroll
            /// </summary>
            /// <param name="ImageRegion">Queue for enumeration output</param>
            private record Page(ImageRegion PageRegion, Queue<Rect> ItemRects);
            private Page? currentPage;
            private Tuple<ImageRegion, Rect>? current;
            Tuple<ImageRegion, Rect> IAsyncEnumerator<Tuple<ImageRegion, Rect>>.Current => current ?? throw new NullReferenceException();

            /// <summary>
            /// scroll operation enumerator
            /// </summary>
            /// <param name="runtime">Operating environment</param>
            /// <param name="roi"></param>
            /// How many columns does <param name="columns">have </param>?
            /// <param name="s1Round">The number of scroll commands issued when testing whether scrolling is possible </param>
            /// <param name="roundMilliseconds">Scroll command interval milliseconds</param>
            /// <param name="s2Round">The number of scroll commands issued when scrolling through a full page </param>
            /// <param name="s3Scale">Fine-tune the parameter that controls the upper boundary of the first line distance during scrolling</param>
            /// <param name="logger"></param>
            /// <param name="ct"></param>
            internal GridEnumerator(GameRuntime runtime, GridScreen owner, Rect roi, int columns, GridScroller gridScroller, CancellationToken ct)
            {
                this._runtime = runtime;
                this.owner = owner;
                this.roi = roi;
                this.ct = ct;
                this.columns = columns;
                this.gridScroller = gridScroller;
            }

            /// <summary>
            /// Pure cv method to obtain
            /// Returns all GridItems unsorted
            /// </summary>
            /// <param name="src"></param>
            /// <param name="columns"></param>
            /// <param name="findContoursAlpha"></param>
            /// <returns></returns>
            public static IEnumerable<Rect> GetGridItems(Mat src, int columns, bool findContoursAlpha = false)
            {
                Point[][] contours = findContoursAlpha ? FindContoursAlpha(src) : FindContours(src);

                IEnumerable<Point[]> Crop()
                {
                    foreach (var contour in contours)
                    {
                        Rect rect = Cv2.BoundingRect(contour);

                        // Remove the dot in the upper right corner
                        var topRightPoints = contour.Where(p => (p.X - rect.X) > (rect.Width * 0.60) && (p.Y - rect.Y) < (rect.Height * 0.28));

                        yield return contour.Except(topRightPoints).ToArray();
                    }
                }

                contours = Crop().ToArray();

                //foreach (var c in contours)
                //{
                //    RotatedRect rect = Cv2.MinAreaRect(c);
                //    Point2f[] rectPoints = rect.Points();
                //    Point[] rectPointsInt = Array.ConvertAll(rectPoints, p => new Point((int)p.X, (int)p.Y));
                //    // Draw the smallest circumscribed rotating rectangle on the image
                //    for (int i = 0; i < 4; i++)
                //    {
                //        Cv2.Line(src, rectPointsInt[i], rectPointsInt[(i + 1) % 4], Scalar.Pink, 2);
                //    }
                //}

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
                        return Math.Abs((float)r.Width / r.Height - 0.81) < 0.03; // Filter by shape
                    }).ToArray();

                IEnumerable<Rect> boxes = contours.Select(Cv2.BoundingRect);

                //if (boxes.Count() != 32)
                //{
                //    src.DrawContours(contours, -1, Scalar.Red);
                //    foreach (Rect box in boxes)
                //    {
                //        Cv2.Rectangle(src, box.TopLeft, box.BottomRight, Scalar.AliceBlue);
                //    }
                //    Cv2.ImShow("src", src);
                //    Cv2.WaitKey();
                //    Cv2.DestroyAllWindows();
                //}

                return boxes;
            }

            /// <summary>
            /// For example, the background of the "Decompose Holy Relic" interface is a solid color, and the outline can be extracted using a simple algorithm
            /// </summary>
            /// <param name="src"></param>
            /// <returns></returns>
            public static Point[][] FindContours(Mat src)
            {
                using Mat grey = src.CvtColor(ColorConversionCodes.BGR2GRAY);
                //Cv2.ImShow("grey", grey);

                using Mat canny = grey.Canny(20, 40);
                //Cv2.ImShow("canny", canny);
                //Cv2.WaitKey();

                //Close operation to glue some broken edges
                //Limitations: Tinari's ears are too long and are connected to another icon directly above. The closed operation here will connect the last gap. The outline cannot be separated by the brightness edge alone...
                //todo: use avatar recognition, remove the avatar first
                using Mat closeKernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(5, 5));
                using Mat close = canny.MorphologyEx(MorphTypes.Close, closeKernel);
                //Cv2.ImShow("close", close);
                //Cv2.WaitKey();

                Cv2.FindContours(close, out Point[][] contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxNone, null);
                return contours;
            }

            /*
             * The scribing algorithm parameters given by hutaofisher seem to have a better effect on meshing. They are to be applied.
                gray = cv2.cvtColor(img, cv2.COLOR_BGR2GRAY)
                canny = cv2.Canny(gray, 25, 50)
                hough = cv2.HoughLinesP(canny, 1, np.pi / 180, threshold=500, minLineLength=200, maxLineGap=400)
             */

            /// <summary>
            /// The background of the backpack interface is made by blurring the picture before opening the interface + black and white gradient filter + watermark superposition in the upper left corner.
            /// If you allow colorful input and allow click highlighting, it will be complicated to process.
            /// <para>So this Alpha version method is left here just to explain:
            /// The more you think about algorithms, the more you will find that the capabilities of traditional algorithms have limits.
            /// Since it is a game screen, it is better to try to get a noise-free screen when inputting</para>
            /// </summary>
            /// <param name="src"></param>
            /// <returns></returns>
            public static Point[][] FindContoursAlpha(Mat src)
            {
                Point[][] contours;
                void getLine(Mat edge, Scalar color)
                {
                    using Mat threshold = edge.Threshold(30, 255, ThresholdTypes.Binary);
                    LineSegmentPoint[] lines = threshold.HoughLinesP(1, (Cv2.PI / 180) / 4, 100, maxLineGap: 3);
                    lines = lines.Where(l => (Math.Abs(l.P1.X - l.P2.X) == 0) || (Math.Abs(l.P1.Y - l.P2.Y) == 0)).ToArray();
                    foreach (var line in lines)
                    {
                        Cv2.Line(src, line.P1, line.P2, color, 1);
                    }
                }

                Mat Laplacian(Mat src)
                {
                    //Laplacian
                    //Canny's sobel operator is too biased towards horizontal and vertical directions, and will cause bifurcation where the noise interference is too strong.
                    using Mat laplacian = src.Laplacian(MatType.CV_64F, ksize: 3);
                    Mat result = laplacian.ConvertScaleAbs();
                    return result;
                }

                using Mat edge = new Mat(src.Size(), MatType.CV_8UC1);
                edge.SetTo(0);

                //In addition to lightness, saturation is also taken into consideration
                //In addition, the noise caused by chroma is too much, so I don’t use it, but in fact, in some places, the edges of chroma are much better than the edges of the other two dimensions.
                using Mat hsv = src.CvtColor(ColorConversionCodes.BGR2HSV);

                using Mat satChannel = hsv.ExtractChannel(1);
                //Cv2.ImShow("satChannel", satChannel);
                using Mat satEdge = Laplacian(satChannel);
                Cv2.BitwiseOr(satEdge, edge, edge);
                //Cv2.ImShow("satEdge", satEdge);
                //getLine(satEdge, Scalar.Red);

                using Mat valChannel = hsv.ExtractChannel(2);
                //Cv2.ImShow("valChannel", valChannel);
                using Mat valEdge = Laplacian(valChannel);
                Cv2.BitwiseOr(valEdge, edge, edge);
                //Cv2.ImShow("valEdge", valEdge);
                //getLine(valEdge, Scalar.Lime);

                //Cv2.WaitKey();
                //Cv2.ImShow("edge", edge);
                //Cv2.WaitKey();

                //Gaussian blur facilitates noise removal
                //But after all, it is blurry, the outline will be expanded, and it is difficult to say that it is a uniform expansion.
                using Mat blurred = edge.GaussianBlur(new Size(3, 3), 0.5);
                //Cv2.ImShow("blurred", blurred);
                //Cv2.WaitKey();

                //Merge the edges of brightness and saturation and then binarize them
                Mat threshold = blurred.Threshold(50, 255, ThresholdTypes.Binary);
                //Cv2.ImShow("threshold", threshold);
                //Cv2.WaitKey();

                /*
                 * If you don’t need Gaussian blur to remove noise points, you can also do some morphological operations yourself.
                 * Some edges will be better than Gaussian
                //Discard the outline that is too small
                //Cv2.FindContours(threshold, out contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple, null);
                contours = contours.Where(c =>
                {
                    Rect rect = Cv2.BoundingRect(c);
                    if ((rect.Width > 10) || (rect.Height > 10))
                    {
                        return true;
                    }
                    return false;
                }).ToArray();
                threshold.SetTo(0);
                threshold.DrawContours(contours, -1, Scalar.White, thickness: 1);
                Cv2.ImShow("threshold", threshold);
                Cv2.WaitKey();

                //Closing operation to glue some broken edges
                using Mat closeKernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(5, 5));
                using Mat close = threshold.MorphologyEx(MorphTypes.Close, closeKernel);
                Cv2.ImShow("close", close);
                Cv2.WaitKey();

                //Because the opening operation to be done later will remove the burrs, but the edges that are too thin will be corroded together, so find and fill the outline
                Cv2.FindContours(close, out contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple, null);
                close.DrawContours(contours, -1, Scalar.White, thickness: -1);
                Cv2.ImShow("close", close);
                Cv2.WaitKey();

                //Open operation to remove burrs
                using Mat openKernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(5, 5));
                using Mat open = close.MorphologyEx(MorphTypes.Open, openKernel);
                Cv2.ImShow("open", open);
                Cv2.WaitKey();
                */

                //Get noisy edges
                Cv2.FindContours(threshold, out contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxNone, null);

                return contours;
            }

            /// <summary>
            /// Cluster Rects results into Cells and optimize them
            /// </summary>
            /// <param name="mat"></param>
            /// <param name="rects"></param>
            /// <param name="threshold"></param>
            /// <returns></returns>
            public static IEnumerable<GridCell> PostProcess(Mat mat, IEnumerable<Rect> rects, int threshold)
            {
                List<Rect> rectList = rects.ToList();
                if (!rectList.Any())
                {
                    return [];
                }
                // Fix leaks based on clustering results...
                List<GridCell> cells = GridCell.ClusterToCells(rectList, threshold).ToList();
                NormalizeOversizedRecognizedCells(mat, cells, threshold);
                GridCell.FillMissingGridCells(ref cells);
                FillExtraBottomRow(mat, ref cells);

                // There may be too much added at the end, so throw away the ones with inconsistent bottom colors... // PS: Some members of the group directly use the bottom color to identify, and the effect is good.
                var result = cells.ToList();
                foreach (var cell in cells.Where(c => c.IsPhantom))
                {
                    // The phantom grid is generated by interpolation. At low resolution, the coordinates may be out of bounds and discarded directly.
                    if (cell.Rect.X < 0 || cell.Rect.Y < 0 ||
                        cell.Rect.X + cell.Rect.Width > mat.Cols ||
                        cell.Rect.Y + cell.Rect.Height > mat.Rows)
                    {
                        result.Remove(cell);
                        continue;
                    }
                    using Mat cellMat = mat.SubMat(cell.Rect);
                    using Mat bottom = cellMat.GetGridBottom();
                    if (!IsCorrectBottomColor(bottom))
                    {
                        result.Remove(cell);
                    }
                }

                return result;
            }

            /// <summary>
            /// The white check box sometimes makes the border of the directly recognized grid too large. It must first be shrunk to the standard size of the current page and then fill in the phantom grid.
            /// </summary>
            private static void NormalizeOversizedRecognizedCells(Mat mat, List<GridCell> cells, int threshold)
            {
                if (cells.Count < 3)
                {
                    return;
                }

                int standardWidth = Median(cells.Select(c => c.Rect.Width));
                int standardHeight = Median(cells.Select(c => c.Rect.Height));
                int tolerance = Math.Max(2, threshold / 4);
                foreach (GridCell cell in cells.Where(c => !c.IsPhantom))
                {
                    if (cell.Rect.Width <= standardWidth + tolerance && cell.Rect.Height <= standardHeight + tolerance)
                    {
                        continue;
                    }

                    double centerX = cell.Rect.X + cell.Rect.Width / 2d;
                    double centerY = cell.Rect.Y + cell.Rect.Height / 2d;
                    int x = (int)Math.Round(centerX - standardWidth / 2d, MidpointRounding.AwayFromZero);
                    int y = (int)Math.Round(centerY - standardHeight / 2d, MidpointRounding.AwayFromZero);
                    cell.Rect = new Rect(x, y, standardWidth, standardHeight).ClampTo(mat);
                }
            }

            private static int Median(IEnumerable<int> values)
            {
                int[] sorted = values.OrderBy(v => v).ToArray();
                int middle = sorted.Length / 2;
                if (sorted.Length % 2 == 1)
                {
                    return sorted[middle];
                }

                return (int)Math.Round((sorted[middle - 1] + sorted[middle]) / 2d, MidpointRounding.AwayFromZero);
            }

            /// <summary>
            /// When there is still enough space below the existing grid row, an additional row of phantom grids is extrapolated based on the current row spacing and column spacing.
            /// The inferred grid will continue to pass <see cref="IsCorrectBottomColor(Mat, int)"/> for bottom color verification in subsequent processes.
            /// </summary>
            /// <param name="mat">Current grid ROI image. </param>
            /// <param name="cells">The currently recognized and completed grid cells. </param>
            private static void FillExtraBottomRow(Mat mat, ref List<GridCell> cells)
            {
                if (cells.Count <= 0)
                {
                    return;
                }

                var rows = cells
                    .GroupBy(c => c.RowNum)
                    .Select(g => new
                    {
                        RowNum = g.Key,
                        Y = g.Average(c => c.Rect.Y),
                        Height = g.Average(c => c.Rect.Height)
                    })
                    .OrderBy(row => row.RowNum)
                    .ToList();
                if (rows.Count < 2)
                {
                    return;
                }

                var rowSpacings = rows
                    .Zip(rows.Skip(1), (previous, next) => next.Y - previous.Y - previous.Height)
                    .Where(spacing => spacing >= 0)
                    .ToList();
                if (rowSpacings.Count == 0)
                {
                    return;
                }

                double avgWidth = cells.Average(c => c.Rect.Width);
                double avgHeight = cells.Average(c => c.Rect.Height);
                double avgRowSpacing = rowSpacings.Average();
                var lastRow = rows[^1];
                double nextY = lastRow.Y + lastRow.Height + avgRowSpacing;
                if (nextY + avgHeight > mat.Rows)
                {
                    return;
                }

                double avgColSpacing;
                {
                    var colSpacings = new List<double>();
                    foreach (var row in cells.GroupBy(c => c.RowNum))
                    {
                        foreach (var pair in row.OrderBy(c => c.ColNum).Zip(row.OrderBy(c => c.ColNum).Skip(1)))
                        {
                            if (pair.Second.ColNum != pair.First.ColNum + 1)
                            {
                                continue;
                            }

                            double spacing = pair.Second.Rect.X - pair.First.Rect.X - pair.First.Rect.Width;
                            if (spacing >= 0)
                            {
                                colSpacings.Add(spacing);
                            }
                        }
                    }

                    avgColSpacing = colSpacings.Count == 0 ? 0 : colSpacings.Average();
                }

                double avgLeft = cells.Average(c => c.Rect.X - (avgWidth + avgColSpacing) * c.ColNum);
                int rowNum = cells.Max(c => c.RowNum) + 1;
                int maxColNum = cells.Max(c => c.ColNum);
                for (int colNum = 0; colNum <= maxColNum; colNum++)
                {
                    int x = (int)Math.Round(avgLeft + (avgWidth + avgColSpacing) * colNum, MidpointRounding.AwayFromZero);
                    int y = (int)Math.Round(nextY, MidpointRounding.AwayFromZero);
                    int width = (int)Math.Round(avgWidth, MidpointRounding.AwayFromZero);
                    int height = (int)Math.Round(avgHeight, MidpointRounding.AwayFromZero);
                    GridCell cell = new GridCell(new Rect(x, y, width, height))
                    {
                        ColNum = colNum,
                        RowNum = rowNum,
                        IsPhantom = true
                    };
                    cells.Add(cell);
                }
            }

            public async ValueTask<bool> MoveNextAsync()
            {
                if (this.currentPage == null || this.currentPage.ItemRects.Count < 1)
                {
                    ImageRegion? imageRegion = null;
                    try
                    {
                        if (this.currentPage != null)   // Scroll down after traversing the current page
                        {
                            using var ra4 = this._runtime.CaptureToRectArea();
                            ra4.MoveTo(this.roi.X + this.roi.Width / 2, this.roi.Y + this.roi.Height / 2);
                            await this._runtime.Delay(300, ct);

                            owner.OnBeforeScroll?.Invoke();
                            if (!await this.gridScroller.TryVerticalScollDown((src, columns) => GetGridItems(src, columns)))
                            {
                                return false;
                            }

                            using ImageRegion ra = this._runtime.CaptureToRectArea();
                            imageRegion = ra.DeriveCrop(this.roi);
                        }
                        else
                        {
                            using ImageRegion ra = this._runtime.CaptureToRectArea();
                            imageRegion = ra.DeriveCrop(this.roi);
                        }

                        var rects = GetGridItems(imageRegion.SrcMat, this.columns);
                        var cells = PostProcess(imageRegion.SrcMat, rects, (int)(0.025 * this.roi.Height));

                        if (!cells.Any())
                        {
                            imageRegion.Dispose();
                            return false;
                        }

                        this.currentPage?.PageRegion?.Dispose();
                        this.currentPage = new Page(imageRegion, new Queue<Rect>(cells.OrderBy(c => c.RowNum).ThenBy(c => c.ColNum).Select(c => c.Rect)));

                        owner.OnAfterTurnToNewPage?.Invoke(Tuple.Create(imageRegion, cells.Select(c => Tuple.Create(c.Rect, c.IsPhantom))));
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

            /// <summary>
            /// Compare colors using mean
            /// </summary>
            public static bool IsCorrectBottomColor(Mat image, int tolerance = 30)
            {
                if (image.Empty())
                    throw new ArgumentException("Input image is empty");

                Scalar bgrColor = new Scalar(0xdc, 0xe5, 0xe9);

                //When used on the compositing station, if the name is too long, it will affect the color comparison. Here, the name area is deducted from the rectangle, and only the remaining mouth-shaped border is used to compare colors.
                using Mat mask = new Mat(image.Size(), MatType.CV_8UC1, new Scalar(255));
                Rect ignoredRect = new Rect(6, 0, 113, 21).ClampTo(image);
                if (ignoredRect.Width > 0 && ignoredRect.Height > 0)
                {
                    using Mat ignoredMask = mask.SubMat(ignoredRect);
                    ignoredMask.SetTo(0);
                }

                if (Cv2.CountNonZero(mask) == 0)
                {
                    return false;
                }

                // After ignoring the main text area, the remaining bottom background is used to calculate the average color.
                Scalar meanColor = Cv2.Mean(image, mask);

                // Calculate the difference between the average color and the target color
                double diff = Math.Abs(meanColor.Val0 - bgrColor.Val0) +
                              Math.Abs(meanColor.Val1 - bgrColor.Val1) +
                              Math.Abs(meanColor.Val2 - bgrColor.Val2);

                return diff <= tolerance * 3;
            }

            public ValueTask DisposeAsync()
            {
                this.currentPage?.PageRegion?.Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }
}
