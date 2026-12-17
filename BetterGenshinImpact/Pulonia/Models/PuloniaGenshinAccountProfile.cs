namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// Pulonia account: A Genshin Impact game account, distinguished by account ID, displayed as the name given to the user, with UID and server.
/// Login information (login method, picture, list text, credential reference) is optional and is only filled in when you need to automatically switch to the account; the login password is only saved in the Windows Credential Manager.
/// </summary>
public sealed class PuloniaGenshinAccountProfile
{
    /// <summary>The account directory initially comes with the name of the account; after the name is changed, it is no different from an ordinary account. </summary>
    public const string MyAccountName = "my account";
    /// <summary>A stable identity referenced by plan and instance settings, of the form <c>acc_</c> + 16-digit short ID. </summary>
    public string Id { get; set; } = PuloniaId.NewAccountId();
    /// <summary>User-readable name, required and not repeated in the directory. </summary>
    public string Name { get; set; } = "new account";
    /// <summary>Complete UID (9 to 10 digits), no duplicates in the directory; no need to fill in at most one account in the directory. </summary>
    public string? Uid { get; set; }
    /// <summary>Server time zone, the value is the same as the trigger; when adding an account, the server time zone in the general configuration is used by default. </summary>
    public PuloniaTaskServerTimeZone ServerTimeZone { get; set; } = PuloniaTaskServerTimeZone.UtcPlus8;
    /// <summary>The preferred login method. </summary>
    public PuloniaGenshinAccountLoginMode LoginMode { get; set; }
    /// <summary>
    /// The path to the account image relative to User/Pulonia. Picture files are created every time they are collected or imported and are not overwritten.
    /// Therefore, when running a snapshot, you only need to record this path to fix the image content; old images will not be cleaned up yet.
    /// </summary>
    public string? ImagePath { get; set; }
    /// <summary>The complete desensitized account text displayed in the login list. </summary>
    public string ListText { get; set; } = "";
    /// <summary>
    /// Reference to Windows credentials, does not contain username or password; target name is fixed by account, overwriting the credential with the same name when saving.
    /// Determined by account storage: Credentials are written only after the account directory is successfully saved. When the account is removed or a login method without a password is used, the reference is cleared and the credentials are deleted.
    /// </summary>
    public string? CredentialReference { get; set; }

    /// <summary>
    /// The "My Account" that comes with the initial creation of the account directory: no UID and no login information.
    /// </summary>
    /// <param name="serverTimeZone">Server time zone, determined by the caller according to the general configuration</param>
    /// <returns>New “My Account” </returns>
    public static PuloniaGenshinAccountProfile CreateMyAccount(PuloniaTaskServerTimeZone serverTimeZone)
        => new() { Name = MyAccountName, ServerTimeZone = serverTimeZone };
}
