using OpenCvSharp;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Compunet.YoloSharp.Data;

namespace BetterGenshinImpact.GameTask.AutoFishing.Model;

public class Fishpond
{
    /// <summary>
    /// Fish pond location
    /// </summary>
    public Rect FishpondRect { get; set; }

    /// <summary>
    /// Throwing rod landing point position
    /// </summary>
    public Rect? TargetRect { get; set; }

    /// <summary>
    /// fish in fish pond
    /// </summary>
    public List<OneFish> Fishes { get; set; } = [];

    public Fishpond(List<OneFish> fishes)
    {
        Fishes = fishes;

        FishpondRect = CalculateFishpondRect();
    }

    /// <summary>
    /// </summary>
    /// <param name="result"></param>
    /// Whether <param name="includeTarget">includes the landing point of the throwing rod</param>
    /// <param name="ignoreObtained">Whether to ignore the icon of "obtained" items</param>
    public Fishpond(YoloResult<Detection> result, bool includeTarget = false, bool ignoreObtained = false)
    {
        Print(result);
        foreach (var box in result)
        {
            // If the credibility is too low, just give up.
            if (box.Confidence < 0.4)
            {
                continue;
            }
            
            Rect rect = new Rect(box.Bounds.X, box.Bounds.Y, box.Bounds.Width, box.Bounds.Height);
            if (box.Name.Name == "rod" || box.Name.Name == "err rod")
            {
                TargetRect = rect;
                continue;
            }
            else if (ignoreObtained)
            {
                // todo: The icons of special fish and newly acquired icons are different and require special processing.
                // todo: not very important but an opportunity to separate logic from the constructor
                // Ignore the "acquire" item icon on the left side of the interface. When the previous rod obtains a fish, it will interfere with the current rod.
                // Use estimated size and location to determine and eliminate
                if (box.Bounds.Width < result.ImageSize.Width * 0.036 && box.Bounds.Height < result.ImageSize.Width * 0.036)
                {
                    Rect huode = new Rect((int)(0.04375 * result.ImageSize.Width), (int)(0.4666 * result.ImageSize.Height), (int)(0.1 * result.ImageSize.Width), (int)(0.1 * result.ImageSize.Width));
                    if (huode.Contains(rect))
                    {
                        continue;
                    }
                }
                // Ignore the "get" item icon prompted in the center of the interface
                if (box.Bounds.Width > result.ImageSize.Width * 0.03 && box.Bounds.Width < result.ImageSize.Width * 0.06 &&
                    box.Bounds.Height > result.ImageSize.Width * 0.03 && box.Bounds.Height < result.ImageSize.Width * 0.06)
                {
                    Rect huode = new Rect((int)(0.4 * result.ImageSize.Width), (int)(0.445 * result.ImageSize.Height), (int)(0.2 * result.ImageSize.Width), (int)(0.06125 * result.ImageSize.Width));
                    if (huode.Contains(rect))
                    {
                        continue;
                    }
                }
            }
            if (includeTarget)
            {
                if (box.Name.Name == "koi")    //Just look at the koihead when entering the cast.
                {
                    continue;
                }
            }

            var fish = new OneFish(box.Name.Name, rect, box.Confidence);
            Fishes.Add(fish);
        }

        // The fish with the highest credibility is placed first
        Fishes = [.. Fishes.OrderByDescending(fish => fish.Confidence)];

        FishpondRect = CalculateFishpondRect();
    }
    
    private void Print(YoloResult<Detection> result)
    {
        Debug.Write("Fish pond YOLO recognition results:");
        foreach (var box in result)
        {
            Debug.Write(box.ToString());
        }
        Debug.WriteLine("");
    }

    /// <summary>
    /// Calculate fish pond location
    /// </summary>
    /// <returns></returns>
    public Rect CalculateFishpondRect()
    {
        if (Fishes.Count == 0)
        {
            return default;
        }

        var left = int.MaxValue;
        var top = int.MaxValue;
        var right = int.MinValue;
        var bottom = int.MinValue;
        foreach (var fish in Fishes)
        {
            if (fish.Rect.Left < left)
            {
                left = fish.Rect.Left;
            }

            if (fish.Rect.Top < top)
            {
                top = fish.Rect.Top;
            }

            if (fish.Rect.Right > right)
            {
                right = fish.Rect.Right;
            }

            if (fish.Rect.Bottom > bottom)
            {
                bottom = fish.Rect.Bottom;
            }
        }

        return new Rect(left, top, right - left, bottom - top);
    }
}
