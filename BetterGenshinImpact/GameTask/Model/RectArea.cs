// using BetterGenshinImpact.Core.Recognition;
// using BetterGenshinImpact.Core.Recognition.OCR;
// using BetterGenshinImpact.Core.Recognition.OpenCv;
// using BetterGenshinImpact.Helpers;
// using BetterGenshinImpact.Helpers.Extensions;
// using BetterGenshinImpact.View.Drawable;
// using OpenCvSharp;
// using OpenCvSharp.Extensions;
// using Sdcb.PaddleOCR;
// using System;
// using System.Collections.Generic;
// using System.Drawing;
// using System.Linq;
// using System.Text.RegularExpressions;
// using Point = OpenCvSharp.Point;
//
// namespace BetterGenshinImpact.GameTask.Model;
//
// /// <summary>
// /// A certain rectangular area or point on the screen, convenient for identification and coordinate system conversion
// /// The general level is as follows:
// /// Desktop -> Window capture area -> Rectangular area within the window -> Image area recognized within the rectangular area
// /// </summary>
// [Serializable]
// public class RectArea : IDisposable
// {
//     /// <summary>
//     /// The current coordinate system level it belongs to
//     /// desktop = 0
//     /// game window = 1
//     /// The top level must be the desktop
//     /// Desktop -> GameCaptureArea -> Part -> ?
//     /// </summary>
//     public int CoordinateLevelNum { get; set; } = 0;
//
//     public int X { get; set; }
//     public int Y { get; set; }
//     public int Width { get; set; }
//     public int Height { get; set; }
//
//     public RectArea? Owner { get; set; }
//
//     private Bitmap? _srcBitmap;
//     private Mat? _srcMat;
//     private Mat? _srcGreyMat;
//
//     public Bitmap SrcBitmap
//     {
//         get
//         {
//             if (_srcBitmap != null)
//             {
//                 return _srcBitmap;
//             }
//
//             if (_srcMat == null)
//             {
//                 throw new Exception("SrcBitmap and SrcMat cannot be empty at the same time");
//             }
//
//             _srcBitmap = _srcMat.ToBitmap();
//             return _srcBitmap;
//         }
//     }
//
//     public Mat SrcMat
//     {
//         get
//         {
//             if (_srcMat != null)
//             {
//                 return _srcMat;
//             }
//
//             if (_srcBitmap == null)
//             {
//                 throw new Exception("SrcBitmap and SrcMat cannot be empty at the same time");
//             }
//
//             _srcMat = _srcBitmap.ToMat();
//             return _srcMat;
//         }
//     }
//
//     public Mat SrcGreyMat
//     {
//         get
//         {
//             _srcGreyMat ??= new Mat();
//             Cv2.CvtColor(SrcMat, _srcGreyMat, ColorConversionCodes.BGR2GRAY);
//             return _srcGreyMat;
//         }
//     }
//
//     /// <summary>
//     /// Store the result text of OCR recognition
//     /// </summary>
//     public string Text { get; set; } = string.Empty;
//
//     public RectArea()
//     {
//     }
//
//     public RectArea(int x, int y, int width, int height, RectArea? owner = null)
//     {
//         X = x;
//         Y = y;
//         Width = width;
//         Height = height;
//         Owner = owner;
//         CoordinateLevelNum = owner?.CoordinateLevelNum + 1 ?? 0;
//     }
//
//     public RectArea(Bitmap bitmap, int x, int y, RectArea? owner = null) : this(x, y, 0, 0, owner)
//     {
//         _srcBitmap = bitmap;
//         Width = bitmap.Width;
//         Height = bitmap.Height;
//     }
//
//     public RectArea(Mat mat, int x, int y, RectArea? owner = null) : this(x, y, 0, 0, owner)
//     {
//         _srcMat = mat;
//         Width = mat.Width;
//         Height = mat.Height;
//     }
//
//     public RectArea(Mat mat, Point p, RectArea? owner = null) : this(mat, p.X, p.Y, owner)
//     {
//     }
//
//     public RectArea(Rect rect, RectArea? owner = null) : this(rect.X, rect.Y, rect.Width, rect.Height, owner)
//     {
//     }
//
//     //public RectArea(Mat mat, RectArea? owner = null)
//     //{
//     //    _srcMat = mat;
//     //    X = 0;
//     //    Y = 0;
//     //    Width = mat.Width;
//     //    Height = mat.Height;
//     //    Owner = owner;
//     //    CoordinateLevelNum = owner?.CoordinateLevelNum + 1 ?? 0;
//     //}
//
//     public Rect ConvertRelativePositionTo(int coordinateLevelNum)
//     {
//         int newX = X, newY = Y;
//         var father = Owner;
//         while (true)
//         {
//             if (father == null)
//             {
//                 throw new Exception("The corresponding coordinate system cannot be found");
//             }
//
//             if (father.CoordinateLevelNum == coordinateLevelNum)
//             {
//                 break;
//             }
//
//             newX += father.X;
//             newY += father.Y;
//
//             father = father.Owner;
//         }
//
//         return new Rect(newX, newY, Width, Height);
//     }
//
//     public Rect ConvertRelativePositionToDesktop()
//     {
//         return ConvertRelativePositionTo(0);
//     }
//
//     public Rect ConvertRelativePositionToCaptureArea()
//     {
//         return ConvertRelativePositionTo(1);
//     }
//
//     public Rect ToRect()
//     {
//         return new Rect(X, Y, Width, Height);
//     }
//
//     public bool PositionIsInDesktop()
//     {
//         return CoordinateLevelNum == 0;
//     }
//
//     public bool IsEmpty()
//     {
//         return Width == 0 && Height == 0 && X == 0 && Y == 0;
//     }
//
//     /// <summary>
//     /// Semantic packaging
//     /// </summary>
//     /// <returns></returns>
//     public bool IsExist()
//     {
//         return !IsEmpty();
//     }
//
//     public bool HasImage()
//     {
//         return _srcBitmap != null || _srcMat != null;
//     }
//
//     /// <summary>
//     /// Find the optimal recognition object in this area
//     /// </summary>
//     /// <param name="ro"></param>
//     /// <param name="successAction">What to do after successfully finding </param>
//     /// <param name="failAction">What to do after failure</param>
//     /// <returns>Returns the optimal recognition result RectArea</returns>
//     /// <exception cref="Exception"></exception>
//     public RectArea Find(RecognitionObject ro, Action<RectArea>? successAction = null, Action? failAction = null)
//     {
//         if (!HasImage())
//         {
//             throw new Exception("There is no image content in the current object and the Find operation cannot be completed");
//         }
//
//         if (ro == null)
//         {
//             throw new Exception("The identification object cannot be null");
//         }
//
//         if (RecognitionTypes.TemplateMatch.Equals(ro.RecognitionType))
//         {
//             Mat roi;
//             Mat? template;
//             if (ro.Use3Channels)
//             {
//                 template = ro.TemplateImageMat;
//                 roi = SrcMat;
//                 Cv2.CvtColor(roi, roi, ColorConversionCodes.BGRA2BGR);
//             }
//             else
//             {
//                 template = ro.TemplateImageGreyMat;
//                 roi = SrcGreyMat;
//             }
//
//             if (template == null)
//             {
//                 throw new Exception($"[TemplateMatch] The template image identifying object {ro.Name} cannot be null");
//             }
//
//             if (ro.RegionOfInterest != Rect.Empty)
//             {
//                 // TODO roi can be cached
//                 // if (!(0 <= ro.RegionOfInterest.X && 0 <= ro.RegionOfInterest.Width && ro.RegionOfInterest.X + ro.RegionOfInterest.Width <= roi.Cols
//                 //       && 0 <= ro.RegionOfInterest.Y && 0 <= ro.RegionOfInterest.Height && ro.RegionOfInterest.Y + ro.RegionOfInterest.Height <= roi.Rows))
//                 // {
//                 // Logger.LogError("Input image {W1}x{H1}, template ROI position {X2}x{Y2}, area {H2}x{W2}, boundary overflow!", roi.Width, roi.Height, ro.RegionOfInterest.X, ro.RegionOfInterest.Y, ro.RegionOfInterest.Width, ro.RegionOfInterest.Height);
//                 // }
//                 roi = new Mat(roi, ro.RegionOfInterest);
//             }
//
//             var p = MatchTemplateHelper.MatchTemplate(roi, template, ro.TemplateMatchMode, ro.MaskMat, ro.Threshold);
//             if (p != new Point())
//             {
//                 var newRa = new RectArea(template.Clone(), p.X + ro.RegionOfInterest.X, p.Y + ro.RegionOfInterest.Y, this);
//                 if (ro.DrawOnWindow && !string.IsNullOrEmpty(ro.Name))
//                 {
//                     VisionContext.Instance().DrawContent.PutRect(ro.Name, newRa
//                         .ConvertRelativePositionToCaptureArea()
//                         .ToRectDrawable(ro.DrawOnWindowPen, ro.Name));
//                 }
//
//                 successAction?.Invoke(newRa);
//                 return newRa;
//             }
//             else
//             {
//                 if (ro.DrawOnWindow && !string.IsNullOrEmpty(ro.Name))
//                 {
//                     VisionContext.Instance().DrawContent.RemoveRect(ro.Name);
//                 }
//
//                 failAction?.Invoke();
//                 return new RectArea();
//             }
//         }
//         else if (RecognitionTypes.OcrMatch.Equals(ro.RecognitionType))
//         {
//             if (ro.AllContainMatchText.Count == 0 && ro.OneContainMatchText.Count == 0 && ro.RegexMatchText.Count == 0)
//             {
//                 throw new Exception($"[OCR]The matching text of the recognition object {ro.Name} cannot be all empty");
//             }
//
//             var roi = SrcGreyMat;
//             if (ro.RegionOfInterest != Rect.Empty)
//             {
//                 roi = new Mat(SrcGreyMat, ro.RegionOfInterest);
//             }
//
//             var result = OcrFactory.Paddle.OcrResult(roi);
//             var text = StringUtils.RemoveAllSpace(result.Text);
//             //Replace possibly erroneous text
//             foreach (var entry in ro.ReplaceDictionary)
//             {
//                 foreach (var replaceStr in entry.Value)
//                 {
//                     text = text.Replace(replaceStr, entry.Key);
//                 }
//             }
//
//             int successContainCount = 0, successRegexCount = 0;
//             bool successOneContain = false;
//             //Include matching. Success is achieved only if all are included.
//             foreach (var s in ro.AllContainMatchText)
//             {
//                 if (text.Contains(s))
//                 {
//                     successContainCount++;
//                 }
//             }
//
//             // Contains a match. If it contains one, it will be successful.
//             foreach (var s in ro.OneContainMatchText)
//             {
//                 if (text.Contains(s))
//                 {
//                     successOneContain = true;
//                     break;
//                 }
//             }
//
//             // Regular matching
//             foreach (var re in ro.RegexMatchText)
//             {
//                 if (Regex.IsMatch(text, re))
//                 {
//                     successRegexCount++;
//                 }
//             }
//
//             if (successContainCount == ro.AllContainMatchText.Count
//                 && successRegexCount == ro.RegexMatchText.Count
//                 && (ro.OneContainMatchText.Count == 0 || successOneContain))
//             {
//                 var newRa = new RectArea(roi, X + ro.RegionOfInterest.X, Y + ro.RegionOfInterest.Y, this);
//                 if (ro.DrawOnWindow && !string.IsNullOrEmpty(ro.Name))
//                 {
//                     VisionContext.Instance().DrawContent.PutOrRemoveRectList(ro.Name, result.ToRectDrawableListOffset(ro.RegionOfInterest.X, ro.RegionOfInterest.Y));
//                 }
//
//                 successAction?.Invoke(newRa);
//                 return newRa;
//             }
//             else
//             {
//                 if (ro.DrawOnWindow && !string.IsNullOrEmpty(ro.Name))
//                 {
//                     VisionContext.Instance().DrawContent.RemoveRect(ro.Name);
//                 }
//
//                 failAction?.Invoke();
//                 return new RectArea();
//             }
//         }
//         else
//         {
//             throw new Exception($"Identification type not supported by RectArea{ro.RecognitionType}");
//         }
//     }
//
//     /// <summary>
//     /// Find the identification object in this area
//     /// Return all found results
//     /// Only supports:
//     /// RecognitionTypes.TemplateMatch
//     /// RecognitionTypes.Ocr
//     /// </summary>
//     /// <param name="ro"></param>
//     /// <param name="successAction">What to do after successfully finding </param>
//     /// <param name="failAction">What to do after failure</param>
//     /// <returns>RectArea List</returns> without embedded images
//     /// <exception cref="Exception"></exception>
//     public List<RectArea> FindMulti(RecognitionObject ro, Action<List<RectArea>>? successAction = null, Action? failAction = null)
//     {
//         if (!HasImage())
//         {
//             throw new Exception("There is no image content in the current object and the Find operation cannot be completed");
//         }
//
//         if (ro == null)
//         {
//             throw new Exception("The identification object cannot be null");
//         }
//
//         if (RecognitionTypes.TemplateMatch.Equals(ro.RecognitionType))
//         {
//             Mat roi;
//             Mat? template;
//             if (ro.Use3Channels)
//             {
//                 template = ro.TemplateImageMat;
//                 roi = SrcMat;
//                 Cv2.CvtColor(roi, roi, ColorConversionCodes.BGRA2BGR);
//             }
//             else
//             {
//                 template = ro.TemplateImageGreyMat;
//                 roi = SrcGreyMat;
//             }
//
//             if (template == null)
//             {
//                 throw new Exception($"[TemplateMatch] The template image identifying object {ro.Name} cannot be null");
//             }
//
//             if (ro.RegionOfInterest != Rect.Empty)
//             {
//                 // TODO roi can be cached
//                 roi = new Mat(roi, ro.RegionOfInterest);
//             }
//
//             var rectList = MatchTemplateHelper.MatchOnePicForOnePic(roi, template, ro.TemplateMatchMode, ro.MaskMat, ro.Threshold);
//             if (rectList.Count > 0)
//             {
//                 var resRaList = rectList.Select(r => this.Derive(r + new Point(ro.RegionOfInterest.X, ro.RegionOfInterest.Y))).ToList();
//
//                 if (ro.DrawOnWindow && !string.IsNullOrEmpty(ro.Name))
//                 {
//                     VisionContext.Instance().DrawContent.PutOrRemoveRectList(ro.Name,
//                         resRaList.Select(ra => ra.ConvertRelativePositionToCaptureArea()
//                             .ToRectDrawable(ro.DrawOnWindowPen, ro.Name)).ToList());
//                 }
//
//                 successAction?.Invoke(resRaList);
//                 return resRaList;
//             }
//             else
//             {
//                 if (ro.DrawOnWindow && !string.IsNullOrEmpty(ro.Name))
//                 {
//                     VisionContext.Instance().DrawContent.RemoveRect(ro.Name);
//                 }
//
//                 failAction?.Invoke();
//                 return [];
//             }
//         }
//         else if (RecognitionTypes.Ocr.Equals(ro.RecognitionType))
//         {
//             var roi = SrcGreyMat;
//             if (ro.RegionOfInterest != Rect.Empty)
//             {
//                 roi = new Mat(SrcGreyMat, ro.RegionOfInterest);
//             }
//
//             var result = OcrFactory.Paddle.OcrResult(roi);
//
//             if (result.Regions.Length > 0)
//             {
//                 var resRaList = result.Regions.Select(r =>
//                 {
//                     var newRa = this.Derive(r.Rect.BoundingRect() + new Point(ro.RegionOfInterest.X, ro.RegionOfInterest.Y));
//                     newRa.Text = r.Text;
//                     return newRa;
//                 }).ToList();
//                 if (ro.DrawOnWindow && !string.IsNullOrEmpty(ro.Name))
//                 {
//                     VisionContext.Instance().DrawContent.PutOrRemoveRectList(ro.Name, result.ToRectDrawableListOffset(ro.RegionOfInterest.X, ro.RegionOfInterest.Y));
//                 }
//
//                 successAction?.Invoke(resRaList);
//                 return resRaList;
//             }
//             else
//             {
//                 if (ro.DrawOnWindow && !string.IsNullOrEmpty(ro.Name))
//                 {
//                     VisionContext.Instance().DrawContent.RemoveRect(ro.Name);
//                 }
//
//                 failAction?.Invoke();
//                 return [];
//             }
//         }
//         else
//         {
//             throw new Exception($"RectArea multi-target recognition does not support the recognition type{ro.RecognitionType}");
//         }
//     }
//
//     /// <summary>
//     /// Find the recognition object and click the center
//     /// </summary>
//     /// <param name="ro"></param>
//     /// <returns></returns>
//     public RectArea ClickCenter(RecognitionObject ro)
//     {
//         var ra = Find(ro);
//         if (!ra.IsEmpty())
//         {
//             ra.ClickCenter();
//         }
//
//         return ra;
//     }
//
//     /// <summary>
//     ///Click the center of the current object
//     /// </summary>
//     public void ClickCenter()
//     {
//         //Convert the coordinate system to the desktop and click
//         if (CoordinateLevelNum == 0)
//         {
//             ToRect().ClickCenter();
//         }
//         else
//         {
//             ConvertRelativePositionToDesktop().ClickCenter();
//         }
//     }
//
//     /// <summary>
//     /// Crop image
//     /// </summary>
//     /// <param name="rect"></param>
//     /// <returns></returns>
//     public RectArea Crop(Rect rect)
//     {
//         return new RectArea(SrcMat[rect], rect.X, rect.Y, this);
//     }
//
//     /// <summary>
//     /// Derived area (no image)
//     /// </summary>
//     /// <param name="rect"></param>
//     /// <returns></returns>
//     public RectArea Derive(Rect rect)
//     {
//         return new RectArea(rect, this);
//     }
//
//     /// <summary>
//     /// Derive 2x2 area (no image)
//     /// Convenient for clicks
//     /// </summary>
//     /// <param name="x"></param>
//     /// <param name="y"></param>
//     /// <returns></returns>
//     public RectArea DerivePoint(int x, int y)
//     {
//         return new RectArea(new Rect(x, y, 2, 2), this);
//     }
//
//     /// <summary>
//     /// OCR recognition
//     /// </summary>
//     /// <returns>All results</returns>
//     public PaddleOcrResult OcrResult()
//     {
//         return OcrFactory.Paddle.OcrResult(SrcGreyMat);
//     }
//
//     public void Dispose()
//     {
//         _srcGreyMat?.Dispose();
//         _srcMat?.Dispose();
//         _srcBitmap?.Dispose();
//     }
// }
