using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using BetterGenshinImpact.GameTask.SoloTask.Execution;

namespace BetterGenshinImpact.Service.Instance.MessageHandlers;

/// <summary>
/// Responsible for distributing and processing instance IPC requests in JSON format.
/// Connection establishment, reconnection and closing are still orchestrated by <see cref="InstanceService"/>. This class only handles message semantics.
/// </summary>
internal sealed class InstanceRequestHandler
{
    private static readonly TimeSpan ForwardRequestTimeout = TimeSpan.FromSeconds(5);

    private readonly InstanceContext _context;
    private readonly InstanceMessageState _state;
    private readonly RelativeMouseMessageHandler _relativeMouseMessageHandler;
    private readonly Action<string[]> _enqueueActivation;
    private readonly Action<WebViewMessage> _dispatchWebViewMessage;
    /// <summary>
    /// Independent task execution coordinator for the current process.
    /// </summary>
    private readonly SoloTaskExecutionService _soloTaskExecutionService;
    /// <summary>
    /// The root instance receives the cache update entry after the child instance status is reported.
    /// </summary>
    private readonly Action<InstanceConnection, SoloTaskStatusSnapshot> _receiveSoloTaskStatus;
    /// <summary>
    /// When the sub-instance connection set changes, the upper-layer service is notified to refresh the public status.
    /// </summary>
    private readonly Action _connectedInstancesChanged;
    /// <summary>
    /// pulonia.run.* Processor that sends requests in one step.
    /// </summary>
    private readonly PuloniaRunMessageHandler _puloniaRunMessageHandler;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<Guid, InstanceIpcEnvelope> _activationResponses = new();

    internal InstanceRequestHandler(
        InstanceContext context,
        InstanceMessageState state,
        RelativeMouseMessageHandler relativeMouseMessageHandler,
        Action<string[]> enqueueActivation,
        Action<WebViewMessage> dispatchWebViewMessage,
        SoloTaskExecutionService soloTaskExecutionService,
        Action<InstanceConnection, SoloTaskStatusSnapshot> receiveSoloTaskStatus,
        Action connectedInstancesChanged,
        PuloniaRunMessageHandler puloniaRunMessageHandler,
        ILogger logger)
    {
        _puloniaRunMessageHandler = puloniaRunMessageHandler;
        _context = context;
        _state = state;
        _relativeMouseMessageHandler = relativeMouseMessageHandler;
        _enqueueActivation = enqueueActivation;
        _dispatchWebViewMessage = dispatchWebViewMessage;
        _soloTaskExecutionService = soloTaskExecutionService;
        _receiveSoloTaskStatus = receiveSoloTaskStatus;
        _connectedInstancesChanged = connectedInstancesChanged;
        _logger = logger;
    }

    /// <summary>
    /// Route the request to the corresponding processing method and convert expected request errors into failure responses.
    /// </summary>
    internal async Task<InstanceIpcEnvelope?> HandleAsync(
        InstanceConnection connection,
        InstanceIpcEnvelope request,
        CancellationToken cancellationToken)
    {
        try
        {
            return request.Operation switch
            {
                InstanceOperations.Ping => InstanceIpcEnvelope.Response(
                    request,
                    _context.ToEndpoint()),
                InstanceOperations.ConnectionOpen =>
                    await HandleConnectionOpenAsync(
                        connection,
                        request,
                        cancellationToken).ConfigureAwait(false),
                InstanceOperations.ActivationDispatch => HandleActivationDispatch(
                    connection,
                    request),
                InstanceOperations.ApplicationShutdown => HandleApplicationShutdown(
                    connection,
                    request),
                InstanceOperations.RelativeMouseSubscribe =>
                    _relativeMouseMessageHandler.HandleSubscribe(connection, request),
                InstanceOperations.RelativeMouseUnsubscribe =>
                    _relativeMouseMessageHandler.HandleUnsubscribe(connection, request),
                InstanceOperations.WebViewList => HandleWebViewList(connection, request),
                InstanceOperations.WebViewSend =>
                    await HandleWebViewSendAsync(
                        connection,
                        request,
                        cancellationToken).ConfigureAwait(false),
                InstanceOperations.WebViewMessage => HandleWebViewMessage(connection, request),
                InstanceOperations.TaskStart => await HandleTaskStartAsync(
                    connection,
                    request).ConfigureAwait(false),
                InstanceOperations.TaskStop => await HandleTaskStopAsync(
                    connection,
                    request).ConfigureAwait(false),
                InstanceOperations.TaskStatusGet => HandleTaskStatusGet(connection, request),
                InstanceOperations.TaskStatusChanged => HandleTaskStatusChanged(connection, request),
                // When processing submit, the sub-instance must fix the snapshot and join the queue before responding. During this period, the receiving loop of this connection waits;
                // The running status report is sent in the background, does not depend on this response, and does not wait for each other.
                InstanceOperations.PuloniaRunSubmit =>
                    await _puloniaRunMessageHandler.HandleSubmitAsync(
                        connection.RemoteEndpoint,
                        request,
                        cancellationToken).ConfigureAwait(false),
                InstanceOperations.PuloniaRunCancel =>
                    await _puloniaRunMessageHandler.HandleCancelAsync(
                        connection.RemoteEndpoint,
                        request,
                        cancellationToken).ConfigureAwait(false),
                InstanceOperations.PuloniaRunChanged =>
                    _puloniaRunMessageHandler.HandleChanged(connection.RemoteEndpoint, request),
                _ => InstanceIpcEnvelope.Failure(
                    request,
                    "unsupported_operation",
                    $"Unsupported instance IPC operations: {request.Operation}")
            };

            // Multi-instance independent tasks start, stop and return status through task.* operations;
            // Long-running tasks will not block this IPC request, and the completion status is synchronized by subsequent status messages.
        }
        catch (Exception exception) when (exception is ArgumentException
                                          or InvalidOperationException
                                          or IOException
                                          or TimeoutException
                                          or JsonException)
        {
            _logger.LogWarning(exception, "Failed to handle instance IPC request: {Operation}", request.Operation);
            return InstanceIpcEnvelope.Failure(
                request,
                "invalid_request",
                exception.GetBaseException().Message);
        }
    }

    /// <summary>
    /// Activation messages are deduplicated based on RequestId to avoid pipeline retries causing the main window to be activated repeatedly.
    /// </summary>
    private InstanceIpcEnvelope HandleActivationDispatch(
        InstanceConnection connection,
        InstanceIpcEnvelope request)
    {
        if (_context.InstanceType == BetterGiInstanceType.Primary
            || connection.RemoteEndpoint?.InstanceType != BetterGiInstanceType.Primary)
        {
            throw new InvalidOperationException("Only the root instance can distribute activation messages to BetterGI clients.");
        }

        if (_activationResponses.TryGetValue(request.RequestId, out var cachedResponse))
        {
            return cachedResponse;
        }

        var activation =
            request.Data?.ToObject<ActivationDispatchRequest>(InstanceIpcProtocol.Serializer)
            ?? throw new ArgumentException("The activation request is missing command line parameters.");
        _enqueueActivation(activation.Arguments);
        return CacheActivationResponse(
            request.RequestId,
            InstanceIpcEnvelope.Response(request));
    }

    /// <summary>
    /// After verifying that the request came from the root instance, schedule the current child instance to exit after the response is written back.
    /// </summary>
    private InstanceIpcEnvelope HandleApplicationShutdown(
        InstanceConnection connection,
        InstanceIpcEnvelope request)
    {
        if (_context.InstanceType == BetterGiInstanceType.Primary
            || connection.RemoteEndpoint?.InstanceType != BetterGiInstanceType.Primary)
        {
            throw new InvalidOperationException("Only the root instance can request the shutdown of BetterGI child instances.");
        }

        return InstanceIpcEnvelope.Response(request);
    }

    /// <summary>
    /// After verifying the sub-instance identity and startup record, register the current connection as a valid sub-connection.
    /// v2 no longer verifies the parent instance ID or startup record, instead using the real PID and Session of the root pipe client.
    /// </summary>
    private async Task<InstanceIpcEnvelope> HandleConnectionOpenAsync(
        InstanceConnection connection,
        InstanceIpcEnvelope request,
        CancellationToken cancellationToken)
    {
        if (_context.InstanceType != BetterGiInstanceType.Primary)
        {
            throw new InvalidOperationException("Only the root instance can accept client connection registrations.");
        }
        if (connection.RemoteEndpoint is not null)
        {
            throw new InvalidOperationException("The current pipeline connection has been registered.");
        }
        if (connection.ClientProcessId is not { } processId
            || connection.ClientSessionId is not { } sessionId)
        {
            throw new InvalidOperationException("Unable to obtain process or session information for the named pipe client.");
        }

        var open =
            request.Data?.ToObject<ConnectionOpenRequest>(InstanceIpcProtocol.Serializer)
            ?? throw new ArgumentException("The connection registration request is missing data.");
        if (open.RequestedType == BetterGiInstanceType.WebView)
        {
            // The instance name is only used for identification and display and is not judged here: mutual exclusion with the same name is guaranteed by the instance name mutex.
            // The old connection may not have been cleared when the application is restarted, and new processes may be mistakenly rejected here.
            var instanceName = WebViewInstanceStore.TryNormalizeName(open.InstanceName, out var normalizedName, out _)
                ? normalizedName
                : null;
            var endpoint = CreateEndpoint(
                BetterGiInstanceType.WebView,
                processId,
                sessionId,
                instanceName);
            connection.RemoteEndpoint = endpoint;
            RegisteredInstanceConnection? replaced = null;
            lock (_state.RegistrationLock)
            {
                if (_state.WebViewConnectionsByProcessId.TryGetValue(
                        processId,
                        out var existing)
                    && !ReferenceEquals(existing.Connection, connection))
                {
                    replaced = existing;
                }
                _state.WebViewConnectionsByProcessId[processId] =
                    new RegisteredInstanceConnection(endpoint, connection);
            }
            if (replaced is not null)
            {
                _ = replaced.Connection.DisposeAsync().AsTask();
            }

            _logger.LogInformation(
                "WebView connected root instance: Name {InstanceName}, Process {ProcessId}, Session {SessionId}",
                instanceName ?? "(none)",
                processId,
                sessionId);
            _connectedInstancesChanged();
            return CreateOpenResponse(
                request,
                ConnectionOpenDisposition.Accepted,
                BetterGiInstanceType.WebView);
        }

        if (open.RequestedType == BetterGiInstanceType.ChildSession
            && sessionId == _context.WindowsSessionId)
        {
            throw new InvalidOperationException(
                "ChildSession cannot be in the same Windows Session as the root instance.");
        }

        if (sessionId == _context.WindowsSessionId)
        {
            if (_activationResponses.TryGetValue(request.RequestId, out var cachedResponse))
            {
                return cachedResponse;
            }

            _enqueueActivation(open.Arguments);
            return CacheActivationResponse(
                request.RequestId,
                CreateOpenResponse(
                    request,
                    ConnectionOpenDisposition.ActivationForwarded,
                    BetterGiInstanceType.Primary));
        }

        RegisteredInstanceConnection? duplicate;
        RegisteredInstanceConnection? replacedConnection = null;
        var childEndpoint = CreateEndpoint(
            BetterGiInstanceType.ChildSession,
            processId,
            sessionId);
        lock (_state.RegistrationLock)
        {
            _state.BetterGiConnectionsBySession.TryGetValue(sessionId, out duplicate);
            var canReplace = duplicate is null
                             || duplicate.Endpoint.ProcessId == processId
                             || open.RestartFromProcessId == duplicate.Endpoint.ProcessId;
            if (canReplace)
            {
                if (duplicate is not null
                    && !ReferenceEquals(duplicate.Connection, connection))
                {
                    replacedConnection = duplicate;
                }
                connection.RemoteEndpoint = childEndpoint;
                _state.BetterGiConnectionsBySession[sessionId] =
                    new RegisteredInstanceConnection(childEndpoint, connection);
                duplicate = null;
            }
        }

        if (duplicate is not null)
        {
            if (_activationResponses.TryGetValue(request.RequestId, out var cachedResponse))
            {
                return cachedResponse;
            }

            try
            {
                var activationResponse = await duplicate.Connection.SendRequestAsync(
                    InstanceOperations.ActivationDispatch,
                    new ActivationDispatchRequest { Arguments = open.Arguments },
                    ForwardRequestTimeout,
                    cancellationToken).ConfigureAwait(false);
                EnsureSuccessfulResponse(activationResponse);
                return CacheActivationResponse(
                    request.RequestId,
                    CreateOpenResponse(
                        request,
                        ConnectionOpenDisposition.ActivationForwarded,
                        BetterGiInstanceType.ChildSession));
            }
            catch (Exception exception) when (exception is IOException
                                              or TimeoutException
                                              or OperationCanceledException)
            {
                _logger.LogDebug(
                    exception,
                    "Existing BetterGI forward activation to Session {SessionId} failed, accepting new connections instead",
                    sessionId);
                lock (_state.RegistrationLock)
                {
                    if (_state.BetterGiConnectionsBySession.TryGetValue(
                            sessionId,
                            out var current)
                        && ReferenceEquals(current.Connection, duplicate.Connection))
                    {
                        connection.RemoteEndpoint = childEndpoint;
                        _state.BetterGiConnectionsBySession[sessionId] =
                            new RegisteredInstanceConnection(childEndpoint, connection);
                        replacedConnection = duplicate;
                    }
                    else
                    {
                        throw new InvalidOperationException(
                            $"The BetterGI connection for Session {sessionId} has changed.");
                    }
                }
            }
        }

        if (replacedConnection is not null)
        {
            _ = replacedConnection.Connection.DisposeAsync().AsTask();
        }

        _logger.LogInformation(
            "Desktop clone BetterGI is connected to the root instance: Process {ProcessId}, Session {SessionId}",
            processId,
            sessionId);
        _connectedInstancesChanged();
        return CreateOpenResponse(
            request,
            ConnectionOpenDisposition.Accepted,
            BetterGiInstanceType.ChildSession);
    }

    private InstanceIpcEnvelope HandleWebViewList(
        InstanceConnection connection,
        InstanceIpcEnvelope request)
    {
        var requester = RequireRegisteredEndpoint(connection);
        if (requester.InstanceType == BetterGiInstanceType.WebView)
        {
            throw new InvalidOperationException("WebView cannot enumerate other WebViews.");
        }

        var endpoints = _state.WebViewConnectionsByProcessId.Values
            .Where(x => requester.InstanceType == BetterGiInstanceType.Primary
                        || x.Endpoint.WindowsSessionId == requester.WindowsSessionId)
            .Select(x => x.Endpoint)
            .OrderBy(x => x.InstanceName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.ProcessId)
            .ToArray();
        return InstanceIpcEnvelope.Response(
            request,
            new WebViewListResponse { Endpoints = endpoints });
    }

    private async Task<InstanceIpcEnvelope> HandleWebViewSendAsync(
        InstanceConnection connection,
        InstanceIpcEnvelope request,
        CancellationToken cancellationToken)
    {
        var requester = RequireRegisteredEndpoint(connection);
        if (requester.InstanceType == BetterGiInstanceType.WebView)
        {
            throw new InvalidOperationException("WebView cannot forward messages to other WebViews through the root instance.");
        }

        var send = request.Data?.ToObject<WebViewSendRequest>(InstanceIpcProtocol.Serializer)
                   ?? throw new ArgumentException("WebView forward request is missing data.");
        if (string.IsNullOrWhiteSpace(send.Operation))
        {
            throw new ArgumentException("WebView forward request is missing an operation name.");
        }
        if (!_state.WebViewConnectionsByProcessId.TryGetValue(
                send.TargetProcessId,
                out var target))
        {
            throw new InvalidOperationException(
                $"WebView process {send.TargetProcessId} is currently offline.");
        }
        if (requester.InstanceType == BetterGiInstanceType.ChildSession
            && target.Endpoint.WindowsSessionId != requester.WindowsSessionId)
        {
            throw new InvalidOperationException("Desktop clones cannot access WebViews in other Sessions.");
        }

        var targetResponse = await target.Connection.SendRequestAsync(
            InstanceOperations.WebViewMessage,
            new WebViewMessage
            {
                SourceProcessId = requester.ProcessId,
                Operation = send.Operation,
                Data = send.Data
            },
            ForwardRequestTimeout,
            cancellationToken).ConfigureAwait(false);
        EnsureSuccessfulResponse(targetResponse);
        return InstanceIpcEnvelope.Response(request);
    }

    private InstanceIpcEnvelope HandleWebViewMessage(
        InstanceConnection connection,
        InstanceIpcEnvelope request)
    {
        if (_context.InstanceType != BetterGiInstanceType.WebView
            || connection.RemoteEndpoint?.InstanceType != BetterGiInstanceType.Primary)
        {
            throw new InvalidOperationException("Only the root instance can dispatch messages to the WebView.");
        }

        var message = request.Data?.ToObject<WebViewMessage>(InstanceIpcProtocol.Serializer)
                      ?? throw new ArgumentException("WebView message is missing data.");
        _dispatchWebViewMessage(message);
        return InstanceIpcEnvelope.Response(request);
    }

    /// <summary>
    /// Verify the identity of the root instance and accept an independent task start request without blocking IPC.
    /// </summary>
    private async Task<InstanceIpcEnvelope> HandleTaskStartAsync(
        InstanceConnection connection,
        InstanceIpcEnvelope request)
    {
        RequireTaskCommandFromRoot(connection);
        var startRequest = request.Data?.ToObject<SoloTaskStartRequest>(InstanceIpcProtocol.Serializer)
                           ?? throw new ArgumentException("Standalone task launch request is missing data.");
        var response = await _soloTaskExecutionService.StartAsync(startRequest).ConfigureAwait(false);
        return InstanceIpcEnvelope.Response(request, response);
    }

    /// <summary>
    /// Verify the identity of the root instance and stop running independent tasks with matching identities.
    /// </summary>
    private async Task<InstanceIpcEnvelope> HandleTaskStopAsync(
        InstanceConnection connection,
        InstanceIpcEnvelope request)
    {
        RequireTaskCommandFromRoot(connection);
        var stopRequest = request.Data?.ToObject<SoloTaskStopRequest>(InstanceIpcProtocol.Serializer)
                          ?? throw new ArgumentException("Standalone task stop request is missing data.");
        var response = await _soloTaskExecutionService.StopAsync(stopRequest).ConfigureAwait(false);
        return InstanceIpcEnvelope.Response(request, response);
    }

    /// <summary>
    /// Returns the current independent task status of the sub-instance for the root instance to connect or correct the cache after timeout.
    /// </summary>
    private InstanceIpcEnvelope HandleTaskStatusGet(
        InstanceConnection connection,
        InstanceIpcEnvelope request)
    {
        RequireTaskCommandFromRoot(connection);
        return InstanceIpcEnvelope.Response(request, _soloTaskExecutionService.GetStatus());
    }

    /// <summary>
    /// The root instance receives independent task status proactively reported by registered child instances.
    /// </summary>
    private InstanceIpcEnvelope HandleTaskStatusChanged(
        InstanceConnection connection,
        InstanceIpcEnvelope request)
    {
        if (_context.InstanceType != BetterGiInstanceType.Primary)
        {
            throw new InvalidOperationException("Only the root instance can receive child instance task status.");
        }

        _ = RequireRegisteredEndpoint(connection);
        var status = request.Data?.ToObject<SoloTaskStatusSnapshot>(InstanceIpcProtocol.Serializer)
                     ?? throw new ArgumentException("Standalone task status message is missing data.");
        _receiveSoloTaskStatus(connection, status);
        return InstanceIpcEnvelope.Response(request);
    }

    /// <summary>
    /// Verify that task.* control requests are only sent by the root instance to child instances.
    /// </summary>
    private void RequireTaskCommandFromRoot(InstanceConnection connection)
    {
        if (_context.InstanceType == BetterGiInstanceType.Primary
            || connection.RemoteEndpoint?.InstanceType != BetterGiInstanceType.Primary)
        {
            throw new InvalidOperationException("Only the root instance can control independent tasks in BetterGI child instances.");
        }
    }

    private InstanceIpcEnvelope CreateOpenResponse(
        InstanceIpcEnvelope request,
        ConnectionOpenDisposition disposition,
        BetterGiInstanceType assignedType)
    {
        return InstanceIpcEnvelope.Response(
            request,
            new ConnectionOpenResponse
            {
                Disposition = disposition,
                AssignedType = assignedType,
                RootProcessId = _context.ProcessId,
                RootSessionId = _context.WindowsSessionId
            });
    }

    private static InstanceEndpoint CreateEndpoint(
        BetterGiInstanceType instanceType,
        int processId,
        int sessionId,
        string? instanceName = null)
    {
        var startedAt = DateTimeOffset.UtcNow;
        try
        {
            using var process = Process.GetProcessById(processId);
            startedAt = new DateTimeOffset(process.StartTime.ToUniversalTime());
        }
        catch (Exception exception) when (exception is ArgumentException
                                          or InvalidOperationException
                                          or System.ComponentModel.Win32Exception)
        {
            // The connection has proven that the process exists; failure to read the startup time does not affect connection registration.
        }

        return new InstanceEndpoint
        {
            InstanceType = instanceType,
            ProcessId = processId,
            WindowsSessionId = sessionId,
            StartedAt = startedAt,
            InstanceName = instanceName
        };
    }

    private static InstanceEndpoint RequireRegisteredEndpoint(InstanceConnection connection)
    {
        return connection.RemoteEndpoint
               ?? throw new InvalidOperationException("The current pipeline connection has not been registered yet.");
    }

    private InstanceIpcEnvelope CacheActivationResponse(
        Guid requestId,
        InstanceIpcEnvelope response)
    {
        _activationResponses.TryAdd(requestId, response);
        if (_activationResponses.Count > 512)
        {
            _activationResponses.Clear();
            _activationResponses.TryAdd(requestId, response);
        }
        return response;
    }

    private static void EnsureSuccessfulResponse(InstanceIpcEnvelope response)
    {
        if (response.Success == true)
        {
            return;
        }

        throw new InvalidOperationException(
            response.ErrorMessage ?? response.ErrorCode ?? "Instance IPC request failed.");
    }
}
