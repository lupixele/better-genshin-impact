using BetterGenshinImpact.Core.Recognition.OCR.Paddle;

namespace BetterGenshinImpact.UnitTest.CoreTests.RecognitionTests.OCRTests;

/// <summary>Model access is determined based on the tensor contract to avoid mistakenly enabling multi-line submission for fixed batch or other layouts. </summary>
public class OcrBatchContractTests
{
    /// <summary>The same dynamic batch contract can be used with different model heights and dictionary sizes. </summary>
    [Theory]
    [InlineData(32, 97)] [InlineData(48, 6625)] [InlineData(48, 18710)]
    public void AcceptsCompatibleDynamicModels(int height, int labels)
        => Assert.True(OrtOcrInferenceSession.HasBatchContract(typeof(float), [-1, 3, height, -1],
            typeof(float), [-1, -1, labels], height));

    /// <summary>Reject fixed batch, NHWC, channel or height mismatch, fixed width and non-CTC output. </summary>
    [Theory]
    [InlineData(new[] { 1, 3, 48, -1 }, new[] { -1, -1, 97 })]
    [InlineData(new[] { 8, 3, 48, -1 }, new[] { -1, -1, 97 })]
    [InlineData(new[] { -1, 48, -1, 3 }, new[] { -1, -1, 97 })]
    [InlineData(new[] { -1, 1, 48, -1 }, new[] { -1, -1, 97 })]
    [InlineData(new[] { -1, 3, 32, -1 }, new[] { -1, -1, 97 })]
    [InlineData(new[] { -1, 3, 48, 320 }, new[] { -1, -1, 97 })]
    [InlineData(new[] { -1, 3, 48, -1 }, new[] { 1, -1, 97 })]
    [InlineData(new[] { -1, 3, 48, -1 }, new[] { -1, 97 })]
    [InlineData(new[] { -1, 3, 48, -1 }, new[] { -1, -1, 1 })]
    public void RejectsIncompatibleShapes(int[] input, int[] output)
        => Assert.False(OrtOcrInferenceSession.HasBatchContract(typeof(float), input, typeof(float), output, 48));

    /// <summary>The current preprocessing and decoding uses float32 and does not automatically take over other element types. </summary>
    [Fact]
    public void RejectsOtherElementTypes()
    {
        Assert.False(OrtOcrInferenceSession.HasBatchContract(typeof(Half), [-1, 3, 48, -1], typeof(float), [-1, -1, 97], 48));
        Assert.False(OrtOcrInferenceSession.HasBatchContract(typeof(float), [-1, 3, 48, -1], typeof(double), [-1, -1, 97], 48));
    }
}
