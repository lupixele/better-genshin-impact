using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Service.ExternalAccess.Logging;
using BetterGenshinImpact.Service.ExternalAccess.Mcp;
using BetterGenshinImpact.Service.Instance;
using BetterGenshinImpact.Service.Interface;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Server;
using Serilog;
using System;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace BetterGenshinImpact.Service.ExternalAccess;

/// <summary>
/// Host HTTP, WebSocket, and MCP services that only listen to loopback in the BetterGI master instance.
/// </summary>
public sealed class ExternalAccessHost : IHostedService
{
    /// <summary>
    /// Globally configure read and write services.
    /// </summary>
    private readonly IConfigService _configService;

    /// <summary>
    /// BetterGI multi-instance context service.
    /// </summary>
    private readonly InstanceService _instanceService;

    /// <summary>
    /// Set the observable running status of the page.
    /// </summary>
    private readonly ExternalAccessState _state;

    /// <summary>
    /// Access token generation and verification service.
    /// </summary>
    private readonly ExternalAccessTokenService _tokenService;

    /// <summary>
    /// BetterGI capability services that are transport protocol agnostic.
    /// </summary>
    private readonly IBgiExternalCapabilityService _capabilityService;

    /// <summary>
    /// Real-time log distributor.
    /// </summary>
    private readonly ExternalLogHub _logHub;

    /// <summary>
    /// WebSocket log connection handler.
    /// </summary>
    private readonly ExternalLogWebSocketHandler _logWebSocketHandler;

    /// <summary>
    /// External access to the service's own logger.
    /// </summary>
    private readonly ILogger<ExternalAccessHost> _logger;

    /// <summary>
    /// The child WebApplication that actually hosts the external protocol endpoint.
    /// </summary>
    private WebApplication? _webApplication;

    /// <summary>
    /// Create BetterGI external access host.
    /// </summary>
    public ExternalAccessHost(
        IConfigService configService,
        InstanceService instanceService,
        ExternalAccessState state,
        ExternalAccessTokenService tokenService,
        IBgiExternalCapabilityService capabilityService,
        ExternalLogHub logHub,
        ExternalLogWebSocketHandler logWebSocketHandler,
        ILogger<ExternalAccessHost> logger)
    {
        _configService = configService;
        _instanceService = instanceService;
        _state = state;
        _tokenService = tokenService;
        _capabilityService = capabilityService;
        _logHub = logHub;
        _logWebSocketHandler = logWebSocketHandler;
        _logger = logger;
    }

    /// <summary>
    /// Create and start the loopback child WebApplication as configured at startup.
    /// </summary>
    /// <param name="cancellationToken">App launch cancellation token. </param>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!_instanceService.Context.IsRoot)
        {
            _state.Update(ExternalAccessServiceStatus.Disabled, "Only the Primary instance can start external access services", "Not started");
            return;
        }

        var config = _configService.Get().ExternalAccessConfig;
        var httpApiEnabled = config.HttpApiEnabled;
        var webSocketEnabled = config.WebSocketEnabled;
        var mcpEnabled = config.McpEnabled;
        var port = config.Port;

        if (!httpApiEnabled && !webSocketEnabled && !mcpEnabled)
        {
            _state.Update(ExternalAccessServiceStatus.Disabled, "External access service is not enabled", "Not started");
            return;
        }

        if (port is < 1024 or > 65535)
        {
            _state.Update(ExternalAccessServiceStatus.Failed, "Port must be between 1024 and 65535", "Not started");
            _logger.LogError("External access service port {Port} is illegal", port);
            return;
        }

        var address = $"http://127.0.0.1:{port}";
        _state.Update(ExternalAccessServiceStatus.Starting, "Starting native external access service", address);

        try
        {
            // Token generation and persistence also belong to the service startup process. When it fails, it only updates the status without terminating the WPF main program.
            if (httpApiEnabled || mcpEnabled)
            {
                _tokenService.EnsureToken();
            }

            _webApplication = BuildApplication(port, httpApiEnabled, webSocketEnabled, mcpEnabled);
            await _webApplication.StartAsync(cancellationToken).ConfigureAwait(false);
            _state.Update(ExternalAccessServiceStatus.Running, "Configuration switches and ports will be reloaded on next reboot", address);
            _logger.LogInformation(
                "External access service has been started: {Address}, HTTP={HttpEnabled}, WebSocket={WebSocketEnabled}, MCP={McpEnabled}",
                address,
                httpApiEnabled,
                webSocketEnabled,
                mcpEnabled);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _state.Update(ExternalAccessServiceStatus.Failed, exception.Message, address);
            _logger.LogError(exception, "Failed to start external access service: {Address}", address);
            try
            {
                await DisposeWebApplicationAsync().ConfigureAwait(false);
            }
            catch (Exception disposeException)
            {
                // Cleanup exceptions from failed hosts cannot interrupt the startup of the WPF main program.
                _logger.LogWarning(disposeException, "An exception occurred while releasing an external access service that failed to start.");
            }
        }
    }

    /// <summary>
    /// Stop and release external access to the child WebApplication.
    /// </summary>
    /// <param name="cancellationToken">The application stopped canceling the token. </param>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_webApplication is not null)
        {
            try
            {
                await _webApplication.StopAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // The main program is being forcibly terminated and continues to release the subhost.
            }
            finally
            {
                await DisposeWebApplicationAsync().ConfigureAwait(false);
            }
        }

        if (_state.Status != ExternalAccessServiceStatus.Disabled)
        {
            _state.Update(ExternalAccessServiceStatus.Stopped, "External access service has stopped", "Not started");
        }
    }

    /// <summary>
    /// Create and configure a child WebApplication that hosts the external protocol.
    /// </summary>
    /// <param name="port">loopback listening port. </param>
    /// <param name="httpApiEnabled"> Whether to map HTTP API. </param>
    /// <param name="webSocketEnabled">Whether to map WebSocket logs. </param>
    /// <param name="mcpEnabled"> Whether to map MCP. </param>
    /// <returns>WebApplication that has not been started yet. </returns>
    private WebApplication BuildApplication(
        int port,
        bool httpApiEnabled,
        bool webSocketEnabled,
        bool mcpEnabled)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = [],
            ApplicationName = typeof(ExternalAccessHost).Assembly.GetName().Name,
            ContentRootPath = AppContext.BaseDirectory,
            EnvironmentName = Environments.Production
        });

        builder.Logging.ClearProviders();
        builder.Logging.AddSerilog(Log.Logger, dispose: false);
        builder.WebHost.ConfigureKestrel(options => options.ListenLocalhost(port));

        builder.Services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        });
        builder.Services.AddCors(options => options.AddPolicy(
            "ExternalAccess",
            policy => policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod()));
        builder.Services.AddSingleton(_capabilityService);
        builder.Services.AddSingleton(_tokenService);
        builder.Services.AddSingleton(_logHub);
        builder.Services.AddSingleton(_logWebSocketHandler);

        if (mcpEnabled)
        {
            builder.Services.AddMcpServer()
                .WithHttpTransport(options => options.SessionMode = HttpServerSessionMode.Stateless)
                .WithTools<BgiMcpTools>();
        }

        var app = builder.Build();
        ConfigurePipeline(app, httpApiEnabled, webSocketEnabled, mcpEnabled);
        return app;
    }

    /// <summary>
    /// Configure Host verification, CORS, Bearer authentication, and enabled protocol endpoints.
    /// </summary>
    /// <param name="app">External access to child WebApplication. </param>
    /// <param name="httpApiEnabled"> Whether to map HTTP API. </param>
    /// <param name="webSocketEnabled">Whether to map WebSocket logs. </param>
    /// <param name="mcpEnabled"> Whether to map MCP. </param>
    private void ConfigurePipeline(
        WebApplication app,
        bool httpApiEnabled,
        bool webSocketEnabled,
        bool mcpEnabled)
    {
        app.Use(async (context, next) =>
        {
            if (!IsLoopbackHost(context.Request.Host.Host))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                await context.Response.WriteAsync("Host must be the loopback address.", context.RequestAborted);
                return;
            }

            await next(context);
        });

        app.UseRouting();
        // CORS policies are applied on demand via endpoint metadata, protocol paths that are not enabled are still returned 404 by the framework.
        app.UseCors();
        app.Use(async (context, next) =>
        {
            if (HttpMethods.IsOptions(context.Request.Method)
                || !RequiresBearerToken(context.Request.Path, httpApiEnabled, mcpEnabled))
            {
                await next(context);
                return;
            }

            if (!_tokenService.IsAuthorized(context.Request.Headers.Authorization))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                context.Response.Headers["WWW-Authenticate"] = "Bearer";
                return;
            }

            await next(context);
        });

        if (httpApiEnabled)
        {
            app.MapGet("/api/v1/health", async (CancellationToken cancellationToken) =>
                    Results.Ok(await _capabilityService.GetHealthAsync(cancellationToken).ConfigureAwait(false)))
                .RequireCors("ExternalAccess");
            app.MapGet("/api/v1/version", async (CancellationToken cancellationToken) =>
                    Results.Ok(await _capabilityService.GetVersionAsync(cancellationToken).ConfigureAwait(false)))
                .RequireCors("ExternalAccess");
        }

        if (webSocketEnabled)
        {
            // AllowedOrigins is empty, indicating that all Origins are allowed according to the product agreement; this endpoint also explicitly does not use Bearer authentication.
            app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(30) });
            app.Map("/ws/v1/logs", _logWebSocketHandler.HandleAsync);
        }

        if (mcpEnabled)
        {
            app.MapMcp("/mcp").RequireCors("ExternalAccess");
        }
    }

    /// <summary>
    /// Determine whether the requesting Host is localhost or loopback IP and prevent DNS rebinding Host.
    /// </summary>
    /// <param name="host">HTTP Host The host part without the port. </param>
    /// Whether <returns> is the local loopback address. </returns>
    private static bool IsLoopbackHost(string host)
    {
        return host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
               || IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address);
    }

    /// <summary>
    /// Determines whether the current path belongs to an enabled HTTP API or MCP that requires a Bearer token.
    /// </summary>
    /// <param name="path">Request path. </param>
    /// <param name="httpApiEnabled">HTTP API is mapped. </param>
    /// <param name="mcpEnabled">MCP is mapped. </param>
    /// <returns>Whether authentication is required. </returns>
    private static bool RequiresBearerToken(PathString path, bool httpApiEnabled, bool mcpEnabled)
    {
        return httpApiEnabled && path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
               || mcpEnabled && path.StartsWithSegments("/mcp", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Release the current child WebApplication and clear the reference.
    /// </summary>
    private async ValueTask DisposeWebApplicationAsync()
    {
        var app = _webApplication;
        _webApplication = null;
        if (app is not null)
        {
            await app.DisposeAsync().ConfigureAwait(false);
        }
    }
}
