using BetterGenshinImpact.Core.Recognition.OCR.Engine;

namespace BetterGenshinImpact.UnitTest.CoreTests.RecognitionTests.OCRTests;

/// <summary>Check indexing and floating-point bit patterns for vectorized decoding and old scalar loops, covering parallel maxima and outliers. </summary>
public class OcrArgMaxTests
{
    /// <summary>Short lines, SIMD tails, and model dictionary lengths maintain their original semantics under various special values. </summary>
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(7)] [InlineData(16)]
    [InlineData(17)] [InlineData(129)] [InlineData(18710)]
    public void MatchesOriginalLoop(int count)
    {
        var random = new Random(42 + count);
        for (var repeat = 0; repeat < 25; repeat++)
        {
            var values = Enumerable.Range(0, count).Select(_ => (float)(random.NextDouble() * 20 - 10)).ToArray();
            AssertSame(values);
            if (count == 0) continue;
            values[count / 3] = 30;
            values[count * 2 / 3] = 30;
            AssertSame(values);
            values[count / 2] = float.NaN;
            AssertSame(values);
            values[^1] = float.PositiveInfinity;
            AssertSame(values);
        }
        foreach (var value in new[] { float.MinValue, float.NegativeInfinity, float.PositiveInfinity, float.NaN, -0f })
            AssertSame(Enumerable.Repeat(value, count).ToArray());
    }

    /// <summary>Use the old implementation for reference, and verify the bit pattern of the maximum value to avoid differences such as positive and negative zeros being covered up by Equals. </summary>
    private static void AssertSame(float[] row)
    {
        var value = float.MinValue;
        var index = 0;
        for (var i = 0; i < row.Length; i++)
        {
            if (row[i] > value) { value = row[i]; index = i; }
        }
        var actual = OcrArgMax.Find(row);
        Assert.Equal(index, actual.Index);
        Assert.Equal(BitConverter.SingleToInt32Bits(value), BitConverter.SingleToInt32Bits(actual.Value));
    }
}
