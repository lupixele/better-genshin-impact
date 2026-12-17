namespace BetterGenshinImpact.Infrastructure.Network;

/// <summary>
/// Name HttpClient. The business code is obtained through IHttpClientFactory.CreateClient(name), not new HttpClient by itself
/// </summary>
public static class HttpClientNames
{
    /// <summary>BetterGI's own services: version checking, announcements, redemption codes, update logs. Timeout 30 seconds</summary>
    public const string Default = "bgi-default";

    /// <summary>Game-related third-party interfaces: Miyoushe, HoYoLab, Kongying Tavern, log analysis. Browser UA and Referer are set by each service on request. Timeout 30 seconds</summary>
    public const string GameApi = "bgi-game-api";

    /// <summary>Pictures: map icons, point pictures, covers, document pictures. Timeout 15 seconds</summary>
    public const string Images = "bgi-images";

    /// <summary>Large file download: No limit to the total duration, the caller controls the first packet and stagnation timeout; turn off automatic decompression to avoid byte offset conflicts with continued downloads</summary>
    public const string Download = "bgi-download";

    /// <summary>Notification push channel. Timeout 30 seconds</summary>
    public const string Notification = "bgi-notification";

    /// http.request for <summary>JS script. Turn off automatic redirection and let the caller verify the allowed list hop by hop. Timeout 60 seconds</summary>
    public const string Script = "bgi-script";

    /// <summary>AI model provider. Request with a key and turn off automatic redirection to prevent the key from being forwarded to other addresses. Timeout 20 seconds</summary>
    public const string AiProvider = "bgi-ai-provider";
}
