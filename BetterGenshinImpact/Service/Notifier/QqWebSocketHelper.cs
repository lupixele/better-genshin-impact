using System;
using System.Net.Http;
using BetterGenshinImpact.Infrastructure.Network;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Service.Notifier.Exception;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Service.Notifier;

/// <summary>
/// QQ official WebSocket client, used to automatically bind C2C OpenID.
/// C2C OpenID cannot be queried through the REST API and can only passively receive user private messages through the gateway.
/// (C2C_MESSAGE_CREATE) or add friend (FRIEND_ADD) event to obtain.
/// This helper class has passed three rounds of AI code review.
/// </summary>
public class QqWebSocketHelper
{
    private static readonly ILogger Logger = App.GetLogger<QqWebSocketHelper>();

    private const string TokenUrl = "https://bots.qq.com/app/getAppAccessToken";
    private const string GatewayUrl = "https://api.sgroup.qq.com/gateway";
    private const int Intents = 33554432; // 1 << 25, group chat and C2C events
    private const int BindTimeoutSeconds = 60;
    private const int VerifyCodeLength = 4;

    /// <summary>
    /// Connect to the QQ gateway, wait for the user's private chat robot to send the verification code, and automatically obtain the C2C OpenID.
    /// OpenID is returned on success, and <see cref="NotifierException"/> is thrown on failure.
    /// </summary>
    /// <param name="appId">QQ Open Platform AppID</param>
    /// <param name="clientSecret">QQ Open Platform AppSecret</param>
    /// <param name="onVerifyCode">Callback after generating the verification code, used by the UI to prompt the user to send the verification code</param>
    /// <param name="cancellationToken">Cancel token (triggered when user clicks cancel) </param>
    public static async Task<string> BindAsync(
        string appId,
        string clientSecret,
        Action<string> onVerifyCode,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(appId))
            throw new NotifierException("QQ AppID is empty");

        if (string.IsNullOrWhiteSpace(clientSecret))
            throw new NotifierException("QQ AppSecret is empty");

        var verifyCode = GenerateVerifyCode();

        using var httpClient = App.GetService<IHttpClientFactory>()!.CreateClient(HttpClientNames.Notification);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(BindTimeoutSeconds));
        var ct = timeoutCts.Token;

        // 1. Get access_token
        var accessToken = await GetAccessTokenAsync(httpClient, appId, clientSecret, ct);
        // 2. Get the WebSocket gateway address
        var gatewayUrl = await GetGatewayUrlAsync(httpClient, accessToken, ct);

        using var socket = new ClientWebSocket();
        // Proxy follows network and proxy settings
        if (App.GetService<AppWebProxy>() is { } proxy)
        {
            socket.Options.Proxy = proxy;
        }

        // 3. Connect to the gateway
        await socket.ConnectAsync(new Uri(gatewayUrl), ct);

        // 4. Receive Hello handshake and obtain heartbeat interval
        var heartbeatInterval = await ReceiveHelloAsync(socket, ct);
        // 5. Send Identify authentication and establish event subscription
        await SendIdentifyAsync(socket, accessToken, ct);

        // 6. The gateway subscription has been established. At this time, the verification code will be displayed to ensure that the user is already listening when sending messages.
        onVerifyCode(verifyCode);

        // 7. Start the background heartbeat thread
        using var heartbeatCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var seq = 0L;
        var heartbeatTask = RunHeartbeatAsync(socket, heartbeatInterval, () => Interlocked.Read(ref seq), heartbeatCts.Token);

        try
        {
            // 8. Enter the receiving loop and wait for the user to send the verification code
            return await ReceiveUntilOpenIdAsync(socket, verifyCode, (s) => { Interlocked.Exchange(ref seq, s); }, ct);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Triggered by an internal 60-second timeout, not canceled by the user.
            throw new NotifierException("Binding timeout, please send verification code within 60 seconds");
        }
        finally
        {
            // stop heartbeat
            heartbeatCts.Cancel();
            try
            {
                await heartbeatTask;
            }
            catch (OperationCanceledException)
            {
                // Heartbeat cancellation at the end of binding is expected behavior
            }
        }
    }

    /// <summary>
    /// Connect to the QQ gateway, wait for the user to send a verification code or the robot is added to the group chat, and automatically obtain the group OpenID.
    /// The group OpenID is returned successfully, and <see cref="NotifierException"/> is thrown if it fails.
    /// </summary>
    /// <param name="appId">QQ Open Platform AppID</param>
    /// <param name="clientSecret">QQ Open Platform AppSecret</param>
    /// <param name="onVerifyCode">Callback after generating the verification code, used by the UI to prompt the user to send the verification code</param>
    /// <param name="cancellationToken">Cancel token (triggered when user clicks cancel) </param>
    public static async Task<string> BindGroupAsync(
        string appId,
        string clientSecret,
        Action<string> onVerifyCode,
        Action<string> onBindingStatus,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(appId))
            throw new NotifierException("QQ AppID is empty");

        if (string.IsNullOrWhiteSpace(clientSecret))
            throw new NotifierException("QQ AppSecret is empty");

        var verifyCode = GenerateVerifyCode();

        using var httpClient = App.GetService<IHttpClientFactory>()!.CreateClient(HttpClientNames.Notification);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(BindTimeoutSeconds));
        var ct = timeoutCts.Token;

        try
        {
            // 1. Get access_token
            var accessToken = await GetAccessTokenAsync(httpClient, appId, clientSecret, ct);
            Logger.LogInformation("QQ group binding has obtained access token");
            // 2. Get the WebSocket gateway address
            var gatewayUrl = await GetGatewayUrlAsync(httpClient, accessToken, ct);

            using var socket = new ClientWebSocket();
            // Proxy follows network and proxy settings
            if (App.GetService<AppWebProxy>() is { } proxy)
            {
                socket.Options.Proxy = proxy;
            }
            // 3. Connect to the gateway
            await socket.ConnectAsync(new Uri(gatewayUrl), ct);
            Logger.LogInformation("QQ group binding is connected to WebSocket gateway");

            // 4. Receive Hello handshake and obtain heartbeat interval
            var heartbeatInterval = await ReceiveHelloAsync(socket, ct);
            // 5. Send Identify authentication and establish event subscription
            await SendIdentifyAsync(socket, accessToken, ct);

            // seq needs to be initialized before waiting for READY: the s carried by the READY event must be saved.
            // Otherwise, the first heartbeat will send d=null, and the gateway requires the heartbeat after receiving READY to carry the latest s
            var seq = 0L;
            var setSeq = (long s) => { Interlocked.Exchange(ref seq, s); };

            // 6. Wait for gateway READY confirmation (op=0, t=READY) to ensure that the subscription has actually taken effect.
            //    Prevent the GROUP_ADD_ROBOT event from being lost due to the user joining the group before the subscription is established.
            await ReceiveReadyAsync(socket, setSeq, ct);
            Logger.LogInformation("QQ group binding has received READY and starts waiting for group events");

            // 7. The gateway subscription has been confirmed to be ready. At this time, the verification code will be displayed to ensure that the user is already listening when sending messages.
            onVerifyCode(verifyCode);

            // 8. Start the background heartbeat thread
            using var heartbeatCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var heartbeatTask = RunHeartbeatAsync(socket, heartbeatInterval, () => Interlocked.Read(ref seq), heartbeatCts.Token);

            try
            {
                // 9. Enter the receiving loop and wait for the user to send the verification code or the robot to be added to the group chat
                return await ReceiveUntilGroupOpenIdAsync(
                    socket,
                    verifyCode,
                    (s) => { Interlocked.Exchange(ref seq, s); },
                    onBindingStatus,
                    ct);
            }
            finally
            {
                // stop heartbeat
                heartbeatCts.Cancel();
                try
                {
                    await heartbeatTask;
                }
                catch (OperationCanceledException)
                {
                    // Heartbeat cancellation at the end of binding is expected behavior
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Triggered by an internal 60-second timeout (covering the entire token retrieval/connection/handshake/reception process), it is not automatically canceled by the user.
            throw new NotifierException("Binding timeout, please add the robot to the group chat within 60 seconds, or send the verification code @robot in the group");
        }
    }

    /// <summary>
    /// Generate a 4-digit random number verification code for users to confirm their identity.
    /// </summary>
    private static string GenerateVerifyCode()
    {
        var rng = new Random();
        var code = new char[VerifyCodeLength];
        for (var i = 0; i < VerifyCodeLength; i++)
            code[i] = (char)('0' + rng.Next(10));
        return new string(code);
    }

    /// <summary>
    /// Get QQ access_token (call getAppAccessToken interface).
    /// </summary>
    private static async Task<string> GetAccessTokenAsync(HttpClient httpClient, string appId, string clientSecret, CancellationToken ct)
    {
        var body = JsonSerializer.Serialize(new { appId, clientSecret });
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var response = await httpClient.PostAsync(TokenUrl, content, ct);
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadAsStringAsync(ct);
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.GetProperty("access_token").GetString()!;
    }

    /// <summary>
    /// Get the QQ WebSocket gateway address (call the /gateway interface).
    /// </summary>
    private static async Task<string> GetGatewayUrlAsync(HttpClient httpClient, string accessToken, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, GatewayUrl);
        request.Headers.Add("Authorization", $"QQBot {accessToken}");
        using var response = await httpClient.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadAsStringAsync(ct);
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.GetProperty("url").GetString()!;
    }

    /// <summary>
    /// Receive WebSocket Hello message (opcode=10) and parse the heartbeat interval.
    /// </summary>
    private static async Task<int> ReceiveHelloAsync(ClientWebSocket socket, CancellationToken ct)
    {
        var payload = await ReceiveMessageAsync(socket, ct);
        using var doc = JsonDocument.Parse(payload);
        var root = doc.RootElement;
        var op = root.GetProperty("op").GetInt32();
        if (op != 10)
            throw new NotifierException($"Gateway returned exception opcode {op}, expecting Hello (10)");

        if (root.TryGetProperty("d", out var d) && d.TryGetProperty("heartbeat_interval", out var interval))
            return interval.GetInt32();

        return 45000;
    }

    /// <summary>
    /// Wait for the gateway READY event (opcode=0, t=READY) to confirm that the authentication and event subscription have taken effect.
    /// The user must be prompted to join the group/send verification code after receiving READY, otherwise the events before the subscription is established will be lost.
    /// The sequence number s carried in the READY message is saved through setSeq for use in subsequent heartbeat packets.
    /// </summary>
    private static async Task ReceiveReadyAsync(ClientWebSocket socket, Action<long> setSeq, CancellationToken ct)
    {
        while (true)
        {
            var payload = await ReceiveMessageAsync(socket, ct);
            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;

            if (!root.TryGetProperty("op", out var opElement))
                continue;

            var op = opElement.GetInt32();

            // op=9 means authentication failed
            if (op == 9)
                throw new NotifierException("QQ 机器人鉴权失败（op=9），请检查 AppID/AppSecret 与事件权限");

            if (op != 0)
                continue;

            if (!root.TryGetProperty("t", out var tElement))
                continue;

            var eventType = tElement.GetString();
            if (eventType != "READY")
                continue;

            // Save the sequence number carried by READY. The heartbeat packet must use the latest s (d=null is only allowed for the first connection)
            if (root.TryGetProperty("s", out var sElement) && sElement.TryGetInt64(out var sVal))
                setSeq(sVal);

            return;
        }
    }

    /// <summary>
    /// Send the Identify authentication package (opcode=2) and establish an event subscription connection.
    /// </summary>
    private static async Task SendIdentifyAsync(ClientWebSocket socket, string accessToken, CancellationToken ct)
    {
        var payload = JsonSerializer.Serialize(new
        {
            op = 2,
            d = new
            {
                token = $"QQBot {accessToken}",
                intents = Intents,
                shard = new[] { 0, 1 }
            }
        });
        await SendMessageAsync(socket, payload, ct);
    }

    /// <summary>
    /// The background heartbeat loops and sends opcode=1 heartbeat packets at intervals specified by the gateway.
    /// When sending for the first time, d=null, and then the latest received message sequence number s is sent.
    /// </summary>
    private static async Task RunHeartbeatAsync(ClientWebSocket socket, int heartbeatInterval, Func<long> getSeq, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(heartbeatInterval, ct);
                var seq = getSeq();
                string payload;
                if (seq == 0)
                    payload = JsonSerializer.Serialize(new { op = 1, d = (int?)null });
                else
                    payload = JsonSerializer.Serialize(new { op = 1, d = seq });
                await SendMessageAsync(socket, payload, ct);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown
        }
        catch (System.Exception ex)
        {
            Logger.LogWarning("QQ heartbeat cycle stopped: {ex}", ex.Message);
        }
    }

    /// <summary>
    /// Receive loop, wait for user to send verification code or add friend, extract OpenID.
    /// Only accept C2C messages containing verification codes or friend addition events.
    /// </summary>
    private static async Task<string> ReceiveUntilOpenIdAsync(ClientWebSocket socket, string verifyCode, Action<long> setSeq, CancellationToken ct)
    {
        while (true)
        {
            var payload = await ReceiveMessageAsync(socket, ct);
            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;

            if (!root.TryGetProperty("op", out var opElement))
                continue;

            var op = opElement.GetInt32();

            // op=9 indicates authentication failure, usually because the robot has not applied for C2C event permissions.
            if (op == 9)
                throw new NotifierException("The QQ robot has not been authorized for single chat events. Please apply on the open platform.");

            if (op != 0)
                continue;

            if (!root.TryGetProperty("t", out var tElement))
                continue;

            var eventType = tElement.GetString();
            if (!root.TryGetProperty("d", out var d))
                continue;

            // Save the message sequence number for heartbeat packets
            if (root.TryGetProperty("s", out var sElement) && sElement.TryGetInt64(out var sVal))
                setSeq(sVal);

            if (eventType == "C2C_MESSAGE_CREATE")
            {
                // User private message: Verify whether the message content contains a verification code
                var openId = ExtractOpenId(d, "author", "user_openid");
                if (!string.IsNullOrWhiteSpace(openId))
                {
                    var content = ExtractString(d, "content");
                    if (content != null && content.Contains(verifyCode))
                        return openId;
                }
            }
            else if (eventType == "FRIEND_ADD")
            {
                // Friend adding event: directly extract openid
                var openId = ExtractOpenId(d, "openid");
                if (!string.IsNullOrWhiteSpace(openId))
                    return openId;
            }
        }
    }

    /// <summary>
    /// Extracts the string value of the specified attribute from a JSON element.
    /// </summary>
    private static string? ExtractString(JsonElement d, string property)
    {
        if (d.TryGetProperty(property, out var element) && element.ValueKind == JsonValueKind.String)
            return element.GetString();
        return null;
    }

    /// <summary>
    /// Extract OpenIDs hierarchically from JSON elements by path.
    /// For example, ExtractOpenId(d, "author", "user_openid") corresponds to d.author.user_openid.
    /// </summary>
    private static string? ExtractOpenId(JsonElement d, params string[] path)
    {
        var current = d;
        foreach (var segment in path)
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(segment, out current))
                return null;
        }

        return current.ValueKind == JsonValueKind.String ? current.GetString() : null;
    }

    /// <summary>
    /// Receive loop, wait for the user to send the verification code or the robot to be added to the group chat, and extract the group_openid.
    /// Used in group chat binding scenarios, listening for GROUP_AT_MESSAGE_CREATE and GROUP_ADD_ROBOT events.
    /// </summary>
    private static async Task<string> ReceiveUntilGroupOpenIdAsync(
        ClientWebSocket socket,
        string verifyCode,
        Action<long> setSeq,
        Action<string> onBindingStatus,
        CancellationToken ct)
    {
        while (true)
        {
            var payload = await ReceiveMessageAsync(socket, ct);
            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;

            if (!root.TryGetProperty("op", out var opElement))
                continue;

            var op = opElement.GetInt32();

            // op=9 indicates authentication failure, usually because the robot has not applied for group chat event permissions.
            if (op == 9)
                throw new NotifierException("The QQ robot has not been granted permission for group chat events. Please apply on the open platform.");

            if (op != 0)
                continue;

            if (!root.TryGetProperty("t", out var tElement))
                continue;

            var eventType = tElement.GetString();
            if (!root.TryGetProperty("d", out var d))
                continue;

            Logger.LogInformation("QQ group binding received gateway event: {EventType}", eventType);

            // Save the message sequence number for heartbeat packets
            if (root.TryGetProperty("s", out var sElement) && sElement.TryGetInt64(out var sVal))
                setSeq(sVal);

            // QQ may currently push @ messages in the group with GROUP_MESSAGE_CREATE.
            // Even if the message contains @robot; it is also compatible with GROUP_AT_MESSAGE_CREATE in the official documentation.
            if (eventType == "GROUP_AT_MESSAGE_CREATE" || eventType == "GROUP_MESSAGE_CREATE")
            {
                // Group chat message event: Verify whether the message content contains the verification code and return group_openid
                var groupOpenId = ExtractString(d, "group_openid");
                var content = ExtractString(d, "content");
                var isVerifyCodeMatched = content?.Contains(verifyCode) == true;
                Logger.LogInformation(
                    "QQ group binding received group @ message: including group OpenID={HasGroupOpenId}, verification code matching={IsVerifyCodeMatched}",
                    !string.IsNullOrWhiteSpace(groupOpenId),
                    isVerifyCodeMatched);
                if (!string.IsNullOrWhiteSpace(groupOpenId))
                {
                    if (isVerifyCodeMatched)
                        return groupOpenId;
                }

                onBindingStatus(isVerifyCodeMatched
                    ? "Received @robot message in the group, but did not obtain the group OpenID, please try again"
                    : "Received a message from @bot in the group, but the verification code does not match. Please send the currently displayed verification code.");
            }
            else if (eventType == "GROUP_ADD_ROBOT")
            {
                // Robot is added to group chat event: directly extract group_openid
                var groupOpenId = ExtractOpenId(d, "group_openid");
                Logger.LogInformation("QQ group binding received the robot joining event: including group OpenID={HasGroupOpenId}", !string.IsNullOrWhiteSpace(groupOpenId));
                if (!string.IsNullOrWhiteSpace(groupOpenId))
                    return groupOpenId;

                onBindingStatus("The robot joining event has been received, but the group OpenID has not been obtained. Please try again.");
            }
        }
    }

    /// <summary>
    /// Receive a complete message from WebSocket (handling shard splicing).
    /// </summary>
    private static async Task<string> ReceiveMessageAsync(ClientWebSocket socket, CancellationToken ct)
    {
        var buffer = new byte[8192];
        using var ms = new System.IO.MemoryStream();
        WebSocketReceiveResult result;
        do
        {
            result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
            if (result.MessageType == WebSocketMessageType.Close)
                throw new NotifierException("QQ gateway closed the connection");

            ms.Write(buffer, 0, result.Count);
        } while (!result.EndOfMessage);

        return Encoding.UTF8.GetString(ms.ToArray());
    }

    /// <summary>
    /// Send a text message to WebSocket.
    /// </summary>
    private static async Task SendMessageAsync(ClientWebSocket socket, string payload, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(payload);
        await socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct);
    }
}
