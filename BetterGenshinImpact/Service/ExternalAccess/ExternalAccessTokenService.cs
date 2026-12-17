using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Service.Interface;
using System;
using System.Security.Cryptography;
using System.Text;

namespace BetterGenshinImpact.Service.ExternalAccess;

/// <summary>
/// Generate, persist, and verify access tokens shared by the HTTP API and MCP.
/// </summary>
public sealed class ExternalAccessTokenService(IConfigService configService)
{
    /// <summary>
    /// Get the current token; generated when the token is empty and persisted immediately.
    /// </summary>
    /// <returns>An access token that can be used for Bearer authentication. </returns>
    public string EnsureToken()
    {
        var externalAccessConfig = configService.Get().ExternalAccessConfig;
        if (!string.IsNullOrWhiteSpace(externalAccessConfig.AccessToken))
        {
            return externalAccessConfig.AccessToken;
        }

        return RegenerateToken();
    }

    /// <summary>
    /// Regenerate the 256-bit Base64Url access token and persist it immediately.
    /// </summary>
    /// <returns>Newly generated access token. </returns>
    public string RegenerateToken()
    {
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
        configService.Get().ExternalAccessConfig.AccessToken = token;
        configService.Save();
        return token;
    }

    /// <summary>
    /// Use fixed time comparison to verify Bearer request headers.
    /// </summary>
    /// <param name="authorizationHeader">Complete Authorization request header. </param>
    /// <returns>Whether the token in the request header is valid. </returns>
    public bool IsAuthorized(string? authorizationHeader)
    {
        const string bearerPrefix = "Bearer ";
        if (string.IsNullOrWhiteSpace(authorizationHeader)
            || !authorizationHeader.StartsWith(bearerPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var expectedToken = configService.Get().ExternalAccessConfig.AccessToken;
        var suppliedToken = authorizationHeader[bearerPrefix.Length..].Trim();
        if (string.IsNullOrEmpty(expectedToken) || suppliedToken.Length != expectedToken.Length)
        {
            return false;
        }

        var expectedBytes = Encoding.UTF8.GetBytes(expectedToken);
        var suppliedBytes = Encoding.UTF8.GetBytes(suppliedToken);
        return CryptographicOperations.FixedTimeEquals(expectedBytes, suppliedBytes);
    }
}
