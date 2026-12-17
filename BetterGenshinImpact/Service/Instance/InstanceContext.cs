using System;
using System.Diagnostics;
using System.Security.Principal;

namespace BetterGenshinImpact.Service.Instance;

public enum BetterGiInstanceType
{
    Primary,
    ChildSession,
    WebView
}

public sealed class InstanceContext
{
    internal InstanceContext(
        BetterGiInstanceType instanceType,
        string rootPipeName,
        int? rootSessionId,
        string? instanceName = null)
    {
        InstanceType = instanceType;
        InstanceName = instanceType == BetterGiInstanceType.WebView ? instanceName : null;
        RootPipeName = rootPipeName;
        RootSessionId = rootSessionId;
        ProcessId = Environment.ProcessId;
        WindowsSessionId = Process.GetCurrentProcess().SessionId;
        StartedAt = DateTimeOffset.UtcNow;
    }

    public BetterGiInstanceType InstanceType { get; }

    /// <summary>
    /// The instance name of the web version instance (verified, leading and trailing blanks removed), other instances are null
    /// </summary>
    public string? InstanceName { get; }

    public bool IsWebView => InstanceType == BetterGiInstanceType.WebView;

    public string RootPipeName { get; }

    public int? RootSessionId { get; private set; }

    public int ProcessId { get; }

    public int WindowsSessionId { get; }

    public DateTimeOffset StartedAt { get; }

    public bool IsRoot => InstanceType == BetterGiInstanceType.Primary;

    internal void SetRootSessionId(int rootSessionId)
    {
        RootSessionId = rootSessionId;
    }

    public InstanceEndpoint ToEndpoint()
    {
        return new InstanceEndpoint
        {
            InstanceType = InstanceType,
            ProcessId = ProcessId,
            WindowsSessionId = WindowsSessionId,
            StartedAt = StartedAt,
            InstanceName = InstanceName
        };
    }
}

public sealed class InstanceEndpoint
{
    public BetterGiInstanceType InstanceType { get; init; }

    public int ProcessId { get; init; }

    public int WindowsSessionId { get; init; }

    public DateTimeOffset StartedAt { get; init; }

    /// <summary>
    /// The instance name of the web version instance, null for other instances. Only used for identification and display. Mutex with the same name is guaranteed by the instance name mutex.
    /// </summary>
    public string? InstanceName { get; init; }
}

internal static class InstancePipeNames
{
    private const string Prefix = "BetterGI.v2.user-";

    internal static string ForCurrentUser()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var userSid = identity.User
                      ?? throw new InvalidOperationException("Unable to get current Windows user SID.");
        return ForUserSid(userSid.Value);
    }

    internal static string ForUserSid(string userSid)
    {
        return $"{Prefix}{userSid}.root";
    }
}
