using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.Core.Recognition.ONNX;
using BetterGenshinImpact.GameTask.AutoArtifactSalvage;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Model.GameUI;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.Helpers.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.GetGridIcons;

/// <summary>
/// Grid icon recognition model accuracy test: click on the items one by one and compare the model inference results with the OCR/CV recognition results
/// </summary>
[SoloTaskInfo(TaskId, "Model accuracy test", Group = "debug", Order = 620, Scopes = SoloTaskScopes.Standalone)]
public class GridIconsAccuracyTestTask : ISoloTask<GridIconsAccuracyTestParam, NoData>
{
    /// <summary>
    /// Task ID.
    /// </summary>
    public const string TaskId = "grid_icons_accuracy_test";

    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime;

    private readonly ILogger logger = App.GetLogger<GetGridIconsTask>();
    private IInputChannel input => InputHub.Foreground;

    private CancellationToken ct;

    /// <summary>
    /// The maximum number of tests, empty means no limit; assigned by parameters at the beginning of RunAsync
    /// </summary>
    private int? maxNumToTest;

    /// <summary>
    /// Target Grid interface; assigned by parameters at the beginning of RunAsync
    /// </summary>
    private GridScreenName gridScreenName;

    /// <summary>
    /// Create a Grid icon recognition accuracy test task
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    public GridIconsAccuracyTestTask(GameRuntime runtime)
    {
        _runtime = runtime;
    }

    /// <summary>
    /// Load icon recognition model
    /// </summary>
    /// <param name="prototypes">Prototype vector</param>
    /// <returns>Inference Session</returns>
    /// <exception cref="Exception"></exception>
    public static InferenceSession LoadModel(out Dictionary<string, float[]> prototypes)
    {
        #region 加载model
        var session = BgiOnnxFactory.CreateCpuOnlyInferenceSession(BgiOnnxModel.GridIcon);
        try
        {
            var metadata = session.ModelMetadata;

            if (!metadata.CustomMetadataMap.TryGetValue("prefix_list", out string? prefixListJson))
            {
                throw new Exception("Model file is missing prefix_list");
            }
            List<string> prefixList = System.Text.Json.JsonSerializer.Deserialize<List<string>>(prefixListJson) ?? throw new Exception();   // Do not predict prefixes
            #endregion
            #region 加载原型向量
            var allLines = File.ReadLines(Global.Absolute(@"Assets\Model\Item\items.csv")).Skip(1);    // Skip first row name
            prototypes = new Dictionary<string, float[]>();
            foreach (string line in allLines)
            {
                var columns = line.Split(",").ToArray();
                var bytes = Convert.FromBase64String(columns[1]);
                int totalFloats = bytes.Length / sizeof(float);
                float[] flatData = new float[totalFloats];
                Buffer.BlockCopy(bytes, 0, flatData, 0, bytes.Length);
                prototypes.Add(columns[0], flatData);
            }
            #endregion
            return session;
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Traverse the target Grid interface and count the accuracy of model identification one by one.
    /// </summary>
    /// <param name="param">Test parameters</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>The test is completed and Success is returned. The message includes the number of tests and the accuracy rate. </returns>
    public async Task<SoloTaskResult<NoData>> RunAsync(GridIconsAccuracyTestParam param, CancellationToken ct)
    {
        this.ct = ct;
        this.gridScreenName = param.GridName;
        this.maxNumToTest = param.MaxNumToTest;

        switch (this.gridScreenName)
        {
            case GridScreenName.Weapons:
            case GridScreenName.Artifacts:
            case GridScreenName.CharacterDevelopmentItems:
            case GridScreenName.Food:
            case GridScreenName.Materials:
            case GridScreenName.Gadget:
            case GridScreenName.Quest:
            case GridScreenName.PreciousItems:
            case GridScreenName.Furnishings:
                await new ReturnMainUiTask(_runtime).Start(ct);
                await AutoArtifactSalvageTask.OpenInventory(_runtime, this.gridScreenName, this.input, this.logger, this.ct);
                break;
            default:
                logger.LogInformation("{name}Automatic opening is not supported at the moment. Please open the interface manually in advance.", gridScreenName.GetDescription());
                break;
        }

        using InferenceSession session = LoadModel(out Dictionary<string, float[]> prototypes);

        int count = this.maxNumToTest ?? int.MaxValue;
        double total_acc = 0.0;
        double total_count = 0;

        GridScreen gridScreen = new GridScreen(_runtime, GridParams.Templates[this.gridScreenName], this.logger, this.ct);
        gridScreen.OnAfterTurnToNewPage += GridScreen.DrawItemsAfterTurnToNewPage;
        gridScreen.OnBeforeScroll += () => _runtime.MaskWindowDrawingBoard.ClearAll();
        try
        {
            await foreach ((ImageRegion pageRegion, Rect itemRect) in gridScreen)
            {
                using ImageRegion itemRegion = pageRegion.DeriveCrop(itemRect);
                itemRegion.Click();
                Task task1 = _runtime.Delay(300, ct);

                // Results obtained using model inference
                Task<(string?, int)> task2 = Task.Run(() =>
                {
                    using Mat icon = itemRegion.SrcMat.GetGridIcon();
                    return Infer(icon, session, prototypes);
                }, ct);

                await Task.WhenAll(task1, task2);
                (string?, int) result = task2.Result;
                string? predName = result.Item1;
                int predStarNum = result.Item2;

                // Results obtained using CV method
                using var ra1 = _runtime.CaptureToRectArea();
                using ImageRegion nameRegion = ra1.DeriveCrop(new Rect((int)(ra1.Width * 0.682), (int)(ra1.Width * 0.0625), (int)(ra1.Width * 0.256), (int)(ra1.Width * 0.03125)));
                var ocrResult = OcrFactory.Paddle.OcrResult(nameRegion.SrcMat);
                string itemName = ocrResult.Text;

                using ImageRegion starRegion = ra1.DeriveCrop(new Rect((int)(ra1.Width * 0.682), (int)(ra1.Width * 0.1823), (int)(ra1.Width * 0.105), (int)(ra1.Width * 0.02345)));
                int itemStarNum = GetGridIconsTask.GetStars(starRegion.SrcMat);

                // Statistical results
                total_count++;
                if (predName == null)
                {
                    logger.LogInformation($"Model not recognized, should be:{itemName}|{itemStarNum}Star, ❌, accuracy{total_acc / total_count:0.00}");
                }
                else if (itemName.Contains(predName) && predStarNum == itemStarNum)
                {
                    total_acc++;
                    logger.LogInformation($"{predName}|{predStarNum}Star, ✔, accuracy{total_acc / total_count:0.00}");
                }
                else
                {
                    logger.LogInformation($"{predName}|{predStarNum}Star, should be:{itemName}|{itemStarNum}Star, ❌, accuracy{total_acc / total_count:0.00}");
                }

                count--;
                if (count <= 0)
                {
                    logger.LogInformation("The number of checks has been exhausted");
                    break;
                }
            }
        }
        finally
        {
            _runtime.MaskWindowDrawingBoard.ClearAll();
        }

        // Summarize the number and accuracy of this test
        return total_count > 0
            ? SoloTaskResult.Success($"Total tests{total_count}items, accuracy{total_acc / total_count:0.00}")
            : SoloTaskResult.Success("No items tested");
    }

    /// <summary>
    /// Please crop and scale to 125*125 size by yourself
    /// </summary>
    /// <param name="mat"></param>
    /// <param name="session"></param>
    /// <param name="prototypes"></param>
    /// <returns>(predicted name, predicted star rating)</returns>
    /// <exception cref="Exception"></exception>
    public static (string?, int) Infer(Mat mat, InferenceSession session, Dictionary<string, float[]> prototypes)
    {
        if (mat.Size().Width != 125 || mat.Size().Height != 125)
        {
            throw new ArgumentOutOfRangeException(nameof(mat), "输入图像尺寸应为125*125");
        }
        using Mat rgb = mat.CvtColor(ColorConversionCodes.BGR2RGB);
        var tensor = new DenseTensor<float>(new[] { 1, 3, rgb.Height, rgb.Width });  // todo Put it in BgiOnnxFactory and make a general method of Mat->NamedOnnxValue?
        for (int y = 0; y < rgb.Height; y++)
        {
            for (int x = 0; x < rgb.Width; x++)
            {
                tensor[0, 0, y, x] = rgb.At<Vec3b>(y, x)[0] / 255f;
                tensor[0, 1, y, x] = rgb.At<Vec3b>(y, x)[1] / 255f;
                tensor[0, 2, y, x] = rgb.At<Vec3b>(y, x)[2] / 255f;
            }
        }
        var inputs = new List<NamedOnnxValue> { NamedOnnxValue.CreateFromTensor("input_image", tensor) };
        using var results = session.Run(inputs);
        float[] feature_matrix = results[0].AsEnumerable<float>().ToArray();
        string? pred_name = null;
        double? min2 = null;
        foreach (KeyValuePair<string, float[]> prototype in prototypes)
        {
            double distance2 = 0;
            for (int i = 0; i < 64; i++)
            {
                distance2 += Math.Pow(prototype.Value[i] - feature_matrix[i], 2f);
            }
            if (min2 == null || distance2 < min2)
            {
                min2 = distance2;
                if (min2 < 10 * 10) // todo: Negative sample distance 10 directly reads the model
                {
                    pred_name = prototype.Key;
                }
            }
        }
        if (min2 == null)
        {
            throw new Exception("Feature data is empty");
        }
        // min2 = Math.Sqrt(min2.Value);
        int pred_star = results[2].AsEnumerable<float>().ToList().IndexOf(results[2].AsEnumerable<float>().Max());
        return (pred_name, pred_star);
    }
}
