using System;
using System.IO;
using System.Linq;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// Instance key: The stable identification of the instance, which remains unchanged after restarting. The primary instance is <c>primary</c>, and the desktop clone is <c>child_session</c>.
/// The Yuanyuanshen instance is <c>webview:&lt;lowercase instance name&gt;</c>; the instance directory name replaces <c>:</c> with <c>-</c>.
/// Only describes the format and mapping of keys, and does not read the instance context of the current process.
/// </summary>
public static class PuloniaInstanceKey
{
    /// <summary>The instance key of the master instance. </summary>
    public const string Primary = "primary";

    /// <summary>The instance key of the desktop clone; each Windows user has only one desktop clone at the same time, so there is no session number. </summary>
    public const string ChildSession = "child_session";

    /// <summary>The prefix of the Yuanshen instance key, followed by the instance name in lowercase. </summary>
    public const string WebViewPrefix = "webview:";

    /// <summary>The maximum length of the Yuanyuanshin instance name is consistent with the instance name verification; the instance directory name is therefore up to 40 characters. </summary>
    private const int MaxWebViewNameLength = 32;

    /// <summary>
    /// The instance key of the Yunshen instance.
    /// </summary>
    /// <param name="instanceName">Verified Yuanyuanshen instance name</param>
    /// <returns><c>webview:&lt;lowercase instance name&gt;</c></returns>
    public static string ForWebView(string instanceName)
    {
        var key = WebViewPrefix + instanceName.Trim().ToLowerInvariant();
        Validate(key);
        return key;
    }

    /// <summary>
    /// The interface name corresponding to the instance key: main instance, desktop clone or "Yun Yuanshen lowercase instance name"; if it cannot be recognized, it will be returned as it is.
    /// </summary>
    /// <param name="instanceKey">Instance Key</param>
    /// <returns>Interface display name</returns>
    public static string Describe(string instanceKey) => instanceKey switch
    {
        Primary => "master instance",
        ChildSession => "Virtual Desktop",
        _ when instanceKey.StartsWith(WebViewPrefix, StringComparison.Ordinal) => "Yunyuanshen ·" + instanceKey[WebViewPrefix.Length..],
        _ => instanceKey
    };

    /// <summary>
    /// The instance directory name corresponding to the instance key is located under <c>User/Pulonia/instances</c>.
    /// </summary>
    /// <param name="instanceKey">Legal instance key</param>
    /// <returns>Replace <c>:</c> with <c>-</c> and the directory name </returns>
    public static string ToDirectoryName(string instanceKey)
    {
        Validate(instanceKey);
        return instanceKey.Replace(':', '-');
    }

    /// <summary>
    /// The interface name corresponding to the instance directory name: main instance, desktop clone or "Yun Yuanshen · instance name"; if it cannot be recognized, it will be returned as it is.
    /// </summary>
    /// <param name="directoryName">Instance directory name</param>
    /// <returns>Interface display name</returns>
    public static string DescribeDirectory(string directoryName) => directoryName switch
    {
        Primary => "master instance",
        ChildSession => "Virtual Desktop",
        _ when directoryName.StartsWith("webview-", StringComparison.Ordinal) => "Yunyuanshen ·" + directoryName["webview-".Length..],
        _ => directoryName
    };

    /// <summary>
    /// The instance keys corresponding to the instance directory names: <c>primary</c>, <c>child_session</c> as is, <c>webview-&lt;name&gt;</c> <c>webview:&lt;Name&gt;</c>.
    /// For settings enumerated by instance directory (instance current account, online tag) to check instance keys.
    /// </summary>
    /// <param name="directoryName">Instance directory name</param>
    /// <returns>Legal instance key; null if unrecognized</returns>
    public static string? TryFromDirectoryName(string directoryName)
    {
        const string webViewDirectoryPrefix = "webview-";
        var key = directoryName switch
        {
            Primary or ChildSession => directoryName,
            _ when directoryName.StartsWith(webViewDirectoryPrefix, StringComparison.Ordinal)
                => WebViewPrefix + directoryName[webViewDirectoryPrefix.Length..],
            _ => null
        };
        if (key is null)
            return null;
        try
        {
            Validate(key);
            return key;
        }
        catch (PuloniaTaskValidationException)
        {
            return null;
        }
    }

    /// <summary>
    /// Verify the instance key format to avoid spelling illegal values ​​into the file path.
    /// </summary>
    /// <param name="instanceKey">Instance key to be verified</param>
    /// <exception cref="PuloniaTaskValidationException">Invalid format </exception>
    public static void Validate(string? instanceKey)
    {
        if (instanceKey is Primary or ChildSession)
            return;
        if (instanceKey is not null && instanceKey.StartsWith(WebViewPrefix, StringComparison.Ordinal))
        {
            var name = instanceKey[WebViewPrefix.Length..];
            if (name.Length is > 0 and <= MaxWebViewNameLength && name == name.Trim() && name == name.ToLowerInvariant()
                && !name.EndsWith('.') && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !name.Any(char.IsControl))
                return;
        }
        throw new PuloniaTaskValidationException("instance_key",
            "The instance key must be primary, child_session, or webview:<小写实例名> (1-32 characters, excluding illegal path characters).");
    }
}
