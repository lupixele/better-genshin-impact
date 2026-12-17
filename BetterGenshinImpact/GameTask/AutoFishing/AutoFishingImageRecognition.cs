using BetterGenshinImpact.Core.Recognition.OpenCv;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace BetterGenshinImpact.GameTask.AutoFishing
{
    public class AutoFishingImageRecognition
    {
        /// <summary>
        /// Fishing strip rectangle recognition
        /// </summary>
        /// <param name="src"></param>
        /// <returns></returns>
        public static List<Rect>? GetFishBarRect(Mat src)
        {
            try
            {
                // The yellow color of the tie frame is: RGB 255, 255, 192 ~ HSV 43, 63, 255
                // var testPixel = src.At<Vec3b>(105, 968); // Note that it is (Y, X)
                // using Mat rgbMat = src.CvtColor(ColorConversionCodes.BGR2HSV_FULL);
                // var testPixelHSV = rgbMat.At<Vec3b>(105, 968); // Note that it is (Y, X)
                Scalar hsv = OpenCvCommonHelper.CommonHSV2OpenCVHSVFull(new Scalar(60, 0.25, 1.00));
                var lowYellow = new Scalar(hsv.Val0 - 3, hsv.Val1 - 20, hsv.Val2 - 10);
                var highYellow = new Scalar(hsv.Val0 + 3.5, hsv.Val1 + 40, hsv.Val2);
                using Mat mask = OpenCvCommonHelper.InRangeHsvFull(src, lowYellow, highYellow);

                using Mat threshold = mask.Threshold(0, 255, ThresholdTypes.Binary); //binarization

                Cv2.FindContours(threshold, out var contours, out _, RetrievalModes.External,
                    ContourApproximationModes.ApproxSimple, null);
                if (contours.Length > 0)
                {
                    contours = contours.Where(c => Cv2.MinAreaRect(c).Angle % 45 <= 1).ToArray();  // Eliminate oblique ones; the edge of the arrow is at a 45-degree angle. When the cursor is close to the arrows on both sides, the minimum circumference of the arrow is 45 degrees.
                    List<Rect> boxes = contours.Select(Cv2.BoundingRect).ToList();
                    Rect widest = boxes.OrderBy(b => b.Width).LastOrDefault();  // Take the widest one as the benchmark
                    if (widest == default)
                    {
                        return null;
                    }
                    boxes = boxes.Where(r => Math.Abs((widest.Y + widest.Height / 2) - (r.Y + r.Height / 2)) < widest.Height / 5)   // keep a horizontal line
                        .Where(r => Math.Abs(widest.Height - r.Height) < (widest.Height / 3) && r.Width > (widest.Height / 4)).ToList();  // Eliminate those with too large height differences and those with too small widths
                    return boxes;
                }
            }
            catch (Exception e)
            {
                Debug.WriteLine(e);
            }

            return null;
        }

        /// <summary>
        /// Match the text area "The fish takes the bait!"
        /// </summary>
        /// <param name="src"></param>
        /// <param name="liftingWordsAreaRect"></param>
        /// <returns></returns>
        public static Rect? MatchFishBiteWords(Mat src, Rect liftingWordsAreaRect)
        {
            using Mat rgb = src.CvtColor(ColorConversionCodes.BGR2RGB);
            var lowPurple = new Scalar(253, 253, 253);
            var highPurple = new Scalar(255, 255, 255);
            using Mat purple = rgb.InRange(lowPurple, highPurple);
            using Mat threshold = purple.Threshold(0, 255, ThresholdTypes.Binary);
            var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(20, 20),
                new Point(-1, -1));
            using Mat dilate = threshold.Dilate(kernel); //Expansion

            Cv2.FindContours(dilate, out var contours, out _, RetrievalModes.External,
                ContourApproximationModes.ApproxSimple, null);
            if (contours.Length > 0)
            {
                var boxes = contours.Select(Cv2.BoundingRect);
                var rects = boxes.ToList();
                if (rects.Count > 1)
                {
                    rects.Sort((a, b) => b.Height.CompareTo(a.Height));
                }

                //VisionContext.Instance().DrawContent.PutRect("FishBiteTipsDebug",
                //    rects[0].ToWindowsRectangleOffset(liftingWordsAreaRect.X, liftingWordsAreaRect.Y)
                //        .ToRectDrawable());
                if (rects[0].Height < src.Height
                    && rects[0].Width * 1.0 / rects[0].Height >= 3 // Aspect ratio judgment
                    && liftingWordsAreaRect.Width > rects[0].Width * 3 // The text range is 3 times smaller than the fishing bar range
                    && liftingWordsAreaRect.Width * 1.0 / 2 > rects[0].X // The central axis is judged left
                    && liftingWordsAreaRect.Width * 1.0 / 2 < rects[0].X + rects[0].Width) // Central axis judgment right
                {
                    return rects[0];
                }
            }

            return null;
        }
    }
}