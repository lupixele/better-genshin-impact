using BetterGenshinImpact.Service.ExternalAccess.Logging;
using Microsoft.AspNetCore.Http;
using Serilog.Events;
using System;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace BetterGenshinImpact.Service.ExternalAccess;

/// <summary>
/// Handles real-time logging WebSocket connections, history replay, and connection cleanup.
/// </summary>
public sealed class ExternalLogWebSocketHandler(ExternalLogHub logHub)
{
    /// <summary>
    /// camelCase JSON configuration used by WebSocket messages.
    /// </summary>
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Accepts and maintains a live logging WebSocket connection.
    /// </summary>
    /// <param name="context">Current HTTP request context. </param>
    public async Task HandleAsync(HttpContext context)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsync("This endpoint only accepts WebSocket connections.", context.RequestAborted);
            return;
        }

        if (!TryParseMinimumLevel(context.Request.Query["minimumLevel"], out var minimumLevel))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsync("minimumLevel is not a valid Serilog log level.", context.RequestAborted);
            return;
        }

        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        var subscription = logHub.Subscribe(minimumLevel);
        using var connectionCancellation = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);

        try
        {
            // WebSocket allows one receive and one send in parallel: the receiving task is responsible for detecting the client shutdown in time, and the sending task is responsible for log push.
            var sendTask = SendLogsAsync(socket, subscription, connectionCancellation.Token);
            var receiveTask = ReceiveUntilCloseAsync(socket, connectionCancellation.Token);
            await Task.WhenAny(sendTask, receiveTask).ConfigureAwait(false);
            await connectionCancellation.CancelAsync().ConfigureAwait(false);
            await AwaitConnectionTaskAsync(sendTask).ConfigureAwait(false);
            await AwaitConnectionTaskAsync(receiveTask).ConfigureAwait(false);
        }
        finally
        {
            logHub.Unsubscribe(subscription.Id);
            if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                try
                {
                    await socket.CloseOutputAsync(
                        WebSocketCloseStatus.NormalClosure,
                        "BetterGI log stream is closed.",
                        CancellationToken.None).ConfigureAwait(false);
                }
                catch (WebSocketException)
                {
                    // The peer has been disconnected, and there is no need to let cleanup exceptions affect the service.
                }
            }
        }
    }

    /// <summary>
    /// The minimum log level required by the parsing client.
    /// </summary>
    /// <param name="value">Query parameter value. </param>
    /// <param name="minimumLevel">The lowest log level after parsing. </param>
    /// <returns>Whether the parameter is legal. </returns>
    private static bool TryParseMinimumLevel(string? value, out LogEventLevel minimumLevel)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            minimumLevel = LogEventLevel.Information;
            return true;
        }

        return Enum.TryParse(value, ignoreCase: true, out minimumLevel)
               && Enum.IsDefined(minimumLevel);
    }

    /// <summary>
    /// Send historical snapshots first, and then continuously send real-time logs and discard notifications.
    /// </summary>
    /// <param name="socket">Client WebSocket. </param>
    /// <param name="subscription">Log subscription. </param>
    /// <param name="cancellationToken">Connection cancellation token. </param>
    private static async Task SendLogsAsync(
        WebSocket socket,
        ExternalLogSubscription subscription,
        CancellationToken cancellationToken)
    {
        foreach (var logEvent in subscription.Snapshot)
        {
            await SendJsonAsync(socket, logEvent, cancellationToken).ConfigureAwait(false);
        }

        await foreach (var logEvent in subscription.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            var droppedCount = subscription.TakeDroppedCount();
            if (droppedCount > 0)
            {
                await SendJsonAsync(
                    socket,
                    new ExternalLogDroppedDto { Count = droppedCount },
                    cancellationToken).ConfigureAwait(false);
            }

            await SendJsonAsync(socket, logEvent, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Continuously receive and ignore client data, only handle closing frames and disconnected status.
    /// </summary>
    /// <param name="socket">Client WebSocket. </param>
    /// <param name="cancellationToken">Connection cancellation token. </param>
    private static async Task ReceiveUntilCloseAsync(WebSocket socket, CancellationToken cancellationToken)
    {
        var buffer = new byte[1024];
        while (!cancellationToken.IsCancellationRequested && socket.State == WebSocketState.Open)
        {
            var result = await socket.ReceiveAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return;
            }
        }
    }

    /// <summary>
    /// Serializes the object into a complete UTF-8 WebSocket text message.
    /// </summary>
    /// <param name="socket">Client WebSocket. </param>
    /// <param name="value">Object to be sent. </param>
    /// <param name="cancellationToken">Connection cancellation token. </param>
    private static Task SendJsonAsync<T>(WebSocket socket, T value, CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(value, JsonOptions);
        return socket.SendAsync(payload, WebSocketMessageType.Text, endOfMessage: true, cancellationToken);
    }

    /// <summary>
    /// Ignore expected cancellation and WebSocket disconnect exceptions at the end of the connection.
    /// </summary>
    /// <param name="task">Connect the sending and receiving tasks. </param>
    private static async Task AwaitConnectionTaskAsync(Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is OperationCanceledException or WebSocketException)
        {
            // The disconnection of the client or the stop of the application is considered a normal end of the connection.
        }
    }
}
