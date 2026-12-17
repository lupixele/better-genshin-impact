using BetterGenshinImpact.GameTask.AutoCombo.ComboBuild.FishRelief;
using System;

namespace BetterGenshinImpact.GameTask.AutoCombo.ComboBuild;

/// <summary>
/// Parsing and verification of service addresses used for automatic combos.
///
/// Building the client and pulling the model list share the same judgment, preventing the two places from giving different conclusions on "whether the address can be used."
/// </summary>
public static class AutoComboLlmEndpoint
{
    /// <summary>
    /// Anthropic official production environment address.
    /// The SDK's ANTHROPIC_BASE_URL environment variable fallback is not used here: otherwise the environment variables on the user's machine will not be visible on the interface.
    /// Decide which address the key should be sent to.
    /// </summary>
    public const string AnthropicDefaultBaseUrl = "https://api.anthropic.com";

    /// <summary>
    /// Parse and verify the service address.
    /// Fayu Station always uses the built-in gateway address (ignoring possible remaining addresses in the configuration, including historical local joint debugging addresses);
    /// Required for OpenAI compatible endpoints; allowed to be left blank for Anthropic (returns null to use the official address).
    /// If the address is not HTTPS and is not a local loopback, an error will be reported directly: the key will be sent in clear text with each request; Fayu Station does not carry the client key, so the built-in address is not subject to this restriction.
    /// </summary>
    public static Uri? Resolve(string endpointText, string provider, out bool isLoopback)
    {
        if (provider == AutoComboLlmProvider.FishRelief)
        {
            // Fayu Station has a built-in address on the client side, and users do not need to fill it in; the old value in the configuration is retained but no longer takes effect.
            return ValidateUri(FishReliefGateway.DefaultEndpoint, out isLoopback, allowInsecure: true);
        }

        if (string.IsNullOrWhiteSpace(endpointText))
        {
            if (provider == AutoComboLlmProvider.OpenAiCompatible)
            {
                throw new Exception("Please configure the LLM service address in the 'Auto Combo' card on the task settings page first.");
            }

            isLoopback = false;
            return null;
        }

        return ValidateUri(endpointText, out isLoopback);
    }

    /// <summary>
    /// Whether a key needs to be configured: Fayu Station is authenticated by the gateway, and the client key can be left blank; the local loopback address is also exempt (local transit/local model).
    /// </summary>
    public static bool RequiresApiKey(string provider, bool isLoopback)
    {
        return provider != AutoComboLlmProvider.FishRelief && !isLoopback;
    }

    private static Uri ValidateUri(string endpointText, out bool isLoopback, bool allowInsecure = false)
    {
        isLoopback = false;
        Uri endpoint;
        try
        {
            endpoint = new Uri(endpointText.Trim());
        }
        catch (UriFormatException e)
        {
            throw new Exception($"Invalid LLM service address: {endpointText}", e);
        }

        isLoopback = endpoint.Host is "localhost" or "127.0.0.1" or "::1" || endpoint.Host.StartsWith("[::1]");
        if (!allowInsecure && endpoint.Scheme != Uri.UriSchemeHttps && !isLoopback)
        {
            throw new Exception($"LLM service addresses must use HTTPS (otherwise keys will be transmitted in the clear), except for the local loopback address: {endpointText}");
        }

        return endpoint;
    }

    /// <summary>
    /// Get the service root address of Anthropic: use the official address when leaving it blank, and remove the trailing slash when filling it in.
    /// Avoid double slashes when concatenated with the /v1/... path.
    /// </summary>
    public static string ResolveAnthropicBaseUrl(Uri? endpoint)
    {
        return endpoint is null
            ? AnthropicDefaultBaseUrl
            : $"{endpoint.Scheme}://{endpoint.Authority}{endpoint.AbsolutePath.TrimEnd('/')}";
    }
}
