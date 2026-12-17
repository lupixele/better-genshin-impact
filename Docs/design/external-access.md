# BetterGI external access service design

## Goals and Boundaries

The external access service provides unified HTTP, WebSocket and MCP entrances for native programs and BetterGI internal WebView2 pages. The first version only exposes health status, version information and real-time logs, and does not provide business control capabilities such as task start and stop.

The service only belongs to the Primary instance and only listens to the loopback address. HTTP, WebSocket and MCP share the same port, and the default port is `30648`. The three functions are turned off by default; no listener is created when all are turned off or the current process is not a Primary instance. If the port is occupied or the host fails to start, only the settings page status will be updated and written to the log, and will not affect the continued running of the WPF main program.

## Layering

External access implementation is divided into four layers:

1. `IBgiExternalCapabilityService` Define transport-independent BetterGI capabilities and return a shared DTO.
2. The HTTP and MCP adaptation layers convert respective requests into capability service calls without duplicating the implementation of business logic.
3. `ExternalLogHub`, `ExternalLogSink` and `ExternalLogWebSocketHandler` are responsible for log collection, playback and real-time transmission.
4. `ExternalAccessHost` manages the independent life cycle, loopback monitoring, routing and middleware of `WebApplication`.

## Configuration and life cycle

The configuration is located at `AllConfig.ExternalAccessConfig` and continues to be saved to `User/config.json` by the existing configuration service:

| Configuration items | Default value | Effective time |
|---|---:|---|
| `HttpApiEnabled` | `false` | After restarting BetterGI |
| `WebSocketEnabled` | `false` | After restarting BetterGI |
| `McpEnabled` | `false` | After restarting BetterGI |
| `Port` | `30648` | After restarting BetterGI |
| `AccessToken` | Empty string | Effective immediately |

When HTTP or MCP is enabled and the token is empty, the service generates a 256-bit random value, converts it to an unpadded Base64Url string and saves it immediately. The settings page only displays the desensitization value and provides copy and regeneration operations; the old token becomes invalid immediately after regeneration. BetterGI does not automatically inject tokens into WebView2 pages, the calling page must provide them themselves.

## HTTP API

HTTP JSON uses `System.Text.Json` and camelCase attribute names. The following routes are not mapped when HTTP is not enabled, so `404` is returned.

| Methods and Paths | Capabilities | Return Model |
|---|---|---|
| `GET /api/v1/health` | Query process health status | `status`, `instanceRole`, `processId`, `startedAtUtc`, `uptimeSeconds` |
| `GET /api/v1/version` | Query version | `product`, `version`, `apiVersion` |

Example request:

```http
GET /api/v1/health HTTP/1.1
Host: 127.0.0.1:30648
Authorization: Bearer <token>
```

## MCP

MCP uses `ModelContextProtocol.AspNetCore`'s stateless Streamable HTTP transport, mounted on `/mcp`, and does not provide legacy SSE endpoints. This route is not mapped when MCP is not enabled.

| Tool | Shared capabilities and return model |
|---|---|
| `get_bgi_health` | Same as `GET /api/v1/health` |
| `get_bgi_version` | Same as `GET /api/v1/version` |

## Authentication, CORS and local boundaries

- HTTP API and MCP require `Authorization: Bearer <token>`, return `401` if missing or wrong.
- The token is verified through a fixed time comparison, and the service log must not record the token.
- CORS allows any Origin, Header and Method, but does not allow cookies or credentials; preflight `OPTIONS` does not require authentication.
- WebSocket logs are not authenticated according to the product agreement and allow any origin. The settings page will clearly indicate that logs may leak information such as paths, script names, exception stacks, etc.
- Kestrel only listens to loopback; additional Host verification only accepts `localhost` or loopback IP, reducing the risk of DNS rebinding.

## WebSocket Logging Protocol

The connection address is:

```text
ws://127.0.0.1:30648/ws/v1/logs?minimumLevel=Information
```

`minimumLevel` can be omitted, defaults to `Information` and accepts Serilog log level names. The handshake request returns `400` when the value is invalid.

After the connection is established, the last 200 logs that meet the minimum level are played back in the original order, and then the real-time logs are continuously pushed. Each client has an independent bounded queue with a capacity of 512; when the queue is full, the oldest message is discarded without blocking the log and business threads, and a cumulative discard notification is pushed before the next transmission.

The log message fields are as follows:

| Field | Meaning |
|---|---|
| `sequence` | Incremental sequence number within the process |
| `timestampUtc` | UTC timestamp |
| `level` | Log level |
| `source` | Log source |
| `message` | Rendered message |
| `exception` | Exception text; empty if there is no exception |
| `instance` | BetterGI instance identifier |

The discard notification is an independent JSON message, containing `type: "dropped"` and `count`. The service supports multiple concurrent clients and unsubscribes and releases connection resources when a client disconnects or the application exits.
