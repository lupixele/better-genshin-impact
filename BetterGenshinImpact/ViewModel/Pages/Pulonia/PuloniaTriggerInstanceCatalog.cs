using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.Service.Instance;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>
/// Instance directory used for trigger setting (Coordinated Design 9.5): Lists all instances that can be selected as execution instances (main instance, desktop clone, established Yuanyuanshin instance, online is not required),
/// Determine whether the instance is online, and read the timed trigger cursor in the state.json of other instances to display "Processed until 04:30".
/// Yuanyuanshen instances come from the Yuanyuanshen instance directory and the instance directory of Pulonia; they are read-only and do not write any files.
/// </summary>
public sealed class PuloniaTriggerInstanceCatalog
{
    /// <summary>Pulonia storage, providing the instance directory location. </summary>
    private readonly PuloniaTaskStore _store;

    /// <summary>Account service: the instance key of this instance, the current account of each instance and online judgment. </summary>
    private readonly IPuloniaAccountService _accounts;

    /// <summary>Run the view across instances and read the trigger cursor of other instances; it can be empty in the test. </summary>
    private readonly PuloniaRunOverview? _overview;

    /// <summary> Yuanyuanshin instance directory; it can be empty in the test, and only the Yuanyuanshin instances in the Pulonia instance directory are listed. </summary>
    private readonly WebViewInstanceStore? _webViews;

    /// <summary>
    /// Create an instance directory.
    /// </summary>
    /// <param name="store">Pulonia Storage</param>
    /// <param name="accounts">Account Service</param>
    /// <param name="overview">Run the view across instances; when empty, the cursor of other instances is not displayed</param>
    /// <param name="webViews">Yun Yuanshen instance directory; if empty, only Yunyuan Shen instances will be listed according to the Pulonia instance directory </param>
    public PuloniaTriggerInstanceCatalog(PuloniaTaskStore store, IPuloniaAccountService accounts,
        PuloniaRunOverview? overview = null, WebViewInstanceStore? webViews = null)
    {
        _store = store;
        _accounts = accounts;
        _overview = overview;
        _webViews = webViews;
    }

    /// <summary>The instance key of this instance. </summary>
    public string CurrentInstanceKey => _accounts.CurrentInstanceKey;

    /// <summary>Account service, press 4.5 to check the current account of each execution instance before saving. </summary>
    public IPuloniaAccountService Accounts => _accounts;

    /// <summary>
    /// All instances of the execution instance can be selected, arranged by main instance, desktop clone, and Yuanshen instance (by name); the directory name is read synchronously, and the overhead is very small.
    /// </summary>
    /// <param name="extraKeys">Additional instance keys to be listed (e.g. execution instances in saved triggers that can be seen and canceled even if the instance is deleted) </param>
    /// <returns>Instance key and display name </returns>
    public IReadOnlyList<(string Key, string Name)> ListInstances(IEnumerable<string> extraKeys)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal) { PuloniaInstanceKey.Primary, PuloniaInstanceKey.ChildSession };
        // 1. Pulonia instance directory: All instances that have used Pulonia have settings files.
        try
        {
            var root = Path.Combine(_store.RootDirectory, "instances");
            if (Directory.Exists(root))
                foreach (var directory in Directory.EnumerateDirectories(root))
                    if (PuloniaInstanceKey.TryFromDirectoryName(Path.GetFileName(directory)) is { } key)
                        keys.Add(key);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine(ex);
        }
        // 2. Established Yuanyuanshin instances: Instances that have never been started are also listed
        try
        {
            foreach (var name in _webViews?.List() ?? [])
            {
                try { keys.Add(PuloniaInstanceKey.ForWebView(name)); }
                catch (PuloniaTaskValidationException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine(ex);
        }
        // 3. Saved execution instance
        foreach (var key in extraKeys)
            keys.Add(key);
        return keys.OrderBy(Order).ThenBy(key => key, StringComparer.Ordinal)
            .Select(key => (key, PuloniaInstanceKey.Describe(key))).ToArray();

        static int Order(string key) => key switch
        {
            PuloniaInstanceKey.Primary => 0,
            PuloniaInstanceKey.ChildSession => 1,
            _ => 2
        };
    }

    /// <summary>Whether the instance is online: This instance is always online, and other instances are judged according to the online mark. </summary>
    /// <param name="instanceKey">Instance Key</param>
    public bool IsOnline(string instanceKey) => _accounts.IsInstanceOnline(instanceKey);

    /// <summary>
    /// Whether the instance still exists: the main instance and the desktop clone always exist; the Yuanshen instance only exists in the Yuanshen instance directory (it is not judged when there is no directory service).
    /// </summary>
    /// <param name="instanceKey">Instance Key</param>
    public bool Exists(string instanceKey)
    {
        if (instanceKey is PuloniaInstanceKey.Primary or PuloniaInstanceKey.ChildSession || _webViews is null)
            return true;
        try
        {
            return _webViews.List().Any(name => WebViewKey(name) == instanceKey);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }

        // The instance key corresponding to the Yuanyuanshen instance name; null if the name is illegal
        static string? WebViewKey(string name)
        {
            try { return PuloniaInstanceKey.ForWebView(name); }
            catch (PuloniaTaskValidationException) { return null; }
        }
    }

    /// <summary>
    /// The key is the instance key for the timed trigger cursor of other instances; it is empty when there is no cross-instance running view or the read fails.
    /// </summary>
    /// <param name="ct">Cancel token</param>
    public async Task<IReadOnlyDictionary<string, IReadOnlyList<PuloniaTaskTriggerState>>> ListOtherCursorsAsync(
        CancellationToken ct = default)
    {
        if (_overview is null)
            return new Dictionary<string, IReadOnlyList<PuloniaTaskTriggerState>>();
        try
        {
            return await _overview.ListOtherTriggerCursorsAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            return new Dictionary<string, IReadOnlyList<PuloniaTaskTriggerState>>();
        }
    }
}
