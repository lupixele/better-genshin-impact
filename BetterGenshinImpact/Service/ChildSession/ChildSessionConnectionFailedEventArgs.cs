using System;

namespace BetterGenshinImpact.Service.ChildSession;

public sealed class ChildSessionConnectionFailedEventArgs(
    string message,
    int errorCode,
    int? extendedErrorCode = null,
    bool credentialRejected = false) : EventArgs
{
    public string Message { get; } = message;

    public int ErrorCode { get; } = errorCode;

    public int? ExtendedErrorCode { get; } = extendedErrorCode;

    /// <summary>
    /// Whether the failure is caused by the login credentials saved by BetterGI not being verified.
    /// </summary>
    public bool CredentialRejected { get; } = credentialRejected;
}
