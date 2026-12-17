namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// The location where the account login credentials are saved is only called after the account is stored in the directory and is successfully saved.
/// Production uses Windows Credential Manager; testing replaces it with an in-memory implementation to avoid exposure to the user's real credentials.
/// </summary>
internal interface IPuloniaCredentialVault
{
    /// <summary>Write or overwrite credentials with the same name, throwing an exception on failure. </summary>
    /// <param name="target">Credential target name</param>
    /// <param name="userName">Login account</param>
    /// <param name="password">Login password</param>
    void Write(string target, string userName, string password);

    /// <summary>Try your best to delete the credential; no exception will be thrown if the credential does not exist or if the deletion fails, and the remaining entries will no longer be referenced by the account directory. </summary>
    /// <param name="target">Credential target name</param>
    void Delete(string target);
}
