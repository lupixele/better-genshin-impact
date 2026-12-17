using System;
using System.Net.Http;
using BetterGenshinImpact.Infrastructure.Network;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Service.Notifier;

/// <summary>
/// WeChat Clawbot session maintainer.
///
/// Life cycle: Construction → StartAsync() → InitAsync (restore state from Store) + RunLoopAsync (long polling loop) → Dispose.
/// - StartAsync only restores the last session state (quick completion) and does not block sending.
/// - RunLoopAsync continuously polls getupdates and refreshes context_token/get_updates_buf,
///   And persist independently through WechatClawbotSessionStore without writing NotificationConfig.
///   Avoid triggering AllConfig's PropertyChanged → Save() / RefreshNotifiers() side effects.
/// - Dispose cancels the token in sequence, waits for _initTask and _loopTask to exit completely, and then releases dependent resources.
///   Avoid old loop still accessing the released semaphore/HttpClient causing ObjectDisposedException.
///
/// Similar to the WebSocket heartbeat of the QQ channel, but the iLink protocol is implemented using HTTP long polling.
/// </summary>
public sealed class WechatClawbotSession : IDisposable
{
    private static readonly ILogger<WechatClawbotSession> Logger = App.GetLogger<WechatClawbotSession>();

    private const int DefaultLongPollTimeoutMs = 35000;
    private const int MaxConsecutiveFailures = 3;
    private const int BackoffDelayMs = 30000;
    private const int RetryDelayMs = 2000;

    private readonly string _botToken;
    private readonly string _baseUrl;
    private readonly string _toUserId;
    private readonly HttpClient _httpClient;
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _tokenSemaphore = new(1, 1);

    private string _contextToken;
    private string _getUpdatesBuf;
    private Task? _initTask;
    private Task? _loopTask;
    private bool _disposed;

    public WechatClawbotSession(string botToken, string baseUrl, string toUserId)
    {
        _botToken = botToken;
        _baseUrl = WechatClawbotHelper.NormalizeBaseUrl(baseUrl);
        _toUserId = toUserId;
        _contextToken = string.Empty;
        _getUpdatesBuf = string.Empty;
        // Long polling dedicated HttpClient: the timeout needs to be greater than the server hold time (35s), and the 30s shared client cannot be reused.
        _httpClient = App.GetService<IHttpClientFactory>()!.CreateClient(HttpClientNames.Notification);
        _httpClient.Timeout = TimeSpan.FromSeconds(60);
    }

    /// <summary>
    /// Asynchronous start: Start a background long polling loop (idempotent) after restoring the last session state.
    /// The returned initialization task is only responsible for restoring the state and will be waited before obtaining the context_token.
    /// </summary>
    public Task StartAsync()
    {
        if (_initTask != null)
            return _initTask;
        if (string.IsNullOrWhiteSpace(_botToken) || string.IsNullOrWhiteSpace(_toUserId))
            return Task.CompletedTask;

        _initTask = InitAsync(_cts.Token);
        return _initTask;
    }

    private async Task InitAsync(CancellationToken ct)
    {
        // Restore last session state from independent storage
        var (token, buf) = await WechatClawbotSessionStore.LoadAsync(_botToken);
        if (ct.IsCancellationRequested)
            return;
        _contextToken = token;
        _getUpdatesBuf = buf;

        _loopTask = Task.Run(() => RunLoopAsync(ct));
    }

    /// <summary>
    /// Get the currently cached context_token (thread-safe, protected by SemaphoreSlim).
    /// Will wait for _initTask to complete (restoring state from Store), ensuring that empty tokens are not returned.
    /// </summary>
    public async Task<string> GetContextTokenAsync(CancellationToken ct)
    {
        if (_initTask != null && !_initTask.IsCompleted)
        {
            try
            {
                await _initTask.WaitAsync(ct);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (System.Exception)
            {
                // If the initialization fails, continue to use the empty token and hand it over to the upper layer to report an error.
            }
        }

        await _tokenSemaphore.WaitAsync(ct);
        try
        {
            return _contextToken;
        }
        finally
        {
            _tokenSemaphore.Release();
        }
    }

    /// <summary>
    /// Stop the session and release all resources. Waiting order:
    /// 1. Cancel CTS (notify long polling to stop)
    /// 2. Wait for _initTask (status recovery) to complete
    /// 3. Wait for _loopTask (long polling loop) to complete
    /// 4. Release CTS / SemaphoreSlim / HttpClient
    /// Executing in this order prevents loops from accessing resources after they have been released.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _cts.Cancel();

        // Wait for the initialization task to complete first (it is responsible for starting _loopTask, but does not wait for _loopTask to end)
        try
        {
            _initTask?.GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            // Exit due to cancellation is expected behavior
        }
        catch (System.Exception ex)
        {
            Logger.LogWarning("WeChat Clawbot session initialization stopped abnormally: {Ex}", ex.Message);
        }

        // Wait for the long polling loop to exit completely to avoid it still accessing the released semaphore/HttpClient
        try
        {
            _loopTask?.GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            // Exit due to cancellation is expected behavior
        }
        catch (System.Exception ex)
        {
            Logger.LogWarning("WeChat Clawbot long polling stop exception: {Ex}", ex.Message);
        }

        _cts.Dispose();
        _tokenSemaphore.Dispose();
        _httpClient.Dispose();
    }

    private async Task RunLoopAsync(CancellationToken ct)
    {
        var timeoutMs = DefaultLongPollTimeoutMs;
        var consecutiveFailures = 0;

        while (!ct.IsCancellationRequested)
        {
            try
            {
                var resp = await WechatClawbotHelper.GetUpdatesAsync(
                    _httpClient, _baseUrl, _botToken, _getUpdatesBuf, timeoutMs, ct);

                if (resp.Ret != 0 || resp.ErrCode != 0)
                {
                    consecutiveFailures++;
                    Logger.LogWarning("微信 Clawbot getupdates 失败：ret={Ret} errcode={ErrCode} errmsg={ErrMsg}（{Count}/{Max}）",
                        resp.Ret, resp.ErrCode, resp.ErrMsg, consecutiveFailures, MaxConsecutiveFailures);
                    if (consecutiveFailures >= MaxConsecutiveFailures)
                    {
                        consecutiveFailures = 0;
                        await DelayAsync(BackoffDelayMs, ct);
                    }
                    else
                    {
                        await DelayAsync(RetryDelayMs, ct);
                    }
                    continue;
                }

                consecutiveFailures = 0;
                if (!string.IsNullOrWhiteSpace(resp.GetUpdatesBuf))
                    _getUpdatesBuf = resp.GetUpdatesBuf;

                if (resp.LongPollingTimeoutMs is > 0)
                    timeoutMs = resp.LongPollingTimeoutMs.Value;

                var tokenDirty = false;
                foreach (var msg in resp.Msgs ?? [])
                {
                    if (string.Equals(msg.FromUserId, _toUserId, StringComparison.Ordinal) &&
                        !string.IsNullOrWhiteSpace(msg.ContextToken))
                    {
                        await _tokenSemaphore.WaitAsync(ct);
                        try
                        {
                            if (_contextToken != msg.ContextToken)
                            {
                                _contextToken = msg.ContextToken!;
                                tokenDirty = true;
                            }
                        }
                        finally
                        {
                            _tokenSemaphore.Release();
                        }
                    }
                }

                // Independently persist the latest session state (without triggering global configuration changes)
                if (tokenDirty || !string.IsNullOrWhiteSpace(resp.GetUpdatesBuf))
                    await WechatClawbotSessionStore.SaveAsync(_botToken, _contextToken, _getUpdatesBuf);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (OperationCanceledException)
            {
                // The long polling client times out (>35s), which is regarded as idle between normal events and continues directly to the next round.
            }
            catch (System.Exception ex)
            {
                consecutiveFailures++;
                Logger.LogWarning("微信 Clawbot 长轮询异常（{Count}/{Max}）：{Ex}",
                    consecutiveFailures, MaxConsecutiveFailures, ex.Message);
                if (consecutiveFailures >= MaxConsecutiveFailures)
                {
                    consecutiveFailures = 0;
                    await DelayAsync(BackoffDelayMs, ct);
                }
                else
                {
                    await DelayAsync(RetryDelayMs, ct);
                }
            }
        }
    }

    private static async Task DelayAsync(int ms, CancellationToken ct)
    {
        try
        {
            await Task.Delay(ms, ct);
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown
        }
    }
}
