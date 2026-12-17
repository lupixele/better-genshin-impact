using System;
using System.Threading.Tasks;
using System.Windows;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>
/// Merge high-frequency refresh requests: requests can come from any thread, and refreshes are always executed sequentially on the UI thread;
/// When a request is received while the refresh is in progress, it will only be run once after the refresh is completed. Repeated queries will not be accumulated and the last change will not be missed.
/// </summary>
public sealed class PuloniaCoalescedRefresh
{
    /// <summary>The actual refresh operation is called on the UI thread. </summary>
    private readonly Func<Task> _refresh;

    /// <summary>The merge window to wait before each round of refresh; when it is zero, there is no waiting. </summary>
    private readonly TimeSpan _delay;

    /// <summary>Whether a round of refresh is being executed. </summary>
    private bool _isRunning;

    /// <summary> Whether there are any unprocessed refresh requests. </summary>
    private bool _isRequested;

    /// <summary>Create a refresh combiner. </summary>
    /// <param name="refresh">Refresh operation; exceptions only record debugging information and do not interrupt subsequent requests. </param>
    /// <param name="delay">The merge window before each round of refresh. </param>
    public PuloniaCoalescedRefresh(Func<Task> refresh, TimeSpan delay = default)
    {
        _refresh = refresh;
        _delay = delay;
    }

    /// <summary>Requests a refresh; ignored if there is no UI scheduler or the program is closing. </summary>
    public void Request()
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted)
            return;
        dispatcher.BeginInvoke(new Action(() => _ = RunAsync()));
    }

    /// <summary>Execute a refresh loop on the UI thread until there are no new requests. </summary>
    private async Task RunAsync()
    {
        _isRequested = true;
        if (_isRunning)
            return;
        _isRunning = true;
        try
        {
            while (_isRequested)
            {
                if (_delay > TimeSpan.Zero)
                    await Task.Delay(_delay);
                _isRequested = false;
                try
                {
                    await _refresh();
                }
                catch (Exception ex)
                {
                    // Refresh operations self-report expected errors; here we only prevent unobserved exceptions from interrupting subsequent refreshes.
                    System.Diagnostics.Debug.WriteLine(ex);
                }
            }
        }
        finally
        {
            _isRunning = false;
        }
    }
}
