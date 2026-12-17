using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Recognition.OpenCv;
using BetterGenshinImpact.GameTask.AutoFight.Assets;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Model;
using BetterGenshinImpact.GameTask.Model.Area;
using Microsoft.Extensions.Logging;
using OpenCvSharp;

namespace BetterGenshinImpact.GameTask.AutoFight.Model;

/// <summary>
/// Some methods for processing the character number on the right side of the main interface
/// </summary>
public class PartyAvatarSideIndexHelper
{
    /// <summary>
    /// The Y-axis tolerance if the character number matches the result of the current template
    /// </summary>
    private static readonly int IndexRectDistanceY = 96;

    /// <summary>
    /// Check current online status
    /// </summary>
    /// <param name="imageRegion"></param>
    /// <returns></returns>
    /// <exception cref="Exception"></exception>
    public static MultiGameStatus DetectedMultiGameStatus(ImageRegion imageRegion, AutoFightAssets? autoFightAssets = null, ILogger? logger = null)
    {
        if (autoFightAssets == null)
        {
            autoFightAssets = AutoFightAssets.Get(imageRegion);
        }

        if (logger == null)
        {
            logger = TaskControl.Logger;
        }

        var status = new MultiGameStatus();
        // Determine the number of people currently connected
        var pRaList = imageRegion.FindMulti(RecognitionAssets.Get("AutoFight", "P", imageRegion));
        try
        {
            if (pRaList.Count > 0)
            {
                status.IsInMultiGame = true;
                var num = pRaList.Count + 1;
                if (num > 4)
                {
                    throw new Exception("Currently online, but the number of people in the team exceeds 4 and cannot be recognized.");
                }

                status.PlayerCount = num;

                // Determine when online
                using var onePRa = imageRegion.Find(RecognitionAssets.Get("AutoFight", "OneP", imageRegion));
                if (onePRa.IsExist())
                {
                    logger.LogInformation("Currently online, and the current account is the host, and the number of people connected is {Num}", num);
                    status.IsHost = true;
                }
                else
                {
                    logger.LogInformation("Currently online, and in other people's world, there are {Num} people online", num);
                }
            }
            else
            {
                // It is possible to be a single host even if there are no other online players.
                using var onePRa = imageRegion.Find(RecognitionAssets.Get("AutoFight", "OneP", imageRegion));
                if (onePRa.IsExist())
                {
                    logger.LogInformation("Currently online, but no other players are connected");
                    status.IsInMultiGame = true;
                    status.IsHost = true;
                    status.PlayerCount = 1;
                }
            }
        }
        finally
        {
            foreach (var region in pRaList)
            {
                region.Dispose();
            }
        }

        return status;
    }

    /// <summary>
    /// Calculate the positions of other character numbers based on the known position of a character number
    /// </summary>
    /// <param name="knownIndex">Known number </param>
    /// <param name="knownRect">Known numbered rectangle</param>
    /// <param name="targetIndex">Target number</param>
    /// <param name="systemInfo"> Screen information of the running environment where the screenshot belongs, used to obtain the material scaling ratio </param>
    /// <returns>Target number rectangle</returns>
    public static Rect GetIndexRectFromKnownIndexRect(int knownIndex, Rect knownRect, int targetIndex, ISystemInfo systemInfo)
    {
        var s = systemInfo.AssetScale;

        //  y_k + (n - k) * d
        int y = knownRect.Y + (targetIndex - knownIndex) * (int)(IndexRectDistanceY * s);

        return new Rect(knownRect.X, y, knownRect.Width, knownRect.Height);
    }

    /// <summary>
    /// Reverse the character number position based on the character identification position.
    /// </summary>
    /// <param name="currRect">Character identification rectangle</param>
    /// <param name="systemInfo"> Screen information of the running environment where the screenshot belongs, used to obtain the material scaling ratio </param>
    public static Rect GetIndexRectFromKnownCurrentAvatarFlag(Rect currRect, ISystemInfo systemInfo)
    {
        var s = systemInfo.AssetScale;
        return new Rect(currRect.X + (int)(126 * s), currRect.Y - (int)(194 * s), (int)(16 * s), (int)(17 * s));
    }

    public static (List<Rect>, List<Rect>) GetAllIndexRects(ImageRegion imageRegion, MultiGameStatus multiGameStatus, ILogger logger, ISystemInfo systemInfo)
    {
        try
        {
            // New logic for dynamically obtaining role number position
            return GetAllIndexRectsNew(imageRegion, multiGameStatus, logger, systemInfo);
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Failed to use new method to obtain role number position");
            logger.LogWarning("Using the new method to obtain the role number position failed due to:" + ex.Message);
            logger.LogWarning("Try using the old hard-coded positional logic");
            // Old hard-coded position logic
            return GetAllIndexRectsOld(imageRegion, multiGameStatus);
        }
    }

    private static (List<Rect>, List<Rect>) GetAllIndexRectsOld(ImageRegion imageRegion, MultiGameStatus multiGameStatus)
    {
        var autoFightAssets = AutoFightAssets.Get(imageRegion);
        List<Rect> avatarSideIconRectList;
        List<Rect> avatarIndexRectList;
        if (multiGameStatus.IsInMultiGame)
        {
            var p = multiGameStatus.IsHost ? "1p" : "p";
            avatarSideIconRectList = new List<Rect>(autoFightAssets.AvatarSideIconRectListMap[$"{p}_{multiGameStatus.PlayerCount}"]);
            avatarIndexRectList = new List<Rect>(autoFightAssets.AvatarIndexRectListMap[$"{p}_{multiGameStatus.PlayerCount}"]);
        }
        else
        {
            avatarSideIconRectList = new List<Rect>(autoFightAssets.AvatarSideIconRectList);
            avatarIndexRectList = new List<Rect>(autoFightAssets.AvatarIndexRectList);
        }

        // Version 6.0 The grass dew progress bar under the team causes the position to shift
        AvatarSideFixOffset(imageRegion, avatarSideIconRectList, avatarIndexRectList);
        return (avatarIndexRectList, avatarSideIconRectList);
    }

    public static bool HasAnyIndexRect(ImageRegion imageRegion)
    {
        return ElementRecognition.GetIndexList(imageRegion).Select(indexRo => imageRegion.Find(indexRo)).Any(indexRes => indexRes.IsExist());
    }

    public static int CountIndexRect(ImageRegion imageRegion)
    {
        return ElementRecognition.GetIndexList(imageRegion).Select(indexRo => imageRegion.Find(indexRo)).Count(indexRes => indexRes.IsExist());
    }

    public static bool HasActiveAvatarArrow(ImageRegion imageRegion)
    {
        return imageRegion.Find(ElementRecognition.Get("CurrentAvatarThreshold", imageRegion)).IsExist();
    }

    public static (List<Rect>, List<Rect>) GetAllIndexRectsNew(ImageRegion imageRegion, MultiGameStatus multiGameStatus, ILogger logger, ISystemInfo systemInfo)
    {
        // Find the numbered block
        var i1 = imageRegion.Find(ElementRecognition.Get("Index1", imageRegion));
        var i2 = imageRegion.Find(ElementRecognition.Get("Index2", imageRegion));
        var i3 = imageRegion.Find(ElementRecognition.Get("Index3", imageRegion));
        var i4 = imageRegion.Find(ElementRecognition.Get("Index4", imageRegion));
        List<Rect> indexRectList = [i1.ToRect(), i2.ToRect(), i3.ToRect(), i4.ToRect()];
        int existNum = indexRectList.Count(indexRect => indexRect != default);
        if (existNum == multiGameStatus.MaxControlAvatarCount)
        {
            // The number of recognized characters is equal to the maximum number of characters that can currently be controlled, which means that all characters are recognized and returned directly.
            var notNullIndexRectList = indexRectList.Where(r => r != default).ToList();
            return (notNullIndexRectList, GetAvatarSideIconRectFromIndexRect(notNullIndexRectList, systemInfo));
        }
        else
        {
            // Why do you need to confirm it with an arrow here? Because the recognition rate of the character number box is not 100%, arrows need to be used to assist confirmation. This is also to ensure the team recognition rate when the team is not full.
            // Non-combat character number box recognition rate 100%
            var curr = imageRegion.Find(ElementRecognition.Get("CurrentAvatarThreshold", imageRegion)); // Current character ID
            if (curr.IsExist())
            {
                var (knownIndex, knownRect) = GetKnownIndexAndRect(indexRectList);
                if (knownRect == default)
                {
                    // There are no known numbered positions, in this case it may be a one-man team
                    // Directly use the battle character identification to infer
                    var oneIndexRect = GetIndexRectFromKnownCurrentAvatarFlag(curr.ToRect(), systemInfo);
                    logger.LogInformation("There may be only one character in the current formation (and the character number is not correctly identified)");
                    return ([oneIndexRect], [GetAvatarSideIconRectFromIndexRect(oneIndexRect, systemInfo)]);
                }
                else
                {
                    // There are known numbered positions, and other positions can be inferred from the known positions.
                    for (int i = 0; i < indexRectList.Count; i++)
                    {
                        if (indexRectList[i] == default)
                        {
                            var rect = GetIndexRectFromKnownIndexRect(knownIndex, knownRect, i + 1, systemInfo);
                            if (IsIntersecting(curr.Y, curr.Height, rect.Y, rect.Height))
                            {
                                // If it intersects with the identity of the currently playing character, it means that the position is correct.
                                indexRectList[i] = rect;
                                logger.LogInformation("The character currently participating in the battle has not been correctly identified. Based on the battle identification, it is estimated that the character number is {Index}", i + 1);
                            }
                        }
                    }

                    // Verify the guessed results (the numbers must be consecutive starting from 1)
                    if (AreNullsAtEnd(indexRectList))
                    {
                        var notNullIndexRectList = indexRectList.Where(r => r != default).ToList();
                        return (notNullIndexRectList, GetAvatarSideIconRectFromIndexRect(notNullIndexRectList, systemInfo));
                    }
                    else
                    {
                        throw new Exception("Verification of the character list recognition result failed. The character numbers are not consecutive!");
                    }
                }
            }
            else
            {
                // If there is no character identification, an error will be thrown directly and the logic will be hard-coded.
                throw new Exception("The battle character number block and the current battle character ID cannot be found!");
            }
        }
    }

    private static (int, Rect) GetKnownIndexAndRect(List<Rect> indexRectList)
    {
        for (int i = 0; i < indexRectList.Count; i++)
        {
            if (indexRectList[i] != default)
            {
                return (i + 1, indexRectList[i]);
            }
        }

        return (-1, default);
    }

    public static Rect GetAvatarSideIconRectFromIndexRect(Rect indexRect, ISystemInfo systemInfo)
    {
        var s = systemInfo.AssetScale;
        return new Rect(indexRect.X - (int)(91 * s), indexRect.Y - (int)(47 * s), (int)(82 * s), (int)(82 * s));
    }

    public static List<Rect> GetAvatarSideIconRectFromIndexRect(List<Rect> indexRect, ISystemInfo systemInfo)
    {
        return indexRect.Select(r => GetAvatarSideIconRectFromIndexRect(r, systemInfo)).ToList();
    }

    public static bool IsIntersecting(double y1, double h1, double y2, double h2)
    {
        // Calculate the end position of the first region
        double end1 = y1 + h1;
        // Calculate the end position of the second region
        double end2 = y2 + h2;
        return y1 < end2 && y2 < end1;
    }

    public static bool AreNullsAtEnd(List<Rect> list)
    {
        int firstNullIndex = list.FindIndex(x => x == default); // Find the index of the first null
        return firstNullIndex == -1 || list.Skip(firstNullIndex).All(x => x == default); // Check whether all nulls are null starting from the first null and ending at the end
    }

    /// <summary>
    /// Version 6.0 The grass dew progress bar under the team causes the position to shift
    /// 
    /// </summary>
    /// <param name="imageRegion"></param>
    /// <param name="avatarSideIconRectList"></param>
    /// <param name="avatarIndexRectList"></param>
    public static bool AvatarSideFixOffset(ImageRegion imageRegion, List<Rect> avatarSideIconRectList, List<Rect> avatarIndexRectList)
    {
        // If there are 3 white points after the coordinate offset (+2, -5) of the upper left corner of the character number, it is considered that there is a grass dew progress bar.
        // When the grass dew progress bar exists, the entire progress bar moves up by 14 pixels.
        var whitePointCount = 0;
        foreach (var rectIndex in avatarIndexRectList)
        {
            int x = rectIndex.X + 2;
            int y = rectIndex.Y - 5;
            var color = imageRegion.SrcMat.At<Vec3b>(y, x);
            if (color is { Item0: 255, Item1: 255, Item2: 255 })
            {
                whitePointCount++;
            }
        }

        if (whitePointCount < 3)
        {
            return false;
        }

        TaskControl.Logger.LogInformation("Detect the upward shift of the team on the right and perform position shift.");

        for (var i = 0; i < avatarSideIconRectList.Count; i++)
        {
            var rect = avatarSideIconRectList[i];
            rect.Y -= 14;
            avatarSideIconRectList[i] = rect;
        }

        for (var i = 0; i < avatarIndexRectList.Count; i++)
        {
            var rect = avatarIndexRectList[i];
            rect.Y -= 14;
            avatarIndexRectList[i] = rect;
        }

        return true;
    }

    /// <summary>
    /// Identify the number of the currently playing character
    /// 1. As long as color recognition succeeds once, it will be considered successful and returned (highest priority)
    /// 2. The battle logo recognition is successful, but the color recognition fails. The result is considered uncertain and needs to be tried again. If the result is the same after 2 times, it is considered successful.
    /// </summary>
    /// <param name="imageRegion"></param>
    /// <param name="rectArray"></param>
    /// <param name="context"></param>
    /// <returns></returns>
    public static int GetAvatarIndexIsActiveWithContext(ImageRegion imageRegion, Rect[] rectArray, AvatarActiveCheckContext context)
    {
        var indexByColor = FindActiveIndexRectByColor(imageRegion, rectArray);
        if (indexByColor > 0)
        {
            context.TotalCheckFailedCount = 0;
            return indexByColor;
        }

        var indexByArrow = FindActiveIndexRectByArrow(imageRegion, rectArray);
        if (indexByArrow > 0)
        {
            // Cumulative recognition times
            context.ActiveIndexByArrowCount[indexByArrow - 1]++;
            if (context.ActiveIndexByArrowCount[indexByArrow - 1] >= 2)
            {
                context.TotalCheckFailedCount = 0;
                return indexByArrow;
            }

            return -2; // Try again
        }

        context.TotalCheckFailedCount++;
        return -1; // Both ways failed
    }

    // public static int FindDifferentRect(Mat greyMat, Rect[] rectArray)
    // {
    //     // Take one of the rectangles and compare it with the other three rectangles
    //     var one = new Mat(greyMat, rectArray[0]);
    //     for (int i = 1; i < rectArray.Length; i++)
    //     {
    //         Mat diff = new Mat();
    //         Cv2.Absdiff(one, new Mat(greyMat, rectArray[i]), diff);
    //         Scalar diffSum = Cv2.Sum(diff);
    //         double totalDiff = diffSum.Val0 + diffSum.Val1 + diffSum.Val2;
    //         totalDiff = totalDiff / (one.Width * one.Height);
    //     }
    //
    //     return 1;
    // }

    public static int FindActiveIndexRectByColor(ImageRegion imageRegion, Rect[] rectArray)
    {
        if (rectArray.Length == 1)
        {
            return 1;
        }

        Mat[] mats = new Mat[rectArray.Length];
        try
        {
            int whiteCount = 0, notWhiteRectNum = 0;
            var mat = imageRegion.CacheGreyMat;
            for (int i = 0; i < rectArray.Length; i++)
            {
                var indexMat = new Mat(mat, rectArray[i]);
                mats[i] = indexMat;
                if (IsWhiteRect(indexMat))
                {
                    whiteCount++;
                }
                else
                {
                    notWhiteRectNum = i + 1;
                }
            }

            if (whiteCount == rectArray.Length - 1)
            {
                return notWhiteRectNum;
            }
            else
            {
                // Method 2: Edge pixel white ratio
                int m2 = FindActiveIndexRectByEdgeColor(mats);
                if (m2 > 0)
                {
                    return m2;
                }

                // Method 3: Use more reliable difference recognition (-1 is not recognized), but does not support non-full teams
                if (mats.Length == 4)
                {
                    var result = ImageDifferenceDetector.FindMostDifferentImage(mats);
                    return result >= 0 ? result + 1 : -1;
                }
                else
                {
                    return -1;
                }
            }
        }
        finally
        {
            foreach (var mat in mats)
            {
                mat?.Dispose();
            }
        }
    }

    public static bool IsWhiteRect(Mat indexMat)
    {
        var count1 = OpenCvCommonHelper.CountGrayMatColor(indexMat, 251, 255); // white
        var count2 = OpenCvCommonHelper.CountGrayMatColor(indexMat, 50, 54); // black text
        if ((count1 + count2) * 1.0 / (indexMat.Width * indexMat.Height) > 0.35)
        {
            // Debug.WriteLine($"White rectangle proportion{(count1 + count2) * 1.0 / (indexMat.Width * indexMat.Height)}");
            return true;
        }

        return false;
    }


    /// <summary>
    /// Use the battle mark to identify the battle
    /// </summary>
    /// <param name="imageRegion"></param>
    /// <param name="rectArray"></param>
    /// <returns></returns>
    public static int FindActiveIndexRectByArrow(ImageRegion imageRegion, Rect[] rectArray)
    {
        if (rectArray.Length == 1)
        {
            return 1;
        }

        var curr = imageRegion.Find(ElementRecognition.Get("CurrentAvatarThreshold", imageRegion)); // Current character ID
        if (curr.IsEmpty())
        {
            return -1;
        }

        for (int i = 0; i < rectArray.Length; i++)
        {
            if (IsIntersecting(curr.Y, curr.Height, rectArray[i].Y, rectArray[i].Height))
            {
                return i + 1;
            }
        }

        return -1;
    }

    /// <summary>
    ///  Identify the combat character number by edge pixel color
    /// </summary>
    /// <param name="mats"></param>
    /// <returns></returns>
    public static int FindActiveIndexRectByEdgeColor(Mat[] mats)
    {
        try
        {
            int whiteCount = 0, notWhiteRectNum = 0;
            for (int i = 0; i < mats.Length; i++)
            {
                if (CalculateWhiteEdgePixelsRatio(mats[i]) > 0.5)
                {
                    whiteCount++;
                }
                else
                {
                    notWhiteRectNum = i + 1;
                }
            }

            if (whiteCount == mats.Length - 1)
            {
                return notWhiteRectNum;
            }
            else if (whiteCount == mats.Length)
            {
                // If all four are white, then look for black inside.
                int blackCount = 0, notBlackRectNum = -1;
                for (int i = 0; i < mats.Length; i++)
                {
                    var count = OpenCvCommonHelper.CountGrayMatColorC1(mats[i], 50, 50); // Black letters
                    if (count > 0)
                    {
                        blackCount++;
                    }
                    else
                    {
                        notBlackRectNum = i + 1;
                    }
                }

                if (notBlackRectNum >= 1)
                {
                    TaskControl.Logger.LogDebug("Currently, the edges of all numbers are white (the background is too white). The battle number is {Index} identified through internal black pixels. There are {C1} character numbers with black numbers, and the total number of characters is {C2}", notBlackRectNum, blackCount, mats.Length);
                    return notBlackRectNum;
                }
            }
            else
            {
                return -1;
            }
        }
        catch (Exception e)
        {
            Debug.WriteLine(e);
        }

        return -1;
    }

    /// <summary>
    /// Calculate the proportion of pure white (255) pixels in the outermost circle of the grayscale image
    /// </summary>
    /// <returns>Returns pure white pixel ratio (0.0 to 1.0)</returns>
    public static double CalculateWhiteEdgePixelsRatio(Mat image)
    {
        int whiteCount = 0;
        int height = image.Height;
        int width = image.Width;

        // If the image is too small, edges cannot be obtained
        if (height < 1 || width < 1)
        {
            return 0.0;
        }

        // Calculate the total number of edge pixels
        int totalCount = 2 * (width + height - 2);

        // top and bottom
        for (int x = 0; x < width; x++)
        {
            // top edge
            if (image.At<byte>(0, x) == 255)
            {
                whiteCount++;
            }

            // Bottom (to avoid double counting when there is only one row)
            if (height > 1 && image.At<byte>(height - 1, x) == 255)
            {
                whiteCount++;
            }
        }

        // Left and right (excluding the four corners as they are already calculated in the top and bottom sides)
        for (int y = 1; y < height - 1; y++)
        {
            // left
            if (image.At<byte>(y, 0) == 255)
            {
                whiteCount++;
            }

            // Right (to avoid double counting when there is only one column)
            if (width > 1 && image.At<byte>(y, width - 1) == 255)
            {
                whiteCount++;
            }
        }

        // Calculate and return the proportion
        return totalCount > 0 ? (double)whiteCount / totalCount : 0.0;
    }
}
