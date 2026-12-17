using BetterGenshinImpact.Core.Input;
using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.Job;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.AutoDomain;

// The page navigation and secret realm names of the Adventure Certificate Cultivation Guide are standardized.
public partial class AutoDomainTask
{
    /// <summary>The option value of "Select a secret realm according to the improvement guide" in the secret realm drop-down menu. </summary>
    public const string TrainingGuideOption = "Choose a Rift according to the Ascension Guide";

    /// <summary>The name of the secret realm selected by the promotion guide this round; when it is null, the secret realm in the parameter is used. </summary>
    private string? _guideDomainName;

    /// <summary>Remove whitespace and correct known crypt names misrecognized by OCR. </summary>
    /// <param name="text">OCR Original text. </param>
    /// <returns>The normalized name. </returns>
    private static string NormalizeGuideDomainName(string text)
    {
        var name = Regex.Replace(text, @"\s+", "");
        // The Dong/Jin and Dong misidentified by OCR are only corrected in the complete secret realm name to avoid misprinting of the wrong copy due to broad fuzzy matching.
        return name.Replace("The Garden of Color", "The Garden of Viola").Replace("Dong Se's Garden", "The Garden of Viola");
    }

    // The upgrade guide is currently identified by the Simplified Chinese interface; it stops when it fails and does not fall back to another secret realm.
    private async Task ClickGuideText(string text, double x, double y, double w, double h)
    {
        for (var attempt = 0; attempt < 12; attempt++)
        {
            _ct.ThrowIfCancellationRequested();
            using var screen = _runtime.CaptureToRectArea();
            var matches = screen.FindMulti(RecognitionObject.Ocr(
                screen.Width * x, screen.Height * y, screen.Width * w, screen.Height * h));
            try
            {
                var match = matches.FirstOrDefault(r => r.Text.Replace(" ", "") == text);
                if (match != null)
                {
                    match.Click();
                    await _runtime.Delay(700, _ct);
                    return;
                }
            }
            finally
            {
                foreach (var match in matches) match.Dispose();
            }
            await _runtime.Delay(300, _ct);
        }
        throw new InvalidOperationException($"Boost Guide: {text} not found, please check game language and interface");
    }

    /// <summary>Return to the main interface and open the secret realm improvement guide page of the Adventure Certificate. </summary>
    private async Task OpenTrainingGuide()
    {
        await new ReturnMainUiTask(_runtime).Start(_ct);
        InputHub.Foreground.SimulateAction(GIActions.OpenAdventurerHandbook);
        await _runtime.Delay(1000, _ct);
        await ClickGuideText("Domain", 0.1, 0.2, 0.1, 0.6);
        await ClickGuideText("Promotion guide", 0.2, 0.17, 0.18, 0.15);
    }

}
