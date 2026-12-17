using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.AutoArtifactSalvage;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Helpers.Extensions;
using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.ViewModel.Pages;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace BetterGenshinImpact.View.Windows;

public partial class ArtifactOcrDialog
{
    private readonly double xRatio;
    private readonly double yRatio;
    private readonly double widthRatio;
    private readonly double heightRatio;
    private readonly string? javaScript;

    /// <summary>
    /// Relic decomposition task parameters for identification. The task requires a running environment and is created using the current running environment when taking screenshots.
    /// </summary>
    private readonly AutoArtifactSalvageTaskParam salvageTaskParam;

    public static ILogger Logger { get; } = App.GetLogger<ArtifactOcrDialog>();

    public ArtifactOcrDialog(double xRatio, double yRatio, double widthRatio, double heightRatio, string title, string? javaScript = null)
    {
        this.xRatio = xRatio;
        this.yRatio = yRatio;
        this.widthRatio = widthRatio;
        this.heightRatio = heightRatio;
        this.javaScript = javaScript;
        // The dialog box is directly new by the caller, there is no injection entry, and the configuration root is temporarily read (see task-context-removal.md Section 5)
        this.salvageTaskParam = new AutoArtifactSalvageTaskParam(5, null, null, null, null, new CultureInfo(ConfigService.Config!.OtherConfig.GameCultureInfoName));

        InitializeComponent();
        SourceInitialized += (s, e) => WindowHelper.TryApplySystemBackdrop(this);

        MyTitleBar.Title = title;
    }

    public async Task<bool> CaptureAsync()
    {
        // When it is not started, start the screenshot maker
        var gameRuntimeService = App.GetService<GameRuntimeService>()!;
        if (gameRuntimeService.Current is not { } runtime)
        {
            _ = gameRuntimeService.StartAsync();
            return false;
        }

        // This screenshot uses the same running environment as the recognition; the language parameters required for recognition are passed in when calling the recognition method.
        var autoArtifactSalvageTask = new AutoArtifactSalvageTask(runtime);
        using var ra = runtime.CaptureToRectArea();
        using var card = ra.DeriveCrop(new OpenCvSharp.Rect((int)(ra.Width * xRatio), (int)(ra.Height * yRatio), (int)(ra.Width * widthRatio), (int)(ra.Height * heightRatio)));
        var bitmapImage = card.SrcMat.ToWriteableBitmap();

        this.Screenshot.Source = bitmapImage;
        this.InvalidateVisual();
        this.UpdateLayout();

        try
        {
            // Move CPU-intensive OCR operations to background threads for execution
            var (artifact, allText) = await Task.Run(() =>
            {
                ArtifactStat art = autoArtifactSalvageTask.GetArtifactStat(card.SrcMat, OcrFactory.Paddle, salvageTaskParam, out string text);
                return (art, text);
            });

            // Return to the UI thread update interface
            this.TxtRecognized.Text = allText;
            this.ModelStructure.Text = artifact.ToStructuredString();
            if (this.javaScript != null)
            {
                bool isMatch = await AutoArtifactSalvageTask.IsMatchJavaScript(artifact, this.javaScript);
                this.RegexResult.Text = isMatch ? "match" : "no match";
            }
        }
        catch (Exception e)
        {
            _ = Task.Run(() => HandleOcrExceptionAsync(e, card.SrcMat));
        }
        return true;
    }

    private static async Task HandleOcrExceptionAsync(Exception e, Mat srcMat)
    {
        Logger.LogError(e, "Automatic decomposition of holy relics - OCR recognition anomaly");
        var result = await ThemedMessageBox.ErrorAsync(
            $"{e.Message}\n是否保存该圣遗物截图？（至log/autoArtifactSalvageException/）",
            "Recognition failed",
            MessageBoxButton.YesNo,
            MessageBoxResult.No
        );

        if (result == MessageBoxResult.Yes)
        {
            string directory = Path.Combine(AppContext.BaseDirectory, "log/autoArtifactSalvageException");
            Directory.CreateDirectory(directory);
            string filePath = Path.Combine(directory, $"{DateTime.Now:yyyyMMddHHmmss}_GetArtifactStat.png");
            Cv2.ImWrite(filePath, srcMat);
        }
    }

    private async void BtnOkClick(object sender, RoutedEventArgs e)
    {
        _ = CaptureAsync();
    }

    private void BtnCancelClick(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
