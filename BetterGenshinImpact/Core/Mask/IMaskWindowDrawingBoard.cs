using System;
using System.Collections.Generic;
using System.Threading;

namespace BetterGenshinImpact.Core.Mask;

/// <summary>
/// Mask window drawing entrance (business side).
/// Thread-safe, all methods only write data and return immediately, without waiting for the UI; when to redraw is decided by the mask window.
/// </summary>
public interface IMaskWindowDrawingBoard
{
    /// <summary>
    /// Whole set replacement. Equivalent to <see cref="Clear"/> when shapes is null or empty; does nothing if the content is the same as the current one
    /// </summary>
    void Set(MaskWindowDrawingGroup group, IReadOnlyList<MaskWindowDrawingShape>? shapes);

    void Clear(MaskWindowDrawingGroup group);

    void ClearAll();
}

public static class MaskWindowDrawingBoardExtensions
{
    public static void Set(this IMaskWindowDrawingBoard board, MaskWindowDrawingGroup group, MaskWindowDrawingShape shape)
    {
        board.Set(group, new[] { shape });
    }

    /// <summary>
    /// Returns a scope and clears the group when Dispose. Used for "display during the task and clear after completion"
    /// </summary>
    public static IDisposable Scope(this IMaskWindowDrawingBoard board, MaskWindowDrawingGroup group)
    {
        return new MaskWindowDrawingScope(board, group);
    }

    private sealed class MaskWindowDrawingScope(IMaskWindowDrawingBoard board, MaskWindowDrawingGroup group) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                board.Clear(group);
            }
        }
    }
}
