using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using BetterGenshinImpact.Infrastructure.Network;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace BetterGenshinImpact.GameTask.AutoCombo.ComboBuild;

/// <summary>
/// Pull the list of available models from the selected service provider for drop-down selection on the settings page. Read-only query without modifying any configuration.
///
/// The list interfaces of both service providers return <c>{"data":[{"id":"..."}]}</c>, so they share the same set of parsing;
/// Anthropic additionally has <c>has_more</c> / <c>last_id</c> paging fields, which need to be fetched page by page.
/// </summary>
public static class AutoComboModelListFetcher
{
    /// <summary>Anthropic requires an explicit version header. </summary>
    private const string AnthropicApiVersion = "2023-06-01";

    /// <summary>The upper limit of the number of items per page of the Anthropic list interface (interface document: value 1~1000, default is 20). </summary>
    private const int AnthropicModelListPageSize = 1000;

    /// <summary>The maximum number of pages for paging, to avoid infinite page turning when the server always returns has_more=true. </summary>
    private const int MaxModelListPages = 5;

    /// <summary>The upper limit of the response text echoed in the error prompt to avoid pasting the entire response into the UI. </summary>
    private const int MaxEchoLength = 300;

    /// <summary>The maximum number of follow-ups for same-origin redirection to prevent the server from constructing a redirection loop. </summary>
    private const int MaxSameAuthorityRedirects = 3;

    /// <summary>
    /// HttpClient specific for pulling model lists: does not follow redirects, timeout 20 seconds (see HttpClientNames.AiProvider).
    ///
    /// x-api-key is a custom header, and .NET’s automatic redirection will only clean Authorization, not it.
    /// Once the server returns 3xx pointing to another address, the key will be forwarded together.
    /// </summary>
    private static HttpClient HttpClient => App.GetService<IHttpClientFactory>()!.CreateClient(HttpClientNames.AiProvider);

    /// <summary>
    /// Pull the model name list by service provider. On failure, an exception is thrown with a human-readable reason, displayed by the caller.
    /// </summary>
    public static async Task<(List<string> Models, string? CorrectedEndpoint)> FetchAsync(string provider, string endpointText, string apiKey, CancellationToken ct)
    {
        var normalized = AutoComboLlmProvider.Normalize(provider);

        Uri? endpoint;
        bool isLoopback;
        try
        {
            endpoint = AutoComboLlmEndpoint.Resolve(endpointText, normalized, out isLoopback);
        }
        catch (Exception e)
        {
            throw new Exception($"Configuration error: {e.Message}", e);
        }

        // Maintain the same caliber as Jianshu: Fayu Station and the local loopback address do not require a key. If the other addresses lack a key, they will only get a 401
        if (string.IsNullOrWhiteSpace(apiKey) && AutoComboLlmEndpoint.RequiresApiKey(normalized, isLoopback))
        {
            throw new Exception("Configuration error: Please configure the LLM key in the 'Auto Combo' card on the task settings page first (except for the local loopback address and fish station)");
        }

        if (normalized != AutoComboLlmProvider.OpenAiCompatible)
        {
            // Anthropic / Fayu Station: fixed list address, single address value, no service address written back
            return (await FetchModelsAsync(BuildModelListUri(normalized, endpoint), normalized, apiKey, ct), null);
        }

        // OpenAI compatible: try each candidate one by one (input path +/models → input original text → domain name/models → domain name/v1/models), if hit, the canonical address will be written back
        string? lastFailure = null;
        foreach (var candidate in BuildOpenAiCandidates(endpoint!))
        {
            try
            {
                var models = await FetchModelsAsync(new Uri(candidate), normalized, apiKey, ct);
                return (models, ToBaseUrl(new Uri(candidate)));
            }
            catch (ModelListEndpointException e)
            {
                lastFailure = e.Message;
            }
        }

        throw new Exception($"All candidate addresses have been tried, but no model list has been obtained:{lastFailure ?? "Please check whether the 'LLM Service Address' and 'LLM Service Key' are correct"}");
    }

    /// <summary>This address failed to provide a model list (non-2xx, the response cannot be parsed, or the list is empty): try again with the next candidate address. </summary>
    private sealed class ModelListEndpointException(string message) : Exception(message);

    private static async Task<List<string>> FetchModelsAsync(Uri uri, string provider, string apiKey, CancellationToken ct)
    {
        var ids = new List<string>();

        // The limit has been set to the upper limit in the address. Under normal circumstances, the first page will be fetched; here, press last_id to turn the page.
        // OpenAI compatible endpoints do not return has_more and are treated as if there is only one page.
        for (var page = 0; page < MaxModelListPages; page++)
        {
            var (effectiveUri, body) = await GetAsync(uri, provider, apiKey, ct);
            var (pageIds, hasMore, lastId) = ParseModelPage(uri, body);

            foreach (var id in pageIds)
            {
                if (!ids.Contains(id))
                {
                    ids.Add(id);
                }
            }

            if (!hasMore)
            {
                if (ids.Count == 0)
                {
                    throw new ModelListEndpointException($"The server did not return any model: GET {DescribeUri(uri)}");
                }

                return ids;
            }

            if (string.IsNullOrWhiteSpace(lastId))
            {
                throw new Exception($"The server returns has_more=true but does not give last_id and cannot continue to next page: GET {DescribeUri(uri)}");
            }

            // Turn pages based on the actual effective address: redirection may rewrite the address or even discard the entire query string.
            uri = BuildPageUri(effectiveUri, provider, lastId);
        }

        throw new Exception($"The model list pagination exceeds {MaxModelListPages} and the page has not been fetched yet. Stopped: GET {DescribeUri(uri)}");
    }

    private static IEnumerable<string> BuildOpenAiCandidates(Uri endpoint)
    {
        var origin = $"{endpoint.Scheme}://{endpoint.Authority}";
        var withModels = new UriBuilder(endpoint) { Path = endpoint.AbsolutePath.TrimEnd('/') + "/models" }.Uri.ToString();
        return new[] { withModels, endpoint.ToString(), $"{origin}/models", $"{origin}/v1/models" }.Distinct();
    }

    private static string ToBaseUrl(Uri modelsUri)
    {
        var path = modelsUri.AbsolutePath.TrimEnd('/');
        if (path.EndsWith("/models", StringComparison.OrdinalIgnoreCase))
        {
            path = path[..^"/models".Length];
        }

        return path.Length == 0 && modelsUri.Query.Length == 0
            ? $"{modelsUri.Scheme}://{modelsUri.Authority}"
            : new UriBuilder(modelsUri) { Path = path }.Uri.ToString();
    }

    /// <summary>
    /// Send a GET and return the response body and the actual valid address.
    /// Automatic redirection is off, and the same origin jump will be followed here (up to <see cref="MaxSameAuthorityRedirects"/> times).
    /// Cross-origin requests are always rejected: that is equivalent to handing x-api-key to another server.
    /// The final address must be returned to the caller: otherwise the paging cursor will be attached to the address before redirection and will be lost again by the server.
    /// </summary>
    private static async Task<(Uri EffectiveUri, string Body)> GetAsync(Uri uri, string provider, string apiKey, CancellationToken ct)
    {
        for (var redirects = 0; ; redirects++)
        {
            HttpResponseMessage response;
            try
            {
                using var request = BuildRequest(provider, uri, apiKey);
                response = await HttpClient.SendAsync(request, ct);
            }
            catch (TaskCanceledException e) when (!ct.IsCancellationRequested)
            {
                throw new Exception($"Network error: Request timeout (no response received for {HttpClient.Timeout.TotalSeconds:0} seconds): GET {DescribeUri(uri)}", e);
            }
            catch (HttpRequestException e)
            {
                throw new Exception($"Network error: Unable to connect to model list interface: GET {DescribeUri(uri)}: {e.Message}. Please check the 'LLM Service Address', network and proxy settings", e);
            }

            string body;
            using (response)
            {
                try
                {
                    body = await response.Content.ReadAsStringAsync(ct);
                }
                catch (IOException e)
                {
                    throw new Exception($"Network error: Failed to read model list response: GET {DescribeUri(uri)}: {e.Message}", e);
                }

                // Automatic redirection is turned off, and 3xx will end up here: same-origin jumps will follow, and cross-origins will be rejected.
                if ((int)response.StatusCode is >= 300 and < 400)
                {
                    uri = ResolveRedirect(uri, response, redirects);
                    continue;
                }

                if (!response.IsSuccessStatusCode)
                {
                    throw new ModelListEndpointException(BuildHttpFailureMessage(uri, response, body));
                }

                return (uri, body);
            }
        }
    }

    /// <summary>
    /// Spell out the model list request address.
    /// OpenAI compatible endpoints usually already contain /v1, here only append /models; Anthropic's list is fixed at /v1/models under the service root address.
    /// </summary>
    private static Uri BuildModelListUri(string provider, Uri? endpoint)
    {
        return provider == AutoComboLlmProvider.Anthropic
            ? new Uri($"{AutoComboLlmEndpoint.ResolveAnthropicBaseUrl(endpoint)}/v1/models?limit={AnthropicModelListPageSize}")
            : new Uri($"{endpoint!.ToString().TrimEnd('/')}/models");
    }

    /// <summary>
    /// Construct a GET request with authentication header.
    /// It needs to be rebuilt with a new address after following the redirection, so it is restructured every time it loops and the same HttpRequestMessage cannot be reused.
    /// </summary>
    private static HttpRequestMessage BuildRequest(string provider, Uri uri, string apiKey)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, uri);
        if (provider == AutoComboLlmProvider.Anthropic)
        {
            request.Headers.TryAddWithoutValidation("x-api-key", apiKey);
            request.Headers.TryAddWithoutValidation("anthropic-version", AnthropicApiVersion);
        }
        else if (!string.IsNullOrWhiteSpace(apiKey))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        }

        return request;
    }

    /// <summary>
    /// Compute redirect targets that are safe to follow. Only if the protocol, host, and port are consistent:
    /// Cross-origin jump is equivalent to handing x-api-key to another server, which is not the one configured by the user.
    /// </summary>
    private static Uri ResolveRedirect(Uri current, HttpResponseMessage response, int redirects)
    {
        var status = (int)response.StatusCode;
        var location = response.Headers.Location;

        if (redirects >= MaxSameAuthorityRedirects)
        {
            throw new Exception($"Service redirected more than {MaxSameAuthorityRedirects} times in succession (last HTTP {status}): GET {DescribeUri(current)}, stopped");
        }

        if (location is null)
        {
            throw new Exception($"Service returned HTTP {status} but no Location was given, cannot continue: GET {DescribeUri(current)}");
        }

        var target = location.IsAbsoluteUri ? location : new Uri(current, location);
        if (current.Scheme != target.Scheme || current.Host != target.Host || current.Port != target.Port)
        {
            throw new Exception(
                $"Configuration error: The service returned a cross-origin redirect (HTTP {status} → {DescribeUri(target)}). To avoid the key being forwarded to other addresses, it will not be followed here;" +
                "Please confirm that the 'LLM Service Address' filled in is the address of the service.");
        }

        return target;
    }

    /// <summary>
    /// Generate actionable failure tips based on status codes: authentication, address configuration, and server failures each provide different troubleshooting directions.
    /// The query string and user information have been removed from the address echoed in the prompt to avoid bringing parts that may contain credentials into the UI or logs.
    /// </summary>
    private static string BuildHttpFailureMessage(Uri uri, HttpResponseMessage response, string body)
    {
        var status = (int)response.StatusCode;
        var category = status switch
        {
            401 or 403 => "Authentication failed",
            404 => "Configuration error",
            >= 500 => "Server error",
            _ => "Server rejects request",
        };
        var hint = status switch
        {
            401 or 403 => "Please check whether the LLM key is correct; no key is required for the Fayu station channel",
            404 => "接口不存在，请检查“LLM服务地址”，OpenAI 兼容地址通常需要以 /v1 结尾",
            >= 500 => "The server is temporarily unavailable, please try again later or contact the service provider",
            _ => "Please check the service provider type, service address and server logs",
        };

        return $"{category}: GET {DescribeUri(uri)} → HTTP {status} {response.ReasonPhrase}; {hint}. Response summary: {Summarize(body)}";
    }

    /// <summary>
    /// Only keep the protocol, host, port and path, discard the query string and user information, and avoid writing parts that may contain credentials into prompts or logs.
    /// </summary>
    private static string DescribeUri(Uri uri)
    {
        var port = uri.IsDefaultPort ? "" : $":{uri.Port}";
        return $"{uri.Scheme}://{uri.Host}{port}{uri.AbsolutePath}";
    }

    /// <summary>
    /// Parse one page list response: <c>{"data":[{"id":"..."}],"has_more":bool,"last_id":"..."}</c>.
    /// The OpenAI compatible endpoint does not return has_more / last_id, just take the default value (considered to be only one page).
    /// </summary>
    private static (List<string> Ids, bool HasMore, string? LastId) ParseModelPage(Uri uri, string body)
    {
        JObject root;
        try
        {
            root = JObject.Parse(body);
        }
        catch (Exception e) when (e is JsonException or ArgumentException)
        {
            throw new ModelListEndpointException($"The server returned an unresolvable model list response: GET {DescribeUri(uri)}: {Summarize(body)}");
        }

        var ids = new List<string>();
        if (root["data"] is JArray array)
        {
            foreach (var item in array)
            {
                var id = item["id"]?.Value<string>();
                if (!string.IsNullOrWhiteSpace(id))
                {
                    ids.Add(id);
                }
            }
        }

        return (ids, root["has_more"]?.Value<bool>() ?? false, root["last_id"]?.Value<string>());
    }

    /// <summary>
    /// Use the actual effective address as the basis to spell the address of the next page.
    /// The cursor replaces rather than appends: if you append directly to the address on the previous page, two after_ids will appear when you turn to the third page.
    /// Redirection may lose the entire query string, so limit is also re-added here.
    /// </summary>
    private static Uri BuildPageUri(Uri effectiveUri, string provider, string cursor)
    {
        var isAnthropic = provider == AutoComboLlmProvider.Anthropic;
        var builder = new UriBuilder(effectiveUri);
        var kept = new List<string>();

        // Keep the other original query parameters in the address, and only replace the two we manage ourselves.
        foreach (var pair in builder.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var key = pair.Split('=', 2)[0];
            if (key.Equals("after_id", StringComparison.OrdinalIgnoreCase)
                || (isAnthropic && key.Equals("limit", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            kept.Add(pair);
        }

        if (isAnthropic)
        {
            kept.Add($"limit={AnthropicModelListPageSize}");
        }

        kept.Add($"after_id={Uri.EscapeDataString(cursor)}");
        builder.Query = string.Join('&', kept);
        return builder.Uri;
    }

    /// <summary>Crush the response text into a single line and truncate it for error prompts. </summary>
    private static string Summarize(string body)
    {
        var text = body.Trim().ReplaceLineEndings(" ");
        return text.Length <= MaxEchoLength ? text : text[..MaxEchoLength] + "…";
    }
}
