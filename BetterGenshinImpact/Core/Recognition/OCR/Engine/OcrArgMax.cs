using System;
using System.Numerics;
using System.Runtime.InteropServices;

namespace BetterGenshinImpact.Core.Recognition.OCR.Engine;

/// <summary>OCR SIMD maximum lookup for probabilistic rows, preserving first index and outlier semantics for scalar term-wise comparisons. </summary>
internal static class OcrArgMax
{
    /// <summary> Returns the maximum probability and earliest index; short lines, NaN, and special extreme values ​​use the original scalar logic. </summary>
    internal static (float Value, int Index) Find(ReadOnlySpan<float> row)
    {
        var lanes = Vector<float>.Count;
        if (!Vector.IsHardwareAccelerated || row.Length < lanes * 2) return Scalar(row);
        var vectors = MemoryMarshal.Cast<float, Vector<float>>(row);
        var maximum = vectors[0];
        if (!Vector.EqualsAll(maximum, maximum)) return Scalar(row);
        for (var i = 1; i < vectors.Length; i++)
        {
            var current = vectors[i];
            if (!Vector.EqualsAll(current, current)) return Scalar(row);
            maximum = Vector.Max(maximum, current);
        }
        var value = maximum[0];
        for (var i = 1; i < lanes; i++) value = MathF.Max(value, maximum[i]);
        for (var i = vectors.Length * lanes; i < row.Length; i++)
        {
            if (float.IsNaN(row[i])) return Scalar(row);
            value = MathF.Max(value, row[i]);
        }
        if (!float.IsFinite(value) || value == float.MinValue) return Scalar(row);

        // The second pass locates the first hit and returns the value from the original array to retain the positive and negative zero equal bit pattern.
        var target = new Vector<float>(value);
        for (var i = 0; i < vectors.Length; i++)
        {
            if (!Vector.EqualsAny(vectors[i], target)) continue;
            for (var lane = 0; lane < lanes; lane++)
            {
                var index = i * lanes + lane;
                if (row[index] == value) return (row[index], index);
            }
        }
        for (var i = vectors.Length * lanes; i < row.Length; i++)
            if (row[i] == value) return (row[i], i);
        return Scalar(row);
    }

    /// <summary>Retain the strict greater than comparison, default index and float.MinValue initial value of the original Rec implementation. </summary>
    private static (float Value, int Index) Scalar(ReadOnlySpan<float> row)
    {
        var value = float.MinValue;
        var index = 0;
        for (var i = 0; i < row.Length; i++)
        {
            if (row[i] <= value || float.IsNaN(row[i])) continue;
            value = row[i];
            index = i;
        }
        return (value, index);
    }
}
