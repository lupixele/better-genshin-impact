using BetterGenshinImpact.Core.Recognition.OCR.Paddle;
using Microsoft.ML.OnnxRuntime.Tensors;
using OpenCvSharp;

namespace BetterGenshinImpact.UnitTest.CoreTests.RecognitionTests.OCRTests;

/// <summary>Verify the dimensions, supplementary edges and original input order of real preprocessing and batch assembly, without loading the OCR model. </summary>
public class RecBatchTests
{
    /// <summary>Text lines of different widths are merged and run once, zeros are padded on the right side, and the output is restored to the caller order. </summary>
    [Fact]
    public void BatchesLinesWithRightPaddingAndPreservesOrder()
    {
        var session = new Session();
        using var rec = new Rec(["短", "中", "长"],
            PaddleOcrService.PaddleOcrModelType.V6.RecognitionVersion, session) { EnableBatchInference = true };
        using var wide = new Mat(48, 24, MatType.CV_8UC3, Scalar.White);
        using var narrow = new Mat(48, 8, MatType.CV_8UC3, Scalar.White);
        using var middle = new Mat(48, 16, MatType.CV_8UC3, Scalar.White);
        var results = rec.Run([wide, narrow, middle], batchSize: 3);
        Assert.Equal(1, session.Calls);
        Assert.Equal(new[] { 3, 3, 48, 24 }, session.Shape);
        Assert.Equal(new[] { "长", "短", "中" }, results.Select(result => result.Text));
        Assert.All(results, result => Assert.Equal(0.9f, result.Score));
        foreach (var (batch, width) in new[] { (0, 8), (1, 16), (2, 24) })
            for (var row = 0; row < 3 * 48; row++)
            {
                var offset = batch * 3 * 48 * 24 + row * 24;
                for (var x = 0; x < width; x++) Assert.InRange(session.Input[offset + x], 0.999f, 1.001f);
                for (var x = width; x < 24; x++) Assert.Equal(0f, session.Input[offset + x]);
            }
    }

    /// <summary>A single line will not be expanded into multiple lines, and empty input will not call native inference. </summary>
    [Fact]
    public void SingleAndEmptyInputsKeepTheirOriginalShape()
    {
        var session = new Session();
        using var rec = new Rec(["短", "中", "长"],
            PaddleOcrService.PaddleOcrModelType.V6.RecognitionVersion, session) { EnableBatchInference = true };
        Assert.Empty(rec.Run(Array.Empty<Mat>(), batchSize: 1));
        Assert.Equal(0, session.Calls);
        using var image = new Mat(48, 8, MatType.CV_8UC3, Scalar.White);
        Assert.Equal("短", rec.Run(image).Text);
        Assert.Equal(new[] { 1, 3, 48, 8 }, session.Shape);
        Assert.Equal(1, session.Calls);
    }

    /// <summary>Explicitly specify eight lines per batch, and verify that the text, order, and critical confidence are still consistent line by line across batches. </summary>
    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(8)] [InlineData(9)] [InlineData(17)]
    public void MatchesSequentialAcrossBatchBoundaries(int lineCount)
    {
        var batchSession = new ContentSession();
        var sequentialSession = new ContentSession();
        var config = PaddleOcrService.PaddleOcrModelType.V6.RecognitionVersion;
        using var batch = new Rec(["暗", "中", "亮"], config, batchSession) { EnableBatchInference = true };
        using var sequential = new Rec(["暗", "中", "亮"], config, sequentialSession);
        var inputs = Enumerable.Range(0, lineCount)
            .Select(i => new Mat(48, 8 + (lineCount - i) * 7, MatType.CV_8UC3, Scalar.All(i % 3 * 127)))
            .ToArray();
        try
        {
            var expected = sequential.Run(inputs, batchSize: 8);
            var actual = batch.Run(inputs, batchSize: 8);
            Assert.Equal(expected.Select(result => result.Text), actual.Select(result => result.Text));
            Assert.Equal(expected.Select(result => result.Score), actual.Select(result => result.Score));
            Assert.Equal((lineCount + 7) / 8, batchSession.Calls);
            Assert.Equal(lineCount, sequentialSession.Calls);
        }
        finally
        {
            foreach (var input in inputs) input.Dispose();
        }
    }

    /// <summary>Separately verify the default grouping of batch inference: nine rows are divided into eight rows and one row, independent of the number of CPU cores. </summary>
    [Fact]
    public void DefaultBatchSizeGroupsNineLinesAsEightAndOne()
    {
        var session = new ContentSession();
        using var rec = new Rec(["暗", "中", "亮"],
            PaddleOcrService.PaddleOcrModelType.V6.RecognitionVersion, session) { EnableBatchInference = true };
        using var image = new Mat(48, 8, MatType.CV_8UC3, Scalar.White);
        var results = rec.Run(Enumerable.Repeat(image, 9).ToArray());
        Assert.Equal(9, results.Length);
        Assert.Equal(2, session.Calls);
        Assert.Equal(new[] { 8, 1 }, session.Shapes.Select(shape => shape[0]));
    }

    /// <summary>Explicit batch size takes precedence over the default, supporting one row per batch or more than the default eight rows. </summary>
    [Theory]
    [InlineData(1, 9)] [InlineData(3, 3)] [InlineData(16, 1)]
    public void HonorsExplicitBatchSize(int batchSize, int expectedCalls)
    {
        var session = new ContentSession();
        using var rec = new Rec(["暗", "中", "亮"],
            PaddleOcrService.PaddleOcrModelType.V6.RecognitionVersion, session) { EnableBatchInference = true };
        using var image = new Mat(48, 8, MatType.CV_8UC3, Scalar.White);
        var results = rec.Run(Enumerable.Repeat(image, 9).ToArray(), batchSize: batchSize);
        Assert.Equal(expectedCalls, session.Calls);
        Assert.Equal(9, results.Length);
        Assert.All(results, result => Assert.Equal("亮", result.Text));
        Assert.All(session.Shapes, shape => Assert.InRange(shape[0], 1, batchSize));
    }

    /// <summary>When zero-padding compatibility is not declared, only equal-width inputs are merged, and the original pixel and output order are still consistent with line-by-line. </summary>
    [Fact]
    public void GroupsEqualWidthsWithoutPaddingWhenNotDeclared()
    {
        var batchSession = new ContentSession();
        var config = PaddleOcrService.PaddleOcrModelType.V6.RecognitionVersion with { AllowBatchPadding = false };
        using var batch = new Rec(["暗", "中", "亮"], config, batchSession) { EnableBatchInference = true };
        using var sequential = new Rec(["暗", "中", "亮"], config, new ContentSession());
        var inputs = new[] { 24, 8, 16, 24, 8 }
            .Select((width, i) => new Mat(48, width, MatType.CV_8UC3, Scalar.All(i % 3 * 127))).ToArray();
        try
        {
            var expected = sequential.Run(inputs, batchSize: 8);
            var actual = batch.Run(inputs, batchSize: 8);
            Assert.Equal(expected, actual);
            Assert.Equal(3, batchSession.Calls);
            Assert.Equal(new[] { 2, 3, 48, 8 }, batchSession.Shapes[0]);
            Assert.Equal(new[] { 1, 3, 48, 16 }, batchSession.Shapes[1]);
            Assert.Equal(new[] { 2, 3, 48, 24 }, batchSession.Shapes[2]);
        }
        finally
        {
            foreach (var input in inputs) input.Dispose();
        }
    }

    /// <summary>Determine the output characters from the real input pixels of each line, and detect whether splicing, edge filling and batch rearrangement change the content. </summary>
    private sealed class ContentSession : IOcrInferenceSession
    {
        /// <summary>Fixed test input name. </summary>
        public string InputName => "input";
        /// <summary>The number of inferences submitted for this recognition. </summary>
        internal int Calls { get; private set; }
        /// <summary>Capture the actual submitted shapes one at a time to check for unpadded equal-width groupings. </summary>
        internal List<int[]> Shapes { get; } = [];
        /// <summary> is the probability of returning different characters for each line and near the filtering threshold. </summary>
        public OcrInferenceResult[] Run(Tensor<float> input)
        {
            Calls++;
            Shapes.Add(input.Dimensions.ToArray());
            var batch = input.Dimensions[0];
            var data = ((DenseTensor<float>)input).Buffer.Span;
            var imageLength = data.Length / batch;
            var output = new float[batch * 4];
            for (var i = 0; i < batch; i++)
            {
                var pixel = data[i * imageLength];
                var label = pixel < -0.5f ? 1 : pixel > 0.5f ? 3 : 2;
                output[i * 4 + label] = 0.48f + label * 0.01f;
            }
            return [new OcrInferenceResult([batch, 1, 4], output)];
        }
        /// <summary>The test session does not hold native resources. </summary>
        public void Dispose() { }
    }

    /// <summary>Capture the actual input and return a different character for each batch position, for checking sorting recovery. </summary>
    private sealed class Session : IOcrInferenceSession
    {
        /// <summary>Test input name. </summary>
        public string InputName => "input";
        /// <summary>Cumulative number of inferences. </summary>
        internal int Calls { get; private set; }
        /// <summary>Last actual input size. </summary>
        internal int[] Shape { get; private set; } = [];
        /// <summary>Last actual input data snapshot. </summary>
        internal float[] Input { get; private set; } = [];
        /// <summary>Returns the single character probability corresponding to each batch, without relying on the model file. </summary>
        public OcrInferenceResult[] Run(Tensor<float> input)
        {
            Calls++;
            Shape = input.Dimensions.ToArray();
            Input = input.ToArray();
            var output = new float[Shape[0] * 4];
            for (var i = 0; i < Shape[0]; i++) output[i * 4 + i + 1] = 0.9f;
            return [new OcrInferenceResult([Shape[0], 1, 4], output)];
        }
        /// <summary>No native resources need to be released. </summary>
        public void Dispose() { }
    }
}
