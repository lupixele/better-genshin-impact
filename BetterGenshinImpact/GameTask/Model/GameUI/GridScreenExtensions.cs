using BetterGenshinImpact.Core.Recognition.OCR;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Text;

namespace BetterGenshinImpact.GameTask.Model.GameUI
{
    public static class GridScreenExtensions
    {
        /// <summary>
        /// Get the text at the bottom of the GridItem icon
        /// </summary>
        /// <param name="mat"></param>
        /// <returns></returns>
        public static string GetGridItemIconText(this Mat mat, IOcrService ocrService)
        {
            using Mat subMat = mat.SubMat(mat.Height * 128 / 153, mat.Height * 150 / 153, mat.Width * 5 / 125, mat.Width * 120 / 125);
            using Mat resize = subMat.Resize(new Size(subMat.Width * 2, subMat.Height * 2));
            return ocrService.Ocr(resize);
        }

        /// <summary>
        /// Capture part of the pattern in the Grid icon
        /// </summary>
        /// <param name="mat"></param>
        /// <returns></returns>
        public static Mat GetGridIcon(this Mat mat)
        {
            using Mat resized = mat.Resize(new Size(125, 153));
            return resized.SubMat(0, 125, 0, 125);
        }

        /// <summary>
        /// Capture the bottom part of the Grid icon
        /// </summary>
        /// <param name="mat"></param>
        /// <returns></returns>
        public static Mat GetGridBottom(this Mat mat)
        {
            using Mat resized = mat.Resize(new Size(125, 153));
            return resized.SubMat(126, 153, 0, 125);
        }
    }
}
