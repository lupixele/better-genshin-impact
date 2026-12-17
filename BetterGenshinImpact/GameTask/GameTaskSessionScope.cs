using System;
using System.Threading;

namespace BetterGenshinImpact.GameTask;

/// <summary>
/// Marks that the current asynchronous stream already holds a task session (task lock, running environment and task mode).
/// Code within a session can no longer start tasks through TaskRunner and should call the task's RunAsync directly.
/// </summary>
public static class GameTaskSessionScope
{
    /// <summary>
    /// Whether the current asynchronous stream is within a session.
    /// </summary>
    private static readonly AsyncLocal<bool> Active = new();

    /// <summary>
    /// Whether the current asynchronous stream is within a session.
    /// </summary>
    public static bool IsActive => Active.Value;

    /// <summary>
    /// Enter the session. Calls during the session must be wrapped with using in the method that holds the session for the markup to flow to subsequent awaits.
    /// </summary>
    /// <returns>A handle that is restored to its original value when leaving the session. </returns>
    public static IDisposable Enter()
    {
        var previous = Active.Value;
        Active.Value = true;
        return new Scope(previous);
    }

    /// <summary>
    /// Restores the original value when leaving the session.
    /// </summary>
    /// <param name="previous">The value before entry. </param>
    private sealed class Scope(bool previous) : IDisposable
    {
        /// <summary>
        /// Has it been restored?
        /// </summary>
        private bool _disposed;

        /// <inheritdoc />
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Active.Value = previous;
        }
    }
}
