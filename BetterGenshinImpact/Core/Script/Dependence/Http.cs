using BetterGenshinImpact.Core.Script.Utils;
using System;
using System.IO;
using System.Threading.Tasks;
using OpenCvSharp;
using System.Linq;
using System.Text.Json;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.Infrastructure.Network;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Core.Script.Dependence;

public class Http
{
    /// <summary>
    /// Maximum number of redirects to follow
    /// </summary>
    private const int MaxRedirects = 5;

    private readonly ILogger<Http> _logger = App.GetLogger<Http>();

    /// <summary>
    /// Whether it is a redirection status code that needs to be followed
    /// </summary>
    private static bool IsRedirect(HttpStatusCode statusCode) => statusCode is HttpStatusCode.MovedPermanently
        or HttpStatusCode.Found or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;

    /// <summary>
    /// Construct a request. Request headers are written on the request; content-related headers (such as content-encoding) are written on the request body
    /// </summary>
    private static HttpRequestMessage CreateRequest(HttpMethod method, Uri uri, string? body, string contentType,
        Dictionary<string, string> headers)
    {
        var request = new HttpRequestMessage(method, uri)
        {
            Content = body == null ? null : new StringContent(body, Encoding.UTF8, contentType),
        };
        foreach (var header in headers)
        {
            if (!request.Headers.TryAddWithoutValidation(header.Key, header.Value))
            {
                request.Content?.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
        }

        return request;
    }

    private void CheckHttpPermission(string url)
    {
        var currentProject = RunnerContext.Instance.CurrentScriptProject;
        if (!currentProject?.AllowJsHTTP ?? false)
        {
            throw new UnauthorizedAccessException("The current JS script does not allow the use of HTTP requests, please enable 'JS HTTP permissions' in the scheduler general settings");
        }
        var allowedUrls = currentProject?.Project?.Manifest.HttpAllowedUrls ?? [];
        if (allowedUrls.Length == 0)
        {
            throw new UnauthorizedAccessException("The current JS script is not configured to allow requested URLs. Please configure http_allowed_urls in the manifest.json of the script.");
        }
        if (allowedUrls.Any(allowedUrl =>
        {
            // fuzzy match
            var pattern = "^" + System.Text.RegularExpressions.Regex.Escape(allowedUrl).Replace("\\*", ".*") + "$";
            _logger.LogDebug($"[HTTP] Check URL{url}Does it comply with:{pattern}");
            var regex = new System.Text.RegularExpressions.Regex(pattern);
            return regex.IsMatch(url);
        }))
        {
            return;
        }
        throw new UnauthorizedAccessException($"The current JS script is not allowed to request this URL:{url}, please configure http_allowed_urls in the manifest.json of the script, the current allowed URL list: [{string.Join(", ", allowedUrls)}]");
    }

    public class HttpReponse
    {
        public int status_code { get; set; }
        public Dictionary<string, string> headers { get; set; } = new();
        public string body { get; set; } = "";
    }


    /// <summary>
    /// Execute HTTP request
    /// </summary>
    /// <param name="method">HTTP method</param>
    /// <param name="url">Request URL</param>
    /// <param name="body">Request body</param>
    /// <param name="headersJson">Request header, JSON format </param>
    /// <returns></returns>
    public async Task<HttpReponse> Request(string method, string url, string? body = null, string? headersJson = null)
    {
        _logger.LogDebug($"[HTTP] Send HTTP request:{method} {url} Body: {(body != null ? body : "null")} Headers: {(headersJson != null ? headersJson : "null")}");
        CheckHttpPermission(url);

        var dictHeaders = new Dictionary<string, string>();
        if (!string.IsNullOrWhiteSpace(headersJson))
        {
            try
            {
                var headers = JsonSerializer.Deserialize<Dictionary<string, string>>(headersJson);
                if (headers != null)
                {
                    dictHeaders = headers;
                }
            }
            catch (JsonException)
            {
                throw new ArgumentException("Headers JSON format error");
            }
        }

        // header all lowercase
        dictHeaders = dictHeaders.ToDictionary(kvp => kvp.Key.ToLowerInvariant(), kvp => kvp.Value);

        // Take out the Content-Type in advance to prevent it from being overwritten.
        string contentType = "application/json";
        if (dictHeaders.TryGetValue("content-type", out var ct))
        {
            contentType = ct;
            dictHeaders.Remove("content-type");
        }

        // Use a script-specific client to send requests: follow network and proxy settings, and do not automatically follow redirects
        var httpClient = App.GetService<IHttpClientFactory>()!.CreateClient(HttpClientNames.Script);
        var currentUri = new Uri(url);
        var currentMethod = new HttpMethod(method);
        var currentBody = body;
        HttpResponseMessage response;
        for (var redirectCount = 0; ; redirectCount++)
        {
            using var request = CreateRequest(currentMethod, currentUri, currentBody, contentType, dictHeaders);
            response = await httpClient.SendAsync(request);
            if (!IsRedirect(response.StatusCode) || response.Headers.Location is not { } location)
            {
                break;
            }

            if (redirectCount >= MaxRedirects)
            {
                response.Dispose();
                throw new HttpRequestException($"More than {MaxRedirects} redirects: {url}");
            }

            var nextUri = location.IsAbsoluteUri ? location : new Uri(currentUri, location);
            if (currentUri.Scheme == Uri.UriSchemeHttps && nextUri.Scheme != Uri.UriSchemeHttps)
            {
                response.Dispose();
                throw new HttpRequestException($"Deny redirect from HTTPS to non-HTTPS address: {nextUri}");
            }

            // Each hop is re-verified against the script's allowed list to prevent unauthorized access to addresses via redirection.
            CheckHttpPermission(nextUri.AbsoluteUri);

            // 301, 302, 303 are changed to GET without request body according to browser convention; 307, 308 keep the original method and request body.
            if (response.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
                && currentMethod != HttpMethod.Get && currentMethod != HttpMethod.Head)
            {
                currentMethod = HttpMethod.Get;
                currentBody = null;
            }

            currentUri = nextUri;
            response.Dispose();
        }

        using var finalResponse = response;

        var responseCode = (int)response.StatusCode;
        var responseHeaders = response.Headers.ToDictionary(h => h.Key, h => h.Value.First()); // Only take the first value
        var responseBody = await response.Content.ReadAsStringAsync();
        return new HttpReponse
        {
            status_code = responseCode,
            headers = responseHeaders,
            body = responseBody,
        };
    }
}
