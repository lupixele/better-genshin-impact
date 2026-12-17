namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// The saved result of the account directory. The directory has been saved permanently; login credentials are submitted later, and write failure is indicated by <see cref="CredentialError"/>;
/// Data stored in other modules according to UID (such as Komaha House records) will also be renamed with the UID or deleted with the account. Failure will be explained by <see cref="DataWarning"/>.
/// </summary>
/// <param name="Settings">The saved account directory, including the new revision number and the credential reference determined by the storage layer </param>
/// <param name="CredentialError">Explanation of failure to write login credentials; empty means all the credentials filled in this time have been submitted</param>
/// <param name="DataWarning">Explanation of failed renaming or deletion of associated data; empty means all completed. The directory is not rolled back because of this</param>
public sealed record PuloniaGenshinAccountSaveResult(PuloniaGenshinAccountSettings Settings, string? CredentialError,
    string? DataWarning = null);
