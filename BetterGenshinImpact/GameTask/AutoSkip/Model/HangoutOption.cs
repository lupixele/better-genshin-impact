using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System;

namespace BetterGenshinImpact.GameTask.AutoSkip.Model;

public class HangoutOption : IDisposable
{
    public Region IconRect { get; set; }

    public ImageRegion? TextRect { get; set; }

    public bool IsSelected { get; set; }

    public string OptionTextSrc { get; set; } = "";

    /// <summary>
    /// Initialize invitation options and their text areas based on the option icon position
    /// </summary>
    /// <param name="runtime">Identify the running environment and provide the capture area size and material scaling ratio</param>
    /// <param name="iconRect">Option icon area</param>
    /// <param name="selected">Whether the option has been selected</param>
    public HangoutOption(GameRuntime runtime, Region iconRect, bool selected)
    {
        IconRect = iconRect;
        IsSelected = selected;

        // Initialization of the area where the option text is located
        // The option icon expands 2/3 to the upper and lower areas
        Rect r = default;
        var captureArea = runtime.SystemInfo.ScaleMax1080PCaptureRect;
        var assetScale = runtime.SystemInfo.AssetScale;
        if (IconRect.Left > captureArea.Width / 2)
        {
            // Options on the right
            r = new Rect(IconRect.Right, IconRect.Top - IconRect.Height * 2 / 3, captureArea.Width - IconRect.Right - (int)(10 * assetScale), IconRect.Height + IconRect.Height * 4 / 3);
        }
        else if (IconRect.Right < captureArea.Width / 2)
        {
            // Options on the left
            r = new Rect((int)(10 * assetScale), IconRect.Top - IconRect.Height * 2 / 3, IconRect.Left - (int)(10 * assetScale), IconRect.Height + IconRect.Height * 4 / 3);
        }
        else
        {
            TaskControl.Logger.LogError("Auto-request: Options icon in wrong location {Rect} recognized", IconRect);
        }

        if (r != default && r.Width < captureArea.Width / 8)
        {
            TaskControl.Logger.LogError("Automatic invitation: The option text area is too small {Rect}", r);
            r = default;
        }

        if (r != default)
        {
            if (iconRect.Prev is ImageRegion prev)
            {
                TextRect = prev.DeriveCrop(r);
            }
            else
            {
                throw new Exception("HangoutOption: IconRect.Prev is not ImageRegion");
            }
        }
    }

    public void Move()
    {
        IconRect.Move();
    }

    public void Click()
    {
        IconRect.Click();
    }

    public void BackgroundClick()
    {
        IconRect.BackgroundClick();
    }

    public void Dispose()
    {
        IconRect.Dispose();
        TextRect?.Dispose();
    }
}
