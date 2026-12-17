using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Service.Instance.MessageHandlers;

namespace BetterGenshinImpact.Service.Instance;

public sealed class InstanceBootstrap : IDisposable
{
    private NamedPipeServerStream? _firstServer;
    private InitialRootConnection? _firstRootConnection;

    private InstanceBootstrap(
        InstanceContext context,
        NamedPipeServerStream? firstServer,
        InitialRootConnection? firstRootConnection)
    {
        Context = context;
        _firstServer = firstServer;
        _firstRootConnection = firstRootConnection;
    }

    public static InstanceBootstrap Current { get; private set; } = null!;

    public InstanceContext Context { get; }

    internal static void Initialize()
    {
        if (Current is not null)
        {
            return;
        }

        var options = CommandLineOptions.Instance;
        var rootPipeName = InstancePipeNames.ForCurrentUser();
        var currentSessionId = Process.GetCurrentProcess().SessionId;

        if (options.HasExplicitInstanceType)
        {
            var instanceName = options.InstanceType == BetterGiInstanceType.WebView
                ? AcquireWebViewInstanceName(options)
                : null;

            var initialConnection = TryOpenRootConnectionAsync(
                    rootPipeName,
                    options.InstanceType,
                    instanceName,
                    options.RestartFromProcessId,
                    Environment.GetCommandLineArgs(),
                    [TimeSpan.Zero],
                    TimeSpan.FromMilliseconds(200),
                    CancellationToken.None)
                .GetAwaiter()
                .GetResult();
            if (initialConnection?.Response.Disposition
                == ConnectionOpenDisposition.ActivationForwarded)
            {
                initialConnection.Client.Dispose();
                Environment.Exit(0);
                throw new InvalidOperationException("The current instance has forwarded the launch request to an existing BetterGI.");
            }

            Current = new InstanceBootstrap(
                new InstanceContext(
                    initialConnection?.Response.AssignedType ?? options.InstanceType,
                    rootPipeName,
                    initialConnection?.Response.RootSessionId,
                    instanceName),
                firstServer: null,
                initialConnection);
            return;
        }

        WaitForRestartSource(options.RestartFromProcessId);
        try
        {
            var firstServer = InstancePipeFactory.CreateServer(
                rootPipeName,
                firstPipeInstance: true);
            Current = new InstanceBootstrap(
                new InstanceContext(
                    BetterGiInstanceType.Primary,
                    rootPipeName,
                    currentSessionId),
                firstServer,
                firstRootConnection: null);
        }
        catch (Exception exception) when (exception is IOException
                                          or UnauthorizedAccessException)
        {
            var initialConnection = TryOpenRootConnectionAsync(
                    rootPipeName,
                    BetterGiInstanceType.Primary,
                    instanceName: null,
                    options.RestartFromProcessId,
                    Environment.GetCommandLineArgs(),
                    [
                        TimeSpan.Zero,
                        TimeSpan.FromMilliseconds(200),
                        TimeSpan.FromMilliseconds(500)
                    ],
                    TimeSpan.FromSeconds(2),
                    CancellationToken.None)
                .GetAwaiter()
                .GetResult();
            if (initialConnection is null)
            {
                Trace.TraceError(
                    "Unable to connect to current user's BetterGI root pipe: {0}",
                    rootPipeName);
                Environment.Exit(0xFFFF);
                throw new InvalidOperationException("Unable to connect to the current user's BetterGI root instance.");
            }

            if (initialConnection.Response.Disposition
                == ConnectionOpenDisposition.ActivationForwarded)
            {
                initialConnection.Client.Dispose();
                Environment.Exit(0);
                throw new InvalidOperationException("The current instance has forwarded the launch request to an existing BetterGI.");
            }

            Current = new InstanceBootstrap(
                new InstanceContext(
                    initialConnection.Response.AssignedType,
                    rootPipeName,
                    initialConnection.Response.RootSessionId),
                firstServer: null,
                initialConnection);
        }
    }

    /// <summary>
    /// The instance name mutex of the web version instance is held while the process is alive and is released by the system when the process exits.
    /// Static fields are prevented from being recycled by GC; they are obtained by the startup thread (UI thread) and the thread always survives
    /// </summary>
    private static Mutex? _webViewInstanceMutex;

    /// <summary>
    /// Verify the web version instance name and obtain the instance name mutex. The name is missing or illegal, and the instance with the same name has prompted and exited the process while running.
    /// At this time, WPF has not been started yet, and it prompts to use WinForms MessageBox (the same as the method of explaining the failure of App startup)
    /// </summary>
    private static string AcquireWebViewInstanceName(CommandLineOptions options)
    {
        if (!WebViewInstanceStore.TryNormalizeName(options.InstanceName, out var name, out var error))
        {
            ShowStartupMessage(
                $"The web version instance needs to specify the legal instance name through {CommandLineOptions.InstanceNameArgument}: {error}",
                System.Windows.Forms.MessageBoxIcon.Error);
            Environment.Exit(0xFFFF);
            throw new InvalidOperationException(error);
        }

        var mutex = new Mutex(initiallyOwned: false, WebViewInstanceStore.MutexName(name));
        bool acquired;
        try
        {
            // When restarting within the application, the old process has not exited yet. Wait for it for up to 15 seconds (consistent with WaitForRestartSource).
            acquired = mutex.WaitOne(options.RestartFromProcessId is null ? 0 : 15_000);
        }
        catch (AbandonedMutexException)
        {
            // The old process exited without releasing it, and the mutex is owned by the current thread.
            acquired = true;
        }

        if (!acquired)
        {
            mutex.Dispose();
            ShowStartupMessage($"The web version instance '{name}' is already running.", System.Windows.Forms.MessageBoxIcon.Information);
            Environment.Exit(0);
            throw new InvalidOperationException($"The web version instance '{name}' is already running.");
        }

        _webViewInstanceMutex = mutex;
        return name;
    }

    private static void ShowStartupMessage(string message, System.Windows.Forms.MessageBoxIcon icon)
    {
        try
        {
            System.Windows.Forms.MessageBox.Show(message, "BetterGI", System.Windows.Forms.MessageBoxButtons.OK, icon);
        }
        catch (Exception exception)
        {
            Trace.TraceError("Display startup prompt failed: {0}, original prompt: {1}", exception.Message, message);
        }
    }

    internal NamedPipeServerStream? TakeFirstServer()
    {
        return Interlocked.Exchange(ref _firstServer, null);
    }

    internal InitialRootConnection? TakeFirstRootConnection()
    {
        return Interlocked.Exchange(ref _firstRootConnection, null);
    }

    public void Dispose()
    {
        Interlocked.Exchange(ref _firstServer, null)?.Dispose();
        Interlocked.Exchange(ref _firstRootConnection, null)?.Client.Dispose();
    }

    private static void WaitForRestartSource(int? restartFromProcessId)
    {
        if (restartFromProcessId is null || restartFromProcessId == Environment.ProcessId)
        {
            return;
        }

        try
        {
            using var process = Process.GetProcessById(restartFromProcessId.Value);
            if (!process.WaitForExit(milliseconds: 15_000))
            {
                throw new TimeoutException(
                    $"Timeout waiting for old BetterGI process {restartFromProcessId.Value} to exit.");
            }
        }
        catch (ArgumentException)
        {
            // The old process has exited.
        }
    }

    private static async Task<InitialRootConnection?> TryOpenRootConnectionAsync(
        string pipeName,
        BetterGiInstanceType requestedType,
        string? instanceName,
        int? restartFromProcessId,
        string[] args,
        IReadOnlyList<TimeSpan> retryDelays,
        TimeSpan connectTimeout,
        CancellationToken cancellationToken)
    {
        var request = InstanceIpcEnvelope.Request(
            InstanceOperations.ConnectionOpen,
            new ConnectionOpenRequest
            {
                RequestedType = requestedType,
                InstanceName = instanceName,
                RestartFromProcessId = restartFromProcessId,
                Arguments = args
            });

        foreach (var retryDelay in retryDelays)
        {
            if (retryDelay > TimeSpan.Zero)
            {
                await Task.Delay(retryDelay, cancellationToken).ConfigureAwait(false);
            }

            try
            {
                var client = new NamedPipeClientStream(
                    ".",
                    pipeName,
                    PipeDirection.InOut,
                    PipeOptions.Asynchronous | PipeOptions.WriteThrough);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(connectTimeout);
                try
                {
                    await client.ConnectAsync(timeout.Token).ConfigureAwait(false);
                    await InstanceIpcProtocol.WriteJsonAsync(
                        client,
                        request,
                        timeout.Token).ConfigureAwait(false);
                    var frame = await InstanceIpcProtocol.ReadFrameAsync(
                        client,
                        timeout.Token).ConfigureAwait(false);
                    if (frame is null)
                    {
                        client.Dispose();
                        continue;
                    }

                    var response = InstanceIpcProtocol.ReadJson(frame.Value);
                    if (response.Operation != InstanceOperations.Response
                        || response.RequestId != request.RequestId)
                    {
                        client.Dispose();
                        continue;
                    }
                    if (response.Success != true)
                    {
                        client.Dispose();
                        throw new InvalidOperationException(
                            response.ErrorMessage ?? response.ErrorCode ?? "The root instance refused the connection.");
                    }

                    var openResponse =
                        response.Data?.ToObject<ConnectionOpenResponse>(
                            InstanceIpcProtocol.Serializer)
                        ?? throw new InvalidDataException("The root instance connection response is missing data.");
                    return new InitialRootConnection(client, openResponse);
                }
                catch
                {
                    client.Dispose();
                    throw;
                }
            }
            catch (Exception exception) when (exception is IOException
                                              or UnauthorizedAccessException
                                              or TimeoutException
                                              or OperationCanceledException)
            {
                Debug.WriteLine(exception);
                Trace.TraceWarning(
                    "Failed to connect to BetterGI root pipe, named pipe: {0}, reason: {1}",
                    pipeName,
                    exception.GetBaseException().Message);
            }
            catch (Exception exception) when (exception is InvalidOperationException
                                              or InvalidDataException)
            {
                Debug.WriteLine(exception);
                Trace.TraceError(
                    "Failed to initialize BetterGI instance connection, named pipe: {0}, reason: {1}",
                    pipeName,
                    exception.GetBaseException().Message);
                Environment.Exit(0xFFFF);
                return null;
            }
        }

        return null;
    }
}

internal sealed record InitialRootConnection(
    NamedPipeClientStream Client,
    ConnectionOpenResponse Response);

internal static class InstancePipeFactory
{
    internal static NamedPipeServerStream CreateServer(string pipeName, bool firstPipeInstance)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var ownerSid = identity.User
                       ?? throw new InvalidOperationException("Unable to get current Windows user SID.");
        var networkSid = new SecurityIdentifier(WellKnownSidType.NetworkSid, null);
        var security = new PipeSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.SetOwner(ownerSid);
        security.AddAccessRule(new PipeAccessRule(
            networkSid,
            PipeAccessRights.FullControl,
            AccessControlType.Deny));
        security.AddAccessRule(new PipeAccessRule(
            ownerSid,
            PipeAccessRights.FullControl,
            AccessControlType.Allow));
        var options = PipeOptions.Asynchronous | PipeOptions.WriteThrough;
        if (firstPipeInstance)
        {
            options |= PipeOptions.FirstPipeInstance;
        }

        return NamedPipeServerStreamAcl.Create(
            pipeName,
            PipeDirection.InOut,
            NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte,
            options,
            inBufferSize: 16 * 1024,
            outBufferSize: 16 * 1024,
            security);
    }
}
