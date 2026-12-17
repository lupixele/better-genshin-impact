using BetterGenshinImpact.GameTask.AutoFight.Assets;
using BetterGenshinImpact.GameTask.Model.Area;
using OpenCvSharp;
using System;
using System.Linq;
using BetterGenshinImpact.Core.Recognition.OpenCv;
using BetterGenshinImpact.GameTask.AutoFight.Model;

namespace BetterGenshinImpact.GameTask.Common.BgiVision;

/// <summary>
/// Visual recognition - related to skill status
/// </summary>
public static partial class Bv
{
    /// <summary>
    /// Determine whether the specified character's skills are available (ready)
    /// </summary>
    /// <param name="image">Game screenshot</param>
    /// <param name="index">Character Index (1-4)</param>
    /// <param name="isBurst">Whether it is a burst skill (Q)</param>
    /// <returns>true means ready, false means cooling down or unavailable </returns>
    public static bool IsSkillReady(ImageRegion image, int index, bool isBurst)
    {
        if (image == null) return false;
        var avatarRects = AutoFightAssets.Get(image).AvatarIndexRectList;
        if (index < 1 || index > avatarRects.Count) return false;

        // 1. Determine whether it is the currently active role
        bool isActive = IsCharacterActive(image, index);

        if (isActive)
        {
            // 2. Currently active role: identify the status of the skill icon in the bottom center UI
            // Determine by detecting whether there is a white connected domain (number or masked text) in the icon area
            var skillArea = isBurst
                ? new Rect(image.Width * 1809 / 1920, image.Height * 968 / 1080, image.Width * 30 / 1920, image.Height * 15 / 1080)
                : new Rect(image.Width * 1688 / 1920, image.Height * 988 / 1080, image.Width * 22 / 1920, image.Height * 12 / 1080);

            // Perform binarization
            using var mask = OpenCvCommonHelper.Threshold(image.DeriveCrop(skillArea).SrcMat, new Scalar(255, 255, 255));
            using var labels = new Mat();
            using var stats = new Mat();
            using var centroids = new Mat();
            
            // Calculate the number of connected domains. If the number is too large, it means there is a cooling number or lock flag.
            int numLabels = Cv2.ConnectedComponentsWithStats(mask, labels, stats, centroids);

            return numLabels <= 2;
        }
        else
        {
            // 3. Background role: Can only detect whether the burst skill (Q) is full of energy
            if (isBurst)
            {
                // Identify bright energetic rings with the Hough circle transform of the sidebar icon
                var qRects = AutoFightAssets.Get(image).AvatarQRectListMap;
                if (index > qRects.Count) return false;
                var qArea = qRects[index - 1];
                using var grayImage = image.DeriveCrop(qArea).SrcMat.CvtColor(ColorConversionCodes.BGR2GRAY);

                var meanBrightness = Cv2.Mean(grayImage).Val0;
                using var canny = new Mat();
                Cv2.Canny(grayImage, canny, meanBrightness * 0.9, meanBrightness * 2.0);

                // Hough circle transform detection
                var circles = Cv2.HoughCircles(canny, HoughModes.Gradient, 1.2, 20, 90, 25, 25, 34);
                return circles.Length > 0;
            }
            
            return false;
        }
    }

    /// <summary>
    /// Determine whether the character with the specified serial number is the highlight state of the currently active character
    /// </summary>
    /// <param name="image">Game screenshot</param>
    /// <param name="index">Character Index (1-4)</param>
    /// <returns>Is </returns> active?
    private static readonly AvatarActiveCheckContext _avatarActiveCheckContext = new();

    public static bool IsCharacterActive(ImageRegion image, int index)
    {
        var rectList = AutoFightAssets.Get(image).AvatarIndexRectList;
        if (index < 1 || index > rectList.Count) return false;

        // Use the comprehensive judgment logic of PartyAvatarSideIndexHelper (including color comparison, arrow detection, etc.)
        int activeIdx = PartyAvatarSideIndexHelper.GetAvatarIndexIsActiveWithContext(image, rectList.ToArray(), _avatarActiveCheckContext);
        return activeIdx == index;
    }
    
}
