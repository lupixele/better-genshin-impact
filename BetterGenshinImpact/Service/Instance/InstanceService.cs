using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using BetterGenshinImpact.Core.Monitor;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.SoloTask.Execution;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Pulonia.Remote;
using BetterGenshinImpact.Service.Instance.MessageHandlers;
using BetterGenshinImpact.Service.Interface;
using BetterGenshinImpact.ViewModel.Pages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Service.Instance;

public sealed class InstanceService : IHostedService, IAsyncDisposable, IPuloniaRunTransport
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(5);
    /// <summary>
    /// The upper limit of waiting for the sub-instance to accept one-step delivery: the sub-instance must read the plan, fixed snapshot (including resource fingerprint) and merge it into the queue before responding, which is slower than ordinary requests.
    /// </summary>
    private static readonly TimeSpan PuloniaSubmitTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(1);

    private readonly InstanceBootstrap _bootstrap;
    private readonly ILogger<InstanceService> _logger;
    private readonly InstanceMessageState _messageState = new();
    private readonly InstanceRequestHandler _requestHandler;
    private readonly RelativeMouseMessageHandler _relativeMouseMessageHandler;
    /// <summary>
    /// The running status and start-stop entry of the independent task of the current process.
    /// </summary>
    private readonly SoloTaskExecutionService _soloTaskExecutionService;
    /// <summary>
    /// The root instance caches the online sub-instance independent task status, and the key is the sub-instance process ID.
    /// </summary>
    private readonly ConcurrentDictionary<int, SoloTaskStatusSnapshot> _remoteSoloTaskStatuses = new();
    private readonly CancellationTokenSource _lifetimeCancellationTokenSource = new();
    private readonly ConcurrentQueue<string[]> _pendingActivations = new();
    private readonly object _activationLock = new();
    private readonly object _rootConnectionLock = new();

    private Task? _acceptLoopTask;
    private Task? _rootConnectionLoopTask;
    private InstanceConnection? _rootConnection;
    private bool _applicationReady;
    private int _stopStarted;

    public InstanceService(
        InstanceBootstrap bootstrap,
        IServiceProvider serviceProvider,
        RawInputMonitor rawInputMonitor,
        IConfigService configService,
        SoloTaskExecutionService soloTaskExecutionService,
        ILogger<InstanceService> logger)
    {
        _bootstrap = bootstrap;
        _logger = logger;
        _soloTaskExecutionService = soloTaskExecutionService;
        _soloTaskExecutionService.StatusChanged += OnLocalSoloTaskStatusChanged;
        _relativeMouseMessageHandler = new RelativeMouseMessageHandler(
            Context,
            serviceProvider,
            rawInputMonitor,
            IsRootConnection,
            logger);
        if (Context.InstanceType == BetterGiInstanceType.Primary)
        {
            _relativeMouseMessageHandler.SetGameMouseModeEnabled(
                configService.Get().ChildSessionConfig.GameMouseModeEnabled);
        }
        // The sub-instance host and main instance client delivered by Pulonia in one step depend on the Pulonia service. They are obtained from the container only when a request is received, avoiding cyclic dependencies during the construction period.
        var puloniaRunMessageHandler = new PuloniaRunMessageHandler(
            Context,
            serviceProvider.GetRequiredService<PuloniaRunDispatchHost>,
            serviceProvider.GetRequiredService<PuloniaRunDispatcher>);
        _requestHandler = new InstanceRequestHandler(
            Context,
            _messageState,
            _relativeMouseMessageHandler,
            EnqueueActivation,
            DispatchWebViewMessage,
            _soloTaskExecutionService,
            ReceiveSoloTaskStatus,
            NotifyConnectedInstancesChanged,
            puloniaRunMessageHandler,
            logger);
    }

    /// <inheritdoc />
    public event Action<InstanceEndpoint>? ChildInstanceDisconnected;

    /// <inheritdoc />
    public event Action? RootConnected;

    /// <inheritdoc />
    async Task<PuloniaRunSubmitResponse> IPuloniaRunTransport.SubmitRunAsync(InstanceEndpoint target,
        PuloniaRunSubmitRequest request, CancellationToken ct)
    {
        InstanceIpcEnvelope response;
        try
        {
            response = await SendPuloniaRequestToChildAsync(target, InstanceOperations.PuloniaRunSubmit, request,
                PuloniaSubmitTimeout, ct).ConfigureAwait(false);
        }
        catch (TimeoutException exception)
        {
            // The child instance may still accept the operation later, and its status report will let the main instance know again
            throw new InvalidOperationException(
                $"The child instance has not responded for {PuloniaSubmitTimeout.TotalSeconds:0} seconds; if it then starts running, the status will be displayed here.", exception);
        }
        return response.Data?.ToObject<PuloniaRunSubmitResponse>(InstanceIpcProtocol.Serializer)
               ?? throw new InvalidDataException("The delivery result returned by the sub-instance is empty.");
    }

    /// <inheritdoc />
    async Task IPuloniaRunTransport.CancelRunAsync(InstanceEndpoint target, PuloniaRunCancelRequest request,
        CancellationToken ct)
        => await SendPuloniaRequestToChildAsync(target, InstanceOperations.PuloniaRunCancel, request, RequestTimeout, ct)
            .ConfigureAwait(false);

    /// <inheritdoc />
    async Task IPuloniaRunTransport.ReportRunChangedAsync(PuloniaRunChangedReport report, CancellationToken ct)
    {
        var response = await GetRequiredRootConnection().SendRequestAsync(
            InstanceOperations.PuloniaRunChanged,
            report,
            RequestTimeout,
            ct).ConfigureAwait(false);
        EnsureSuccessfulResponse(response);
    }

    /// <summary>
    /// The master instance sends a Pulonia one-step delivery request to the specified sub-instance and verifies that the response is successful.
    /// </summary>
    /// <param name="endpoint">Online sub-instance</param>
    /// <param name="operation">Operation name</param>
    /// <param name="data">Request data</param>
    /// <param name="timeout">The upper limit of waiting response</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>Successful response envelope</returns>
    /// <exception cref="InvalidOperationException"> is not currently the master instance, the target is not online, or the target is rejected </exception>
    private async Task<InstanceIpcEnvelope> SendPuloniaRequestToChildAsync(InstanceEndpoint endpoint, string operation,
        object data, TimeSpan timeout, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        if (!Context.IsRoot)
        {
            throw new InvalidOperationException("Only the master instance can deliver Pulonia operations to sub-instances.");
        }

        // Re-resolve currently valid connections by endpoint; old endpoints no longer match after child instance restarts
        var target = GetRequiredChildConnection(endpoint);
        var response = await target.Connection.SendRequestAsync(operation, data, timeout, ct)
            .ConfigureAwait(false);
        EnsureSuccessfulResponse(response);
        return response;
    }

    /// <summary>
    /// Security notification sub-instance disconnection, subscriber exception does not affect connection cleanup
    /// </summary>
    /// <param name="endpoint">Endpoint </param> when the disconnected child instance is registered
    private void RaiseChildInstanceDisconnected(InstanceEndpoint endpoint)
    {
        try
        {
            ChildInstanceDisconnected?.Invoke(endpoint);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Notify child instance of failure to disconnect");
        }
    }

    /// <summary>
    /// The security notification has been registered to the root instance, and subscriber exceptions will not affect the connection process.
    /// </summary>
    private void RaiseRootConnected()
    {
        try
        {
            RootConnected?.Invoke();
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Notify the root instance that connection registration failed");
        }
    }

    /// <summary>
    /// Triggered when the collection of online child instances in the main instance changes.
    /// Events may be triggered from the named pipe background thread, and UI subscribers need to switch to the UI thread themselves.
    /// </summary>
    public event EventHandler? ConnectedInstancesChanged;

    /// <summary>
    /// Triggered when the independent task status of this instance or any of its online sub-instances changes.
    /// </summary>
    public event EventHandler? SoloTaskStatusesChanged;

    public event EventHandler<WebViewMessageReceivedEventArgs>? WebViewMessageReceived;

    public InstanceContext Context => _bootstrap.Context;

    public bool IsGameMouseModeEnabled =>
        _relativeMouseMessageHandler.IsGameMouseModeEnabled;

    public void SetGameMouseModeEnabled(bool enabled)
    {
        _relativeMouseMessageHandler.SetGameMouseModeEnabled(enabled);
    }

    /// <summary>
    /// Returns the list of instances allowed to be managed by the current interface. Only the master instance will list online child instances.
    /// </summary>
    public InstanceEndpoint[] GetSoloTaskTargets()
    {
        if (!Context.IsRoot)
        {
            return [Context.ToEndpoint()];
        }

        return [Context.ToEndpoint(), .. GetConnectedChildInstances()];
    }

    /// <summary>
    /// Returns the latest independent task status of the specified instance synchronized to this process.
    /// </summary>
    public SoloTaskStatusSnapshot GetSoloTaskStatus(InstanceEndpoint endpoint)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        if (IsCurrentInstance(endpoint))
        {
            return _soloTaskExecutionService.GetStatus();
        }

        return _remoteSoloTaskStatuses.TryGetValue(endpoint.ProcessId, out var status)
            ? status
            : SoloTaskStatusSnapshot.Idle();
    }

    /// <summary>
    /// Actively query the real independent task status of the specified instance; used to correct the local cache after the request times out.
    /// </summary>
    public async Task<SoloTaskStatusSnapshot> RefreshSoloTaskStatusAsync(
        InstanceEndpoint endpoint,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        if (IsCurrentInstance(endpoint))
        {
            return _soloTaskExecutionService.GetStatus();
        }

        if (!Context.IsRoot)
        {
            throw new InvalidOperationException("Only the master instance can query independent tasks in other instances.");
        }

        var target = GetRequiredChildConnection(endpoint);
        var response = await target.Connection.SendRequestAsync(
            InstanceOperations.TaskStatusGet,
            null,
            RequestTimeout,
            cancellationToken).ConfigureAwait(false);
        EnsureSuccessfulResponse(response);
        var status = response.Data?.ToObject<SoloTaskStatusSnapshot>(InstanceIpcProtocol.Serializer)
                     ?? throw new InvalidDataException("The standalone task status returned by the target instance is empty.");
        UpdateRemoteSoloTaskStatus(endpoint, status);
        return status;
    }

    /// <summary>
    /// Start an independent task on the specified instance; the remote instance only accepts forwarding from the main instance.
    /// </summary>
    public async Task<SoloTaskOperationResponse> StartSoloTaskAsync(
        InstanceEndpoint endpoint,
        SoloTaskStartRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(request);
        if (IsCurrentInstance(endpoint))
        {
            return await _soloTaskExecutionService.StartAsync(request).ConfigureAwait(false);
        }

        if (!Context.IsRoot)
        {
            throw new InvalidOperationException("Only the master instance can control independent tasks in other instances.");
        }

        var target = GetRequiredChildConnection(endpoint);
        var response = await target.Connection.SendRequestAsync(
            InstanceOperations.TaskStart,
            request,
            RequestTimeout,
            cancellationToken).ConfigureAwait(false);
        EnsureSuccessfulResponse(response);
        var operation = response.Data?.ToObject<SoloTaskOperationResponse>(InstanceIpcProtocol.Serializer)
                        ?? throw new InvalidDataException("The independent task startup result returned by the target instance is empty.");
        UpdateRemoteSoloTaskStatus(endpoint, operation.Status);
        return operation;
    }

    /// <summary>
    /// Stops independent tasks with matching IDs from running on the specified instance.
    /// </summary>
    public async Task<SoloTaskOperationResponse> StopSoloTaskAsync(
        InstanceEndpoint endpoint,
        Guid runId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        var request = new SoloTaskStopRequest { RunId = runId };
        if (IsCurrentInstance(endpoint))
        {
            return await _soloTaskExecutionService.StopAsync(request).ConfigureAwait(false);
        }

        if (!Context.IsRoot)
        {
            throw new InvalidOperationException("Only the master instance can control independent tasks in other instances.");
        }

        var target = GetRequiredChildConnection(endpoint);
        var response = await target.Connection.SendRequestAsync(
            InstanceOperations.TaskStop,
            request,
            RequestTimeout,
            cancellationToken).ConfigureAwait(false);
        EnsureSuccessfulResponse(response);
        var operation = response.Data?.ToObject<SoloTaskOperationResponse>(InstanceIpcProtocol.Serializer)
                        ?? throw new InvalidDataException("The independent task stop result returned by the target instance is empty.");
        UpdateRemoteSoloTaskStatus(endpoint, operation.Status);
        return operation;
    }

    /// <summary>
    /// Obtain a snapshot of the online sub-instance of the main instance that has completed IPC registration.
    /// Desktop clones are displayed first, and Yuanshen instances are sorted by name.
    /// </summary>
    public InstanceEndpoint[] GetConnectedChildInstances()
    {
        if (Context.InstanceType != BetterGiInstanceType.Primary)
        {
            return [];
        }

        lock (_messageState.RegistrationLock)
        {
            return OrderConnectedChildInstances(
                _messageState.BetterGiConnectionsBySession.Values
                    .Concat(_messageState.WebViewConnectionsByProcessId.Values)
                    .Select(x => x.Endpoint));
        }
    }

    /// <summary>
    /// Check that the master instance is still connected to the WebView2 web version instance.
    /// </summary>
    public bool HasConnectedWebViewInstance()
    {
        return GetConnectedChildInstances()
            .Any(endpoint => endpoint.InstanceType == BetterGiInstanceType.WebView);
    }

    /// <summary>
    /// Requests the specified sub-instance currently connected to the main instance to display and activate its own main window.
    /// </summary>
    /// <param name="endpoint">An online sub-instance that requires activation. </param>
    /// <param name="cancellationToken">Cancel token waiting for IPC response. </param>
    public async Task ActivateChildInstanceAsync(
        InstanceEndpoint endpoint,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        if (Context.InstanceType != BetterGiInstanceType.Primary)
        {
            throw new InvalidOperationException("Only the master instance can activate child instances.");
        }

        var target = GetRequiredChildConnection(endpoint);
        var response = await target.Connection.SendRequestAsync(
            InstanceOperations.ActivationDispatch,
            new ActivationDispatchRequest(),
            RequestTimeout,
            cancellationToken).ConfigureAwait(false);
        EnsureSuccessfulResponse(response);
    }

    /// <summary>
    /// Requests the specified sub-instance currently connected to the main instance to exit normally.
    /// </summary>
    /// <param name="endpoint">Online sub-instances that need to be shut down. </param>
    /// <param name="cancellationToken">Cancel token waiting for IPC response. </param>
    public async Task CloseChildInstanceAsync(
        InstanceEndpoint endpoint,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        if (Context.InstanceType != BetterGiInstanceType.Primary)
        {
            throw new InvalidOperationException("Only the master instance can shut down child instances.");
        }

        var target = GetRequiredChildConnection(endpoint);
        var response = await target.Connection.SendRequestAsync(
            InstanceOperations.ApplicationShutdown,
            null,
            RequestTimeout,
            cancellationToken).ConfigureAwait(false);
        EnsureSuccessfulResponse(response);
    }

    /// <summary>
    /// Generate a stable order for online sub-instances according to title bar display rules.
    /// </summary>
    internal static InstanceEndpoint[] OrderConnectedChildInstances(
        IEnumerable<InstanceEndpoint> endpoints)
    {
        return endpoints
            .OrderBy(endpoint => endpoint.InstanceType == BetterGiInstanceType.ChildSession ? 0 : 1)
            .ThenBy(endpoint => endpoint.InstanceType == BetterGiInstanceType.ChildSession
                ? endpoint.WindowsSessionId.ToString("D10")
                : endpoint.InstanceName ?? string.Empty,
                StringComparer.OrdinalIgnoreCase)
            .ThenBy(endpoint => endpoint.ProcessId)
            .ToArray();
    }

    /// <summary>
    /// Reparse the currently valid connection based on the endpoint identifier to avoid performing operations on old connections that have been replaced.
    /// </summary>
    private RegisteredInstanceConnection GetRequiredChildConnection(InstanceEndpoint endpoint)
    {
        lock (_messageState.RegistrationLock)
        {
            return endpoint.InstanceType switch
            {
                BetterGiInstanceType.ChildSession
                    when _messageState.BetterGiConnectionsBySession.TryGetValue(
                        endpoint.WindowsSessionId,
                        out var child)
                         && child.Endpoint.ProcessId == endpoint.ProcessId => child,
                BetterGiInstanceType.WebView
                    when _messageState.WebViewConnectionsByProcessId.TryGetValue(
                        endpoint.ProcessId,
                        out var webView)
                         && webView.Endpoint.WindowsSessionId == endpoint.WindowsSessionId => webView,
                _ => throw new InvalidOperationException("The target child instance is currently offline.")
            };
        }
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (Context.InstanceType == BetterGiInstanceType.Primary)
        {
            var firstServer = _bootstrap.TakeFirstServer()
                              ?? throw new InvalidOperationException(
                                  "The root instance did not obtain the first named pipe server.");
            _acceptLoopTask = AcceptLoopAsync(
                firstServer,
                _lifetimeCancellationTokenSource.Token);
        }
        else
        {
            _rootConnectionLoopTask = RootConnectionLoopAsync(
                _bootstrap.TakeFirstRootConnection(),
                _lifetimeCancellationTokenSource.Token);
        }

        _logger.LogInformation(
            "Instance IPC v2 started: {InstanceType}, Process {ProcessId}, Session {SessionId}, Root Pipe {PipeName}",
            Context.InstanceType,
            Context.ProcessId,
            Context.WindowsSessionId,
            Context.RootPipeName);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _stopStarted, 1) != 0)
        {
            return;
        }

        _lifetimeCancellationTokenSource.Cancel();
        _relativeMouseMessageHandler.Stop();

        InstanceConnection? rootConnection;
        lock (_rootConnectionLock)
        {
            rootConnection = _rootConnection;
            _rootConnection = null;
        }
        if (rootConnection is not null)
        {
            await rootConnection.DisposeAsync().ConfigureAwait(false);
        }

        var connections = _messageState.BetterGiConnectionsBySession.Values
            .Concat(_messageState.WebViewConnectionsByProcessId.Values)
            .Select(x => x.Connection)
            .Distinct()
            .ToArray();
        foreach (var connection in connections)
        {
            await connection.DisposeAsync().ConfigureAwait(false);
        }

        await AwaitBackgroundTaskAsync(_acceptLoopTask).ConfigureAwait(false);
        await AwaitBackgroundTaskAsync(_rootConnectionLoopTask).ConfigureAwait(false);
    }

    public void MarkApplicationReady()
    {
        var pendingActivations = new List<string[]>();
        lock (_activationLock)
        {
            _applicationReady = true;
            while (_pendingActivations.TryDequeue(out var args))
            {
                pendingActivations.Add(args);
            }
        }

        foreach (var args in pendingActivations)
        {
            DispatchActivation(args);
        }
    }

    public async Task<InstanceEndpoint[]> GetVisibleWebViewsAsync(
        CancellationToken cancellationToken = default)
    {
        if (Context.InstanceType == BetterGiInstanceType.Primary)
        {
            return _messageState.WebViewConnectionsByProcessId.Values
                .Select(x => x.Endpoint)
                .OrderBy(x => x.InstanceName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.ProcessId)
                .ToArray();
        }
        if (Context.InstanceType == BetterGiInstanceType.WebView)
        {
            return [];
        }

        var rootConnection = GetRequiredRootConnection();
        var response = await rootConnection.SendRequestAsync(
            InstanceOperations.WebViewList,
            null,
            RequestTimeout,
            cancellationToken).ConfigureAwait(false);
        EnsureSuccessfulResponse(response);
        return response.Data?.ToObject<WebViewListResponse>(InstanceIpcProtocol.Serializer)
                   ?.Endpoints
               ?? [];
    }

    public async Task SendWebViewMessageAsync(
        int targetProcessId,
        string operation,
        JToken? data = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(operation))
        {
            throw new ArgumentException("WebView action name cannot be empty.", nameof(operation));
        }
        if (Context.InstanceType == BetterGiInstanceType.WebView)
        {
            throw new InvalidOperationException("WebView cannot send messages to other WebViews.");
        }

        if (Context.InstanceType == BetterGiInstanceType.Primary)
        {
            if (!_messageState.WebViewConnectionsByProcessId.TryGetValue(
                    targetProcessId,
                    out var target))
            {
                throw new InvalidOperationException(
                    $"WebView process {targetProcessId} is currently offline.");
            }

            var targetResponse = await target.Connection.SendRequestAsync(
                InstanceOperations.WebViewMessage,
                new WebViewMessage
                {
                    SourceProcessId = Context.ProcessId,
                    Operation = operation,
                    Data = data
                },
                RequestTimeout,
                cancellationToken).ConfigureAwait(false);
            EnsureSuccessfulResponse(targetResponse);
            return;
        }

        var rootConnection = GetRequiredRootConnection();
        var response = await rootConnection.SendRequestAsync(
            InstanceOperations.WebViewSend,
            new WebViewSendRequest
            {
                TargetProcessId = targetProcessId,
                Operation = operation,
                Data = data
            },
            RequestTimeout,
            cancellationToken).ConfigureAwait(false);
        EnsureSuccessfulResponse(response);
    }

    internal async Task<InstanceIpcEnvelope?> HandleRequestAsync(
        InstanceConnection connection,
        InstanceIpcEnvelope request,
        CancellationToken cancellationToken)
    {
        return await _requestHandler.HandleAsync(
            connection,
            request,
            cancellationToken).ConfigureAwait(false);
    }

    internal bool ReceiveRelativeMouseBatch(
        InstanceConnection connection,
        ulong firstSequence,
        IReadOnlyList<RelativeMouseSample> samples)
    {
        return _relativeMouseMessageHandler.HandleBatch(
            connection,
            firstSequence,
            samples);
    }

    internal void ReceiveRelativeMouseResult(
        InstanceConnection connection,
        RelativeMouseResult result)
    {
        _relativeMouseMessageHandler.HandleResult(connection, result);
    }

    private bool IsRootConnection(InstanceConnection connection)
    {
        lock (_rootConnectionLock)
        {
            return ReferenceEquals(_rootConnection, connection);
        }
    }

    internal void ConnectionClosed(InstanceConnection connection)
    {
        var connectedInstancesChanged = false;
        int? disconnectedChildSessionId = null;
        if (Context.InstanceType == BetterGiInstanceType.Primary
            && connection.RemoteEndpoint is { } endpoint)
        {
            lock (_messageState.RegistrationLock)
            {
                if (endpoint.InstanceType == BetterGiInstanceType.ChildSession
                    && _messageState.BetterGiConnectionsBySession.TryGetValue(
                        endpoint.WindowsSessionId,
                        out var child)
                    && ReferenceEquals(child.Connection, connection))
                {
                    _messageState.BetterGiConnectionsBySession.TryRemove(
                        endpoint.WindowsSessionId,
                        out _);
                    disconnectedChildSessionId = endpoint.WindowsSessionId;
                    connectedInstancesChanged = true;
                }
                else if (endpoint.InstanceType == BetterGiInstanceType.WebView
                         && _messageState.WebViewConnectionsByProcessId.TryGetValue(
                             endpoint.ProcessId,
                             out var webView)
                         && ReferenceEquals(webView.Connection, connection))
                {
                    _messageState.WebViewConnectionsByProcessId.TryRemove(
                        endpoint.ProcessId,
                        out _);
                    connectedInstancesChanged = true;
                }
            }

            if (disconnectedChildSessionId is not null)
            {
                _relativeMouseMessageHandler.RemoveTarget(disconnectedChildSessionId.Value);
                _logger.LogInformation(
                    "Desktop clone BetterGI has been disconnected: Process {ProcessId}, Session {SessionId}",
                    endpoint.ProcessId,
                    endpoint.WindowsSessionId);
            }
            else if (connectedInstancesChanged)
            {
                _logger.LogInformation(
                    "WebView disconnected: Process {ProcessId}, Session {SessionId}",
                    endpoint.ProcessId,
                    endpoint.WindowsSessionId);
            }

            if (connectedInstancesChanged)
            {
                _remoteSoloTaskStatuses.TryRemove(endpoint.ProcessId, out _);
                // The Pulonia operations delivered to the sub-instance are executed as usual, and the main instance only displays them as "connection disconnected, status unknown"
                RaiseChildInstanceDisconnected(endpoint);
                NotifyConnectedInstancesChanged();
                NotifySoloTaskStatusesChanged();
            }
        }

        lock (_rootConnectionLock)
        {
            if (ReferenceEquals(_rootConnection, connection))
            {
                _rootConnection = null;
            }
        }

        _ = connection.DisposeAsync().AsTask();
    }

    public async ValueTask DisposeAsync()
    {
        _soloTaskExecutionService.StatusChanged -= OnLocalSoloTaskStatusChanged;
        await StopAsync(CancellationToken.None).ConfigureAwait(false);
        _lifetimeCancellationTokenSource.Dispose();
        _bootstrap.Dispose();
    }

    private async Task AcceptLoopAsync(
        NamedPipeServerStream firstServer,
        CancellationToken cancellationToken)
    {
        NamedPipeServerStream? server = firstServer;
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                server ??= InstancePipeFactory.CreateServer(
                    Context.RootPipeName,
                    firstPipeInstance: false);
                try
                {
                    await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                var connection = new InstanceConnection(server, this, _logger);
                server = null;
                connection.Start(cancellationToken);
                _ = ObserveAcceptedConnectionAsync(connection);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                _logger.LogError(exception, "Root instance named pipe listener terminated abnormally");
            }
        }
        finally
        {
            server?.Dispose();
        }
    }

    private static async Task ObserveAcceptedConnectionAsync(InstanceConnection connection)
    {
        await connection.Completion.ConfigureAwait(false);
    }

    private async Task RootConnectionLoopAsync(
        InitialRootConnection? initialRootConnection,
        CancellationToken cancellationToken)
    {
        var pendingInitialConnection = initialRootConnection;
        var includeActivationArguments = pendingInitialConnection is null;
        var restartFromProcessId = CommandLineOptions.Instance.RestartFromProcessId;

        while (!cancellationToken.IsCancellationRequested)
        {
            InstanceConnection? connection = null;
            try
            {
                ConnectionOpenResponse openResponse;
                if (pendingInitialConnection is not null)
                {
                    openResponse = pendingInitialConnection.Response;
                    connection = new InstanceConnection(
                        pendingInitialConnection.Client,
                        this,
                        _logger);
                    pendingInitialConnection = null;
                }
                else
                {
                    var client = new NamedPipeClientStream(
                        ".",
                        Context.RootPipeName,
                        PipeDirection.InOut,
                        PipeOptions.Asynchronous | PipeOptions.WriteThrough);
                    await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
                    connection = new InstanceConnection(client, this, _logger);
                    connection.Start(cancellationToken);

                    var openResult = await connection.SendRequestAsync(
                        InstanceOperations.ConnectionOpen,
                        new ConnectionOpenRequest
                        {
                            RequestedType = Context.InstanceType,
                            InstanceName = Context.InstanceName,
                            RestartFromProcessId = restartFromProcessId,
                            Arguments = includeActivationArguments
                                ? Environment.GetCommandLineArgs()
                                : []
                        },
                        RequestTimeout,
                        cancellationToken).ConfigureAwait(false);
                    EnsureSuccessfulResponse(openResult);
                    openResponse =
                        openResult.Data?.ToObject<ConnectionOpenResponse>(
                            InstanceIpcProtocol.Serializer)
                        ?? throw new InvalidDataException("The root instance connection response is missing data.");
                }

                if (openResponse.Disposition
                    == ConnectionOpenDisposition.ActivationForwarded)
                {
                    RequestApplicationShutdown();
                    return;
                }
                if (openResponse.AssignedType != Context.InstanceType)
                {
                    throw new InvalidOperationException(
                        $"The root instance is assigned a mismatching client type: {openResponse.AssignedType}.");
                }

                Context.SetRootSessionId(openResponse.RootSessionId);
                connection.RemoteEndpoint = new InstanceEndpoint
                {
                    InstanceType = BetterGiInstanceType.Primary,
                    ProcessId = openResponse.RootProcessId,
                    WindowsSessionId = openResponse.RootSessionId,
                    StartedAt = DateTimeOffset.UtcNow
                };
                if (!connection.IsStarted)
                {
                    connection.Start(cancellationToken);
                }
                if (connection.Completion.IsCompleted)
                {
                    throw new IOException("The root instance connection was closed before registration was completed.");
                }

                lock (_rootConnectionLock)
                {
                    _rootConnection = connection;
                }

                includeActivationArguments = false;
                restartFromProcessId = null;
                _logger.LogInformation(
                    "Connected BetterGI root instance: Process {ProcessId}, Session {SessionId}",
                    openResponse.RootProcessId,
                    openResponse.RootSessionId);
                // Root connection registration is successful (including first connection and reconnection): Pulonia reissues the running status issued by the main instance in the background and has not yet ended.
                RaiseRootConnected();

                if (Context.InstanceType == BetterGiInstanceType.ChildSession)
                {
                    var subscribeResponse = await connection.SendRequestAsync(
                        InstanceOperations.RelativeMouseSubscribe,
                        null,
                        RequestTimeout,
                        cancellationToken).ConfigureAwait(false);
                    EnsureSuccessfulResponse(subscribeResponse);
                }

                await connection.Completion.ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is IOException
                                              or UnauthorizedAccessException
                                              or TimeoutException
                                              or OperationCanceledException
                                              or ObjectDisposedException)
            {
                if (!cancellationToken.IsCancellationRequested)
                {
                    _logger.LogWarning(
                        exception,
                        "Failed to connect to BetterGI root instance, try again later: {PipeName}",
                        Context.RootPipeName);
                }
            }
            catch (Exception exception) when (exception is InvalidOperationException
                                              or InvalidDataException)
            {
                if (!cancellationToken.IsCancellationRequested)
                {
                    _logger.LogError(
                        exception,
                        "An unrecoverable protocol error occurred while connecting to the BetterGI root instance, stopping reconnection: {PipeName}",
                        Context.RootPipeName);
                    RequestApplicationShutdown();
                }
                return;
            }
            finally
            {
                lock (_rootConnectionLock)
                {
                    if (ReferenceEquals(_rootConnection, connection))
                    {
                        _rootConnection = null;
                    }
                }

                if (connection is not null)
                {
                    await connection.DisposeAsync().ConfigureAwait(false);
                }

                // Disconnecting from the root does not cancel the Pulonia operation issued by the main instance and accepted by this instance; their status will be reissued after reconnecting.
            }

            if (!cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(ReconnectDelay, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private InstanceConnection GetRequiredRootConnection()
    {
        lock (_rootConnectionLock)
        {
            return _rootConnection
                   ?? throw new InvalidOperationException("The BetterGI root instance is not currently connected.");
        }
    }

    private void EnqueueActivation(string[] args)
    {
        lock (_activationLock)
        {
            if (!_applicationReady)
            {
                _pendingActivations.Enqueue(args);
                return;
            }
        }

        DispatchActivation(args);
    }

    private void DispatchActivation(string[] args)
    {
        Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
        {
            var commandLineOptions = CommandLineOptions.Parse(args);
            if (commandLineOptions.IsPuloniaAction)
            {
                // The --pulonia-run forwarded by the secondary startup is submitted to the instance (main instance or desktop clone) that receives the forwarding.
                // The main window is not activated and does not compete with the desktop that the user is operating on for focus.
                _ = App.GetService<Pulonia.Services.PuloniaTaskTriggerHost>()?.HandleActivationAsync(commandLineOptions);
                return;
            }
            var mainWindow = Application.Current.MainWindow;
            mainWindow?.Show();
            mainWindow?.Activate();
            if (mainWindow is not null)
            {
                SystemControl.RestoreWindow(new WindowInteropHelper(mainWindow).Handle);
            }

            App.GetService<HomePageViewModel>()?.HandleActivation(commandLineOptions);
        }));
    }

    private void DispatchWebViewMessage(WebViewMessage message)
    {
        WebViewMessageReceived?.Invoke(
            this,
            new WebViewMessageReceivedEventArgs(
                message.SourceProcessId,
                message.Operation,
                message.Data));
    }

    /// <summary>
    /// Publish the status changes of this process to the local UI; the sub-instances also try their best to report them to the root instance.
    /// </summary>
    private void OnLocalSoloTaskStatusChanged(object? sender, SoloTaskStatusChangedEventArgs e)
    {
        NotifySoloTaskStatusesChanged();
        if (Context.IsRoot)
        {
            return;
        }

        _ = ReportSoloTaskStatusToRootAsync(e.Status);
    }

    /// <summary>
    /// Sub-instances report their independent task status through the registered root connection.
    /// </summary>
    private async Task ReportSoloTaskStatusToRootAsync(SoloTaskStatusSnapshot status)
    {
        try
        {
            var connection = GetRequiredRootConnection();
            var response = await connection.SendRequestAsync(
                InstanceOperations.TaskStatusChanged,
                status,
                RequestTimeout,
                _lifetimeCancellationTokenSource.Token).ConfigureAwait(false);
            EnsureSuccessfulResponse(response);
        }
        catch (Exception exception) when (exception is InvalidOperationException
                                          or IOException
                                          or TimeoutException
                                          or OperationCanceledException)
        {
            if (!_lifetimeCancellationTokenSource.IsCancellationRequested)
            {
                _logger.LogDebug(exception, "Failed to report independent task status to the root instance, will be resynchronized after reconnection");
            }
        }
    }

    /// <summary>
    /// The root instance receives the task status proactively reported by the child instances and updates the cache.
    /// </summary>
    private void ReceiveSoloTaskStatus(
        InstanceConnection connection,
        SoloTaskStatusSnapshot status)
    {
        var endpoint = connection.RemoteEndpoint
                       ?? throw new InvalidOperationException("The task status reporting connection has not completed registration.");
        UpdateRemoteSoloTaskStatus(endpoint, status);
    }

    /// <summary>
    /// Update an online child instance's state cache and notify the UI.
    /// </summary>
    private void UpdateRemoteSoloTaskStatus(
        InstanceEndpoint endpoint,
        SoloTaskStatusSnapshot status)
    {
        if (!Context.IsRoot)
        {
            return;
        }

        var accepted = false;
        _remoteSoloTaskStatuses.AddOrUpdate(
            endpoint.ProcessId,
            _ =>
            {
                accepted = true;
                return status;
            },
            (_, current) =>
            {
                if (status.Version < current.Version)
                {
                    return current;
                }

                accepted = true;
                return status;
            });
        if (accepted)
        {
            NotifySoloTaskStatusesChanged();
        }
    }

    /// <summary>
    /// After the connection set changes, the status is requeried from all online sub-instances for first-time connection and reconnection correction.
    /// </summary>
    private async Task RefreshRemoteSoloTaskStatusesAsync()
    {
        if (!Context.IsRoot || _lifetimeCancellationTokenSource.IsCancellationRequested)
        {
            return;
        }

        var targets = GetConnectedChildInstances();
        foreach (var endpoint in targets)
        {
            try
            {
                var target = GetRequiredChildConnection(endpoint);
                var response = await target.Connection.SendRequestAsync(
                    InstanceOperations.TaskStatusGet,
                    null,
                    RequestTimeout,
                    _lifetimeCancellationTokenSource.Token).ConfigureAwait(false);
                EnsureSuccessfulResponse(response);
                var status = response.Data?.ToObject<SoloTaskStatusSnapshot>(InstanceIpcProtocol.Serializer)
                             ?? SoloTaskStatusSnapshot.Idle();
                UpdateRemoteSoloTaskStatus(endpoint, status);
            }
            catch (Exception exception) when (exception is InvalidOperationException
                                              or IOException
                                              or TimeoutException
                                              or OperationCanceledException)
            {
                _logger.LogDebug(exception, "Querying the independent task status of sub-instance {ProcessId} failed", endpoint.ProcessId);
            }
        }

        var onlineProcessIds = targets.Select(x => x.ProcessId).ToHashSet();
        foreach (var processId in _remoteSoloTaskStatuses.Keys)
        {
            if (!onlineProcessIds.Contains(processId))
            {
                _remoteSoloTaskStatuses.TryRemove(processId, out _);
            }
        }

        NotifySoloTaskStatusesChanged();
    }

    /// <summary>
    /// Security notification of changes in the online sub-instance collection to prevent UI subscriber anomalies from affecting the IPC registration process.
    /// </summary>
    private void NotifyConnectedInstancesChanged()
    {
        try
        {
            ConnectedInstancesChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Notification of online sub-instance collection change failure");
        }

        if (Context.IsRoot)
        {
            _ = Task.Run(RefreshRemoteSoloTaskStatusesAsync);
        }
    }

    /// <summary>
    /// Safely notify independent task status changes, and the subscriber switches back to the UI thread by itself.
    /// </summary>
    private void NotifySoloTaskStatusesChanged()
    {
        try
        {
            SoloTaskStatusesChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Failure to notify independent task status changes");
        }
    }

    /// <summary>
    /// Determines whether the endpoint represents the current process.
    /// </summary>
    private bool IsCurrentInstance(InstanceEndpoint endpoint)
    {
        return endpoint.ProcessId == Context.ProcessId
               && endpoint.InstanceType == Context.InstanceType;
    }

    private static void RequestApplicationShutdown()
    {
        var application = Application.Current;
        if (application is null)
        {
            Environment.Exit(0);
            return;
        }

        _ = application.Dispatcher.BeginInvoke(new Action(application.Shutdown));
    }

    /// <summary>
    /// After the successful response to the shutdown request has been written back to the root instance, close the current child instance application.
    /// </summary>
    internal static void RequestApplicationShutdownAfterResponse()
    {
        RequestApplicationShutdown();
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

    private static async Task AwaitBackgroundTaskAsync(Task? task)
    {
        if (task is null)
        {
            return;
        }
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException
                                          or OperationCanceledException
                                          or ObjectDisposedException)
        {
            // Normal cleanup during HostedService shutdown.
        }
    }
}

public sealed class WebViewMessageReceivedEventArgs(
    int sourceProcessId,
    string operation,
    JToken? data) : EventArgs
{
    public int SourceProcessId { get; } = sourceProcessId;

    public string Operation { get; } = operation;

    public JToken? Data { get; } = data;
}
