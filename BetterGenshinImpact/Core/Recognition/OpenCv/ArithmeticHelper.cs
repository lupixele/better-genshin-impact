using OpenCvSharp;

namespace BetterGenshinImpact.Core.Recognition.OpenCv;

public class ArithmeticHelper
{
    /// <summary>
    ///     horizontal projection
    /// </summary>
    /// <param name="gray"></param>
    /// <returns></returns>
    public static int[] HorizontalProjection(Mat gray)
    {
        var projection = new int[gray.Height];
        //Calculate the projection value for each row
        for (var y = 0; y < gray.Height; ++y)
            //Iterate over each pixel in this row and, if valid, accumulate the projection value
            for (var x = 0; x < gray.Width; ++x)
            {
                var s = gray.Get<Vec2b>(y, x);
                if (s.Item0 == 255) projection[y]++;
            }

        return projection;
    }

    /// <summary>
    ///     vertical projection
    /// </summary>
    /// <param name="gray"></param>
    /// <returns></returns>
    public static int[] VerticalProjection(Mat gray)
    {
        var projection = new int[gray.Width];
        //Iterate through each column to calculate the projection value
        for (var x = 0; x < gray.Width; ++x)
            for (var y = 0; y < gray.Height; ++y)
            {
                var s = gray.Get<Vec2b>(y, x);
                if (s.Item0 == 255) projection[x]++;
            }

        return projection;
    }
}
