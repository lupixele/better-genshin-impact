using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.Core.Recognition.OpenCv;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.AutoArtifactSalvage;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.Model.GameUI;
using BetterGenshinImpact.GameTask.Runtime;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.Music.Service;

public sealed class MusicInstrumentSwitcher : IMusicInstrumentSwitcher
{
    private readonly ILogger<MusicInstrumentSwitcher> _logger = App.GetLogger<MusicInstrumentSwitcher>();

    /// <summary>
    /// Game running environment services. The process-level singleton does not hold the running environment and reads the Current every time the instrument is switched.
    /// </summary>
    private readonly GameRuntimeService _runtimeService;

    /// <summary>
    /// Created by container
    /// </summary>
    /// <param name="runtimeService">Game running environment service</param>
    public MusicInstrumentSwitcher(GameRuntimeService runtimeService)
    {
        _runtimeService = runtimeService;
    }

    public async Task<bool> SwitchToAsync(string instrumentName, CancellationToken cancellationToken)
    {
        instrumentName = NormalizeInstrumentName(instrumentName);
        if (string.IsNullOrWhiteSpace(instrumentName))
        {
            return false;
        }

        // This switch only uses the running environment at the beginning. If the bundle is changed in the middle, subsequent screenshots and waiting will be handled as normal interruptions.
        if (_runtimeService.Current is not { } runtime)
        {
            _logger.LogWarning("The screenshot maker is not started and cannot automatically switch instruments: {InstrumentName}", instrumentName);
            return false;
        }

        var keepInstrumentUiOpen = false;
        var uiInteractionStarted = false;
        try
        {
            using var instrumentTemplate = GameTaskManager.LoadAssetImage(
                "Music",
                Path.Combine("Instruments", $"{instrumentName}.png"),
                runtime.SystemInfo);
            uiInteractionStarted = true;
            await new ReturnMainUiTask(runtime).Start(cancellationToken);
            await AutoArtifactSalvageTask.OpenInventory(
                runtime,
                GridScreenName.Gadget,
                InputHub.Foreground,
                _logger,
                cancellationToken);

            var recognitionObject = new RecognitionObject
            {
                Name = instrumentName,
                RecognitionType = RecognitionTypes.TemplateMatch,
                TemplateImageMat = instrumentTemplate,
                Threshold = 0.75,
                Use3Channels = true
            };

            if (!await SelectInstrumentAsync(runtime, recognitionObject, cancellationToken))
            {
                _logger.LogError("Instrument not found in backpack: {InstrumentName}", instrumentName);
                return false;
            }

            var buttonText = await WaitForEquipButtonTextAsync(runtime, cancellationToken);
            if (buttonText.Contains("replace", StringComparison.Ordinal))
            {
                ClickEquipButton(runtime);
                await runtime.Delay(500, cancellationToken);
            }
            else if (!buttonText.Contains("Remove", StringComparison.Ordinal))
            {
                _logger.LogWarning(
                    "Unable to confirm the equipment button of instrument {InstrumentName}, recognition result: {ButtonText}",
                    instrumentName,
                    buttonText);
                return false;
            }

            await new ReturnMainUiTask(runtime).Start(cancellationToken);
            _logger.LogInformation("The instrument is ready: {InstrumentName}, about to start playing", instrumentName);
            await runtime.Delay(1000, cancellationToken);
            InputHub.Foreground.SimulateAction(GIActions.QuickUseGadget);
            await runtime.Delay(2000, cancellationToken);
            keepInstrumentUiOpen = true;
            return true;
        }
        catch (FileNotFoundException)
        {
            _logger.LogWarning("Automatically changing instruments does not currently support this instrument file: {InstrumentName}", instrumentName);
            return false;
        }
        finally
        {
            if (uiInteractionStarted
                && !keepInstrumentUiOpen
                && !cancellationToken.IsCancellationRequested)
            {
                await new ReturnMainUiTask(runtime).Start(cancellationToken);
            }
        }
    }

    /// <summary>
    /// Find and click on the target instrument on the backpack props page.
    /// </summary>
    /// <param name="runtime">The operating environment used for this switch</param>
    /// <param name="recognitionObject">Identification object of musical instrument icon</param>
    /// <param name="cancellationToken">Cancel token</param>
    private async Task<bool> SelectInstrumentAsync(
        GameRuntime runtime,
        RecognitionObject recognitionObject,
        CancellationToken cancellationToken)
    {
        var gridScreen = new GridScreen(
            runtime,
            GridParams.Templates[GridScreenName.Gadget],
            _logger,
            cancellationToken);
        await foreach (var (page, rect) in gridScreen.WithCancellation(cancellationToken))
        {
            using var itemRegion = page.DeriveCrop(rect);
            using var result = itemRegion.Find(recognitionObject);
            if (!result.IsExist())
            {
                continue;
            }

            itemRegion.Click();
            await runtime.Delay(500, cancellationToken);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Wait for the text "Replace" or "Remove" to appear on the equipment button and return to the last recognition result.
    /// </summary>
    /// <param name="runtime">The operating environment used for this switch</param>
    /// <param name="cancellationToken">Cancel token</param>
    private static async Task<string> WaitForEquipButtonTextAsync(GameRuntime runtime, CancellationToken cancellationToken)
    {
        var result = string.Empty;
        for (var i = 0; i < 6; i++)
        {
            using var capture = runtime.CaptureToRectArea();
            using var buttonRegion = capture.DeriveCrop(GetEquipButtonRect(runtime));
            result = OcrFactory.Paddle.Ocr(buttonRegion.SrcMat);
            if (result.Contains("replace", StringComparison.Ordinal)
                || result.Contains("Remove", StringComparison.Ordinal))
            {
                return result;
            }

            await runtime.Delay(300, cancellationToken);
        }

        return result;
    }

    /// <summary>
    /// Click the equipment button
    /// </summary>
    /// <param name="runtime">The operating environment used for this switch</param>
    private static void ClickEquipButton(GameRuntime runtime)
    {
        using var capture = runtime.CaptureToRectArea();
        using var buttonRegion = capture.DeriveCrop(GetEquipButtonRect(runtime));
        buttonRegion.Click();
    }

    /// <summary>
    /// The position of the equipment button in the screenshot area
    /// </summary>
    /// <param name="runtime">The operating environment used for this switch</param>
    private static Rect GetEquipButtonRect(GameRuntime runtime)
    {
        var scale = runtime.SystemInfo.AssetScale;
        return new Rect(1600, 965, 260, 90).Multiply(scale);
    }

    private static string NormalizeInstrumentName(string instrumentName)
    {
        return instrumentName
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault() ?? string.Empty;
    }
}
