using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using BetterGenshinImpact.Core.Config;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Core.Script.Settings;

/// <summary>
/// Handle requests for HTML settings pages: the settings interface under /__bgi/, and the files in the settings page directory.
/// Only receives methods, paths and request bodies, and does not rely on WebView2; the setting window is called in request interception.
/// </summary>
/// <param name="request">The settings page opened this time. </param>
/// <param name="theme">BetterGI’s theme when opening the window, light or dark. </param>
/// <param name="requestClose"> Called when the page requests to close the window; window.close() will be ignored by the browser after the page jumps within the site, so this interface is required. </param>
/// <param name="logger">Record the reason why the processing failed. </param>
public sealed class ScriptSettingsRequestHandler(
    ScriptSettingsEditRequest request,
    string theme,
    Action requestClose,
    ILogger logger)
{
    /// <summary>The upper limit of the size of the saved request body. </summary>
    public const int MaxBodyBytes = 1024 * 1024;

    /// <summary> Sets the upper limit of nesting depth of values. </summary>
    public const int MaxDepth = 32;

    /// <summary>A response that is always used for addresses other than the host of this page (external network, local service, etc.). </summary>
    public static ScriptSettingsResponse Blocked { get; } = Error(403, "The settings page cannot access other addresses.");

    /// <summary>
    /// Process a request.
    /// </summary>
    /// <param name="method">HTTP method. </param>
    /// <param name="path">Decoded address path. </param>
    /// <param name="body">Request body; empty if not available. </param>
    public ScriptSettingsResponse Handle(string method, string path, Stream? body)
    {
        try
        {
            // 1. Reserve address: read, save settings, read context, close window
            if (path.StartsWith("/" + ScriptSettingsHtmlPage.ReservedDirectory + "/", StringComparison.OrdinalIgnoreCase))
            {
                return (path.ToLowerInvariant(), method) switch
                {
                    ("/__bgi/settings", "GET") => Json(200, request.Load()),
                    ("/__bgi/settings", "POST") => Save(body),
                    ("/__bgi/context", "GET") => Json(200, CreateContext()),
                    ("/__bgi/close", "POST") => Close(),
                    ("/__bgi/settings" or "/__bgi/context" or "/__bgi/close", _) => Error(405, "Unsupported request method."),
                    _ => Error(404, "The interface does not exist.")
                };
            }

            // 2. Other addresses: files in the settings page directory
            if (method != "GET")
                return Error(405, "Unsupported request method.");
            var file = request.Page.ResolveFile(path);
            return file is null
                ? Error(404, "File does not exist.")
                : new ScriptSettingsResponse(200, ScriptSettingsHtmlPage.ContentTypes[Path.GetExtension(file)],
                    File.ReadAllBytes(file));
        }
        catch (Exception ex)
        {
            // The log does not record the setting value. There may be account and other information in the setting.
            logger.LogError(ex, "Script settings page request failed: {Script} {Method} {Path}",
                request.Page.ScriptName, method, path);
            return Error(500, "The operation failed, see BetterGI log for details.");
        }
    }

    /// <summary>
    /// Parses the request body and replaces the setting value entirely.
    /// </summary>
    private ScriptSettingsResponse Save(Stream? body)
    {
        if (ReadBody(body) is not { } bytes)
            return Error(413, "Setting content cannot exceed 1 MB.");

        JObject settings;
        try
        {
            // The string remains as it is and is not parsed by date; if the depth is exceeded or there is extra content after JSON, an error will be reported.
            using var reader = new JsonTextReader(new StreamReader(new MemoryStream(bytes), Encoding.UTF8))
            {
                MaxDepth = MaxDepth,
                DateParseHandling = DateParseHandling.None
            };
            if (JToken.ReadFrom(reader) is not JObject value || reader.Read())
                return Error(400, "The request body must be a JSON object.");
            settings = value;
        }
        catch (JsonException ex)
        {
            return Error(400, "The request body is not valid JSON:" + ex.Message);
        }

        try
        {
            request.Save(settings);
        }
        catch (InvalidOperationException ex)
        {
            return Error(409, ex.Message);
        }

        return Json(200, new JObject { ["ok"] = true });
    }

    /// <summary>
    /// Requests that the window be closed; the window is closed after the current request returns.
    /// </summary>
    private ScriptSettingsResponse Close()
    {
        requestClose();
        return Json(200, new JObject { ["ok"] = true });
    }

    /// <summary>
    /// The context in which the page is optionally read.
    /// </summary>
    private JObject CreateContext() => new()
    {
        ["apiVersion"] = 1,
        ["mode"] = request.IsCreation ? "create" : "edit",
        ["host"] = request.Host,
        ["script"] = new JObject { ["name"] = request.Page.ScriptName, ["version"] = request.Page.ScriptVersion },
        ["bgi"] = new JObject { ["version"] = Global.Version },
        ["theme"] = theme,
        ["language"] = CultureInfo.CurrentUICulture.Name
    };

    /// <summary>
    /// Read the request body; return null if the upper limit is exceeded.
    /// </summary>
    private static byte[]? ReadBody(Stream? body)
    {
        if (body is null)
            return [];
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = body.Read(chunk)) > 0)
        {
            if (buffer.Length + read > MaxBodyBytes)
                return null;
            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    /// <summary>JSON response. </summary>
    private static ScriptSettingsResponse Json(int statusCode, JToken value)
        => new(statusCode, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(value.ToString(Formatting.None)));

    /// <summary>Error response, error is a Chinese description for the user. </summary>
    private static ScriptSettingsResponse Error(int statusCode, string message)
        => Json(statusCode, new JObject { ["ok"] = false, ["error"] = message });
}

/// <summary>
/// The processing result of a request.
/// </summary>
/// <param name="StatusCode">HTTP status code. </param>
/// <param name="ContentType">Content-Type。</param>
/// <param name="Body">Response text. </param>
public sealed record ScriptSettingsResponse(int StatusCode, string ContentType, byte[] Body)
{
    /// <summary>
    /// The page can only access its own host, prohibiting networking, subframes and plug-ins; retaining inline scripts and eval, the author can write scripts directly in HTML.
    /// </summary>
    private const string ContentSecurityPolicy =
        "default-src 'self'; script-src 'self' 'unsafe-inline' 'unsafe-eval'; style-src 'self' 'unsafe-inline'; " +
        "img-src 'self' data: blob:; font-src 'self' data:; media-src 'self' data: blob:; connect-src 'self'; " +
        "worker-src 'self' blob:; frame-src 'none'; object-src 'none'; base-uri 'self'";

    /// <summary>WebView2 Customize the response header text used in the response. </summary>
    public string Headers =>
        $"Content-Type: {ContentType}\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\n" +
        $"Referrer-Policy: no-referrer\r\nContent-Security-Policy: {ContentSecurityPolicy}";

    /// The description text corresponding to the <summary> status code. </summary>
    public string ReasonPhrase => ((HttpStatusCode)StatusCode).ToString();
}
