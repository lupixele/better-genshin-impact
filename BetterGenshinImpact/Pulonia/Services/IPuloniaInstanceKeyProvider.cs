using System;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Service.Instance;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// Provides the instance key of the current process. The Pulonia service obtains "this instance" through it and does not directly read the static instance context. The test can be replaced with a fixed value.
/// </summary>
public interface IPuloniaInstanceKeyProvider
{
    /// <summary>The instance key of the current process: <c>primary</c>, <c>child_session</c> or <c>webview:&lt;lowercase instance name&gt;</c>. </summary>
    string CurrentInstanceKey { get; }
}

/// <summary>
/// Provider of fixed instance key: The production environment is mapped from the instance context, and the test directly passes in the instance key.
/// </summary>
public sealed class PuloniaInstanceKeyProvider : IPuloniaInstanceKeyProvider
{
    /// <inheritdoc />
    public string CurrentInstanceKey { get; }

    /// <summary>
    /// Create a provider using a known instance key.
    /// </summary>
    /// <param name="instanceKey">Legal instance key</param>
    public PuloniaInstanceKeyProvider(string instanceKey)
    {
        PuloniaInstanceKey.Validate(instanceKey);
        CurrentInstanceKey = instanceKey;
    }

    /// <summary>
    /// The provider is established from the instance context.
    /// </summary>
    /// <param name="context">The instance context of the current process</param>
    /// <returns>Instance Key Provider</returns>
    public static PuloniaInstanceKeyProvider FromContext(InstanceContext context)
        => new(GetInstanceKey(context.InstanceType, context.InstanceName));

    /// <summary>
    /// Map instance types and instance names to instance keys: primary instance <c>primary</c>, desktop clone <c>child_session</c>, Yunyuanshen <c>webview:&lt;lowercase instance name &gt;</c>.
    /// </summary>
    /// <param name="instanceType">Instance type</param>
    /// <param name="instanceName">Yun Yuanshen instance name; other instances are empty</param>
    /// <returns>Instance Key</returns>
    public static string GetInstanceKey(BetterGiInstanceType instanceType, string? instanceName) => instanceType switch
    {
        BetterGiInstanceType.Primary => PuloniaInstanceKey.Primary,
        BetterGiInstanceType.ChildSession => PuloniaInstanceKey.ChildSession,
        BetterGiInstanceType.WebView => PuloniaInstanceKey.ForWebView(instanceName ?? string.Empty),
        _ => throw new ArgumentOutOfRangeException(nameof(instanceType), instanceType, "Unknown instance type.")
    };
}
