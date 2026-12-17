using BetterGenshinImpact.Helpers.Win32;
using Meziantou.Framework.Win32;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>Use Windows Credential Manager to save the login credentials for your Pulonia Genshin Impact account. </summary>
internal sealed class PuloniaWindowsCredentialVault : IPuloniaCredentialVault
{
    /// <summary>Remarks displayed in Credential Manager. </summary>
    private const string Comment = "Pulonia Genshin Impact login information";

    /// <inheritdoc />
    public void Write(string target, string userName, string password)
        => CredentialManagerHelper.SaveCredential(target, userName, password, Comment, CredentialPersistence.LocalMachine);

    /// <inheritdoc />
    public void Delete(string target) => CredentialManagerHelper.DeleteCredential(target);
}
