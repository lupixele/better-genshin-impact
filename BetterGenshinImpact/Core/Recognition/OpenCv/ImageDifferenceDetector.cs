using System;
using System.Diagnostics;
using OpenCvSharp;

namespace BetterGenshinImpact.Core.Recognition.OpenCv;

public class ImageDifferenceDetector
{
    /// <summary>
    /// Find the image among the four grayscale images that is most different from the other three
    /// Voting mechanism: Each picture votes for the picture that is most different from it. If a picture gets 3 votes, its index is returned.
    /// </summary>
    /// <param name="images">An array containing 4 Mat objects</param>
    /// <returns>The image index with the largest difference (0-3), if no image gets 3 votes, -1</returns> is returned
    public static int FindMostDifferentImage(Mat[] images)
    {
        try
        {
            if (images is not { Length: 4 })
            {
                throw new ArgumentException("4 pictures must be provided");
            }

            // Verify that all images are the same size
            Size firstSize = images[0].Size();
            for (int i = 1; i < 4; i++)
            {
                if (images[i].Size() != firstSize)
                {
                    throw new ArgumentException("All images must be the same size");
                }
            }

            // Store the number of votes each image received
            int[] votes = new int[4];

            // Vote for each image for the image that is most different from it
            for (int i = 0; i < 4; i++)
            {
                int maxDiffImageIndex = -1;
                double maxDifference = 0;

                // Find the picture that is most different from picture i
                for (int j = 0; j < 4; j++)
                {
                    if (i != j)
                    {
                        double difference = CalculateDifference(images[i], images[j]);
                        Debug.WriteLine($"{i} vs {j} Difference in number of pixels: {difference}");

                        if (difference > maxDifference)
                        {
                            maxDifference = difference;
                            maxDiffImageIndex = j;
                        }
                    }
                }

                // Picture i votes for the picture with the biggest difference
                if (maxDiffImageIndex != -1)
                {
                    votes[maxDiffImageIndex]++;
                    Debug.WriteLine($"Image {i} Vote for image {maxDiffImageIndex} (Difference: {maxDifference:F2})");
                }
            }

            // Output voting results
            Debug.WriteLine("\nVote results:");
            for (int i = 0; i < 4; i++)
            {
                Debug.WriteLine($"picture{i}: {votes[i]}ticket");
            }

            // Check if there is an image that gets 3 votes
            for (int i = 0; i < 4; i++)
            {
                if (votes[i] >= 3)
                {
                    return i;
                }
            }

            return -1;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"FindMostDifferentImage error: {ex.Message}");
            return -1;
        }
    }

    /// <summary>
    /// Calculate difference
    /// </summary>
    private static double CalculateDifference(Mat img1, Mat img2)
    {
        using var diff = new Mat();
        // Calculate the absolute value of the difference
        Cv2.Absdiff(img1, img2, diff);
        // Count non-zero pixels (pixels with different colors)
        return Cv2.CountNonZero(diff);
    }
}