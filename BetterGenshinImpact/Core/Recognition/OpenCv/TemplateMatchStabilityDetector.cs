using System;
using System.Diagnostics;
using OpenCvSharp;

namespace BetterGenshinImpact.Core.Recognition.OpenCv;

public class TemplateMatchStabilityDetector : IDisposable
{
    private Mat previousFrame;
    private readonly double similarityThreshold = 0.98; // Similarity threshold (0-1)
    private readonly int stableFrameCount = 2;
    private int currentStableCount = 0;
    private double lastSimilarity = 0;

    public bool IsStable(Mat currentFrame)
    {
        Mat processed = PreprocessFrame(currentFrame);

        if (previousFrame == null)
        {
            previousFrame = processed;
            return false;
        }

        // Matching using normalized correlation coefficients
        double similarity = ComputeSimilarity(previousFrame, processed);
        lastSimilarity = similarity;
        
        Debug.WriteLine("Similarity: " + similarity);
        if (similarity >= similarityThreshold)
        {
            currentStableCount++;
            if (currentStableCount >= stableFrameCount)
            {
                previousFrame?.Dispose();
                previousFrame = processed;
                return true;
            }
            else
            {
                processed.Dispose();
            }
        }
        else
        {
            currentStableCount = 0;
            previousFrame?.Dispose();
            previousFrame = processed;
        }

        return false;
    }

    private Mat PreprocessFrame(Mat frame)
    {
        Mat small = new Mat();

        // Downsampling acceleration
        Cv2.Resize(frame, small, new Size(320, 180), 0, 0, InterpolationFlags.Area);

        return small;
    }

    private double ComputeSimilarity(Mat template, Mat image)
    {
        // Make sure both frames are the same size
        if (template.Size() != image.Size())
        {
            return 0;
        }

        // Match using normalized correlation coefficient
        Mat result = new Mat();
        Cv2.MatchTemplate(image, template, result, TemplateMatchModes.CCoeffNormed);

        // Get matching results (only one value)
        double minVal, maxVal;
        Point minLoc, maxLoc;
        Cv2.MinMaxLoc(result, out minVal, out maxVal, out minLoc, out maxLoc);

        result.Dispose();

        return maxVal; // Returns the correlation coefficient (-1 to 1, where 1 means identical)
    }

    public double GetLastSimilarity()
    {
        return lastSimilarity;
    }

    public void Reset()
    {
        currentStableCount = 0;
        previousFrame?.Dispose();
        previousFrame = null;
    }

    public void Dispose()
    {
        previousFrame?.Dispose();
        previousFrame = null;
        GC.SuppressFinalize(this);
    }
}
