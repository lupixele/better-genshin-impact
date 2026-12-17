using System;
using CsTrees;
using CsTrees.Visitors;
using Microsoft.Extensions.Logging;
using BetterGenshinImpact.Service;

namespace BetterGenshinImpact.GameTask.AutoFishing;

/// <summary>
/// CsTrees Visitor: Automatically take a screenshot at the end of the behavior.
/// Get the current frame through Blackboard and save the screenshot at the final state of the behavior (Success/Failure).
/// </summary>
public class ScreenshotVisitor : VisitorBase
{
    private readonly ILogger _logger;

    /// <summary>
    /// Screenshot saving service: Responsible for UID masking and background writing, provided by the creator of the phishing task
    /// </summary>
    private readonly GameScreenshotService _screenshots;

    /// <summary>
    /// Create a keyframe screenshot accessor
    /// </summary>
    /// <param name="screenshots">Screenshot saving service</param>
    /// <param name="logger">Log</param>
    public ScreenshotVisitor(GameScreenshotService screenshots, ILogger logger) : base(full: false)
    {
        _screenshots = screenshots;
        _logger = logger;
    }

    public override void Run(Behaviour behaviour)
    {
        if (behaviour.Status == Status.Running)
            return;

        if (behaviour is IScreenshotBehaviour screenshotBehaviour)
        {
            var currentFrame = screenshotBehaviour.Screenshot.Get();
            if (currentFrame == null)
                return;

            var fileName = $"{DateTime.Now:yyyyMMddHHmmssfff}_{behaviour.GetType().Name}_{behaviour.Status}.png";
            _logger.LogInformation("Save screenshot: {Name}", fileName);

            // The service copies the picture on the calling thread and then writes to the disk in the background. The release of this frame in the next round of screenshots will not affect the save.
            _screenshots.Save(currentFrame.SrcMat, fileName);
        }
    }
}
