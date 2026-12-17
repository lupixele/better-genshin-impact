using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Pulonia.Models;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>Reuse the write lock, revision verification and atomic replacement of the plan storage to save the account directory, and submit the login credentials after the directory is successfully saved. </summary>
public sealed partial class PuloniaTaskStore
{
    /// <summary>Account picture directory name, relative to User/Pulonia. </summary>
    private const string AccountImageDirectoryName = "account-images";
    /// <summary>Account directory file name, relative to User/Pulonia. </summary>
    private const string AccountSettingsFileName = "accounts.json";
    /// <summary>Windows credential target name prefix, followed by the account ID; the target name for the same account is fixed, and the original entry is overwritten when the password is changed. </summary>
    private const string CredentialTargetPrefix = "BetterGenshinImpact.Pulonia.Account.";

    /// <summary>The location where login credentials are saved; the Windows Credential Manager is used by default, and testing can be replaced with an in-memory implementation. </summary>
    internal IPuloniaCredentialVault CredentialVault { get; init; } = new PuloniaWindowsCredentialVault();

    /// <summary>The full path to the account directory file. </summary>
    private string AccountSettingsPath => Path.Combine(RootDirectory, AccountSettingsFileName);

    /// <summary>
    /// Read the account directory. When the file does not exist yet (first use), create a directory containing only "My Account" in the write lock and download it.
    /// Ensure that each instance references the same saved account when reading the current account for the first time.
    /// </summary>
    public async Task<PuloniaGenshinAccountSettings> LoadAccountSettingsAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (File.Exists(AccountSettingsPath))
                return await ReadAccountSettingsAsync(ct).ConfigureAwait(false);
            using var writerLock = await AcquireWriterLockAsync(ct).ConfigureAwait(false);
            return await EnsureAccountSettingsCoreAsync(ct).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    /// <summary>Verify all accounts and save them permanently without writing new login credentials; do not replace the interface draft when it fails. </summary>
    /// <param name="settings">A draft of the account directory to be saved, the caller object will not be modified</param>
    /// <param name="ct">Cancel token</param>
    public async Task<PuloniaGenshinAccountSettings> SaveAccountSettingsAsync(PuloniaGenshinAccountSettings settings,
        CancellationToken ct = default)
        => (await SaveAccountSettingsAsync(settings, new Dictionary<string, (string UserName, string Password)>(), ct)
            .ConfigureAwait(false)).Settings;

    /// <summary>
    /// After verification, save the account directory permanently, and then submit the login credentials after success: write the credentials filled in this time, and delete the old credentials that are no longer referenced in the directory.
    /// Catalog save fails without touching any credentials and leaving no orphan entries.
    /// </summary>
    /// <remarks>
    /// The running snapshot only records the credential target name. Queued or continued runs read the current credentials when logging in: after changing the password, the old run uses the new password;
    /// After the account is removed or switched to a login method that does not use a password, the old operation can no longer be logged in with a password.
    /// The account application service is responsible for the reference check before deleting the account (specified by the plan and is the current account of an instance), and the storage layer only ensures that the directory structure is legal.
    /// </remarks>
    /// <param name="settings">A draft of the account directory to be saved, the caller object will not be modified</param>
    /// <param name="credentials">New login credentials keyed by account ID; accounts not listed retain saved credentials </param>
    /// <param name="ct">Cancel token; no longer respond after directory writing is completed, make sure the credentials are consistent with the directory </param>
    /// <returns>Failure to write the directory and credentials after saving</returns>
    public async Task<PuloniaGenshinAccountSaveResult> SaveAccountSettingsAsync(PuloniaGenshinAccountSettings settings,
        IReadOnlyDictionary<string, (string UserName, string Password)> credentials, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(credentials);
        // Copy the draft credentials first: the caller (such as a closing window) may clear its own draft during save, and the submission phase must use the same content as the directory.
        credentials = new Dictionary<string, (string UserName, string Password)>(credentials, StringComparer.Ordinal);
        var candidate = PuloniaTaskJson.Read<PuloniaGenshinAccountSettings>(PuloniaTaskJson.Write(settings));
        ValidateAccountSettings(candidate);
        ApplyCredentialReferences(candidate, credentials);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var writerLock = await AcquireWriterLockAsync(ct).ConfigureAwait(false);
            var current = await ReadAccountSettingsAsync(ct).ConfigureAwait(false);
            if (candidate.Revision != current.Revision)
                throw new InvalidOperationException("The account directory has been modified by other editors. Please re-read the account page before modifying it.");
            candidate.Revision = checked(current.Revision + 1);
            await WriteAtomicallyAsync(AccountSettingsPath, PuloniaTaskJson.Write(candidate), ct).ConfigureAwait(false);
            // The directory has been saved permanently, and the credentials will be submitted later and the pictures and account progress of the deleted account will be cleared; it is still in the write lock to avoid interleaving with the next save.
            var credentialError = CommitCredentials(current, candidate, credentials);
            DeleteRemovedAccountImages(current, candidate);
            DeleteRemovedAccountProgress(current, candidate);
            return new PuloniaGenshinAccountSaveResult(candidate, credentialError);
        }
        finally { _gate.Release(); }
    }

    /// <summary>
    /// Determine the credential reference of each account based on this credential draft and login method: the account with filled in credentials points to the fixed target name,
    /// Login methods that do not use passwords (account pictures, list text) do not retain references, and their old credentials will be deleted after successful saving.
    /// </summary>
    /// <param name="candidate">Verified directory copy </param>
    /// <param name="credentials">New login credentials keyed by account ID</param>
    private static void ApplyCredentialReferences(PuloniaGenshinAccountSettings candidate,
        IReadOnlyDictionary<string, (string UserName, string Password)> credentials)
    {
        foreach (var (id, credential) in credentials)
        {
            var account = candidate.Accounts.SingleOrDefault(item => item.Id == id)
                          ?? throw new InvalidOperationException("The account corresponding to the login credentials does not exist.");
            if (string.IsNullOrWhiteSpace(credential.UserName) || string.IsNullOrEmpty(credential.Password))
                throw new InvalidOperationException("You must fill in your account number and password when saving your login credentials; please leave them blank if you do not need to update your credentials.");
            if (!UsesPassword(account.LoginMode))
                throw new InvalidOperationException($"The login method of account '{account.Name}' does not use a password. Please clear the account and password, or use the automatic or account password method instead.");
            account.CredentialReference = GetCredentialTarget(account.Id);
        }
        foreach (var account in candidate.Accounts.Where(item => !UsesPassword(item.LoginMode)))
            account.CredentialReference = null;
    }

    /// <summary>
    /// Submit the credentials after successfully saving the directory: first write the new credentials (with the same name overwritten), and then delete the credentials that are referenced by the old directory but are no longer referenced by the new directory.
    /// </summary>
    /// <param name="previous">Durable directory before saving</param>
    /// <param name="saved">The directory just saved</param>
    /// <param name="credentials">New login credentials keyed by account ID</param>
    /// <returns>Writing failure description; empty when all are successful</returns>
    private string? CommitCredentials(PuloniaGenshinAccountSettings previous, PuloniaGenshinAccountSettings saved,
        IReadOnlyDictionary<string, (string UserName, string Password)> credentials)
    {
        var failures = new List<string>();
        foreach (var (id, credential) in credentials)
        {
            var account = saved.Accounts.Single(item => item.Id == id);
            try { CredentialVault.Write(account.CredentialReference!, credential.UserName, credential.Password); }
            catch (Exception ex) { failures.Add($"“{account.Name}”：{ex.Message}"); }
        }
        // After the account is removed or switched to passwordless mode, the old credentials are no longer referenced in the directory; deletion is a best effort, and the remaining entries do not affect login.
        var referenced = saved.Accounts.Select(item => item.CredentialReference).OfType<string>().ToHashSet(StringComparer.Ordinal);
        foreach (var target in previous.Accounts.Select(item => item.CredentialReference).OfType<string>()
                     .Where(target => !referenced.Contains(target)).Distinct(StringComparer.Ordinal))
            CredentialVault.Delete(target);
        return failures.Count == 0
            ? null
            : "The login credentials for the following accounts could not be written, please fill them in again and save:" + string.Join("；", failures);
    }

    /// <summary>
    /// After the directory is successfully saved, try to delete the account images that are no longer referenced by the removed account: the image it currently references, as well as the old image that was prefixed by its account ID and was previously replaced.
    /// Only files in the <c>account-images</c> directory will be deleted; images referenced by other accounts in the directory will still be retained. Failure to delete does not affect the saving results.
    /// </summary>
    /// <remarks>
    /// Run snapshots that are queued or waiting to be continued may still reference the deleted account's image; the account has been deleted from the directory, and such runs can no longer be executed correctly and no additional processing is required.
    /// Images imported from new accounts that have been removed from the interface draft before being saved do not pass through here and will not be cleared yet.
    /// </remarks>
    /// <param name="previous">Durable directory before saving</param>
    /// <param name="saved">The directory just saved</param>
    private void DeleteRemovedAccountImages(PuloniaGenshinAccountSettings previous, PuloniaGenshinAccountSettings saved)
    {
        // 1. Find the account that was removed this time; do not access the disk if there is no account
        var savedIds = saved.Accounts.Select(account => account.Id).ToHashSet(StringComparer.Ordinal);
        var removed = previous.Accounts.Where(account => !savedIds.Contains(account.Id)).ToArray();
        if (removed.Length == 0)
            return;
        // 2. Delete images that are no longer referenced by the directory one by one.
        foreach (var account in removed)
        {
            foreach (var path in ListRemovableAccountImages(account, saved.Accounts))
            {
                try { File.Delete(path); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    /// <summary>
    /// Pictures that will be deleted when deleting an account: the picture it currently references, plus the old picture that was previously replaced, prefixed by its account ID;
    /// Images that are still referenced by other accounts in <paramref name="remaining"/> do not count. Only the directory is read, not deleted.
    /// </summary>
    /// <param name="account">Account to be deleted</param>
    /// <param name="remaining">Accounts </param> still in the directory after deletion
    /// <returns>Full path to image</returns>
    internal IReadOnlyList<string> ListRemovableAccountImages(PuloniaGenshinAccountProfile account,
        IEnumerable<PuloniaGenshinAccountProfile> remaining)
    {
        // 1. All pictures that are still referenced in the catalog will be retained.
        var referenced = remaining.Where(item => item.Id != account.Id)
            .Select(item => TryResolveAccountImagePath(item.ImagePath)).OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        // 2. Candidates: the currently referenced image, plus old images belonging to the account according to the naming rules (the account ID has passed format verification and does not contain wildcards)
        var directory = Path.Combine(RootDirectory, AccountImageDirectoryName);
        var candidates = new List<string>();
        if (TryResolveAccountImagePath(account.ImagePath) is { } current && File.Exists(current))
            candidates.Add(current);
        if (Directory.Exists(directory))
            candidates.AddRange(Directory.EnumerateFiles(directory, account.Id + "-*.png")
                .Where(path => string.Equals(Path.GetExtension(path), ".png", StringComparison.OrdinalIgnoreCase))
                .Select(path => TryResolveAccountImagePath(Path.Combine(AccountImageDirectoryName, Path.GetFileName(path))))
                .OfType<string>());
        return candidates.Distinct(StringComparer.OrdinalIgnoreCase).Where(path => !referenced.Contains(path)).ToArray();
    }

    /// <summary>Resolve the relative path of the account picture into a complete path; if it is empty or not in the account picture directory, it returns null and does not throw an exception. </summary>
    /// <param name="relativePath">Image path </param> relative to User/Pulonia
    private string? TryResolveAccountImagePath(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
            return null;
        try { return GetAccountImagePath(relativePath); }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>Is it possible to use a password for the login method? The automatic method uses the password as a backup after the picture and list text. </summary>
    /// <param name="mode">Account login method</param>
    private static bool UsesPassword(PuloniaGenshinAccountLoginMode mode)
        => mode is PuloniaGenshinAccountLoginMode.Automatic or PuloniaGenshinAccountLoginMode.Password;

    /// <summary>Account pinned Windows credentials target name. </summary>
    /// <param name="accountId">Account ID</param>
    internal static string GetCredentialTarget(string accountId) => CredentialTargetPrefix + accountId;

    /// <summary>
    /// Read the durable directory; if the file does not exist, it will return to the initial directory that has not yet been written to the disk (only used in the save process). If it is damaged, an error will be clearly reported, and it cannot be secretly changed to a new directory.
    /// </summary>
    private async Task<PuloniaGenshinAccountSettings> ReadAccountSettingsAsync(CancellationToken ct)
    {
        var json = await ReadIfExistsAsync(AccountSettingsPath, ct).ConfigureAwait(false);
        var settings = json is not null
            ? PuloniaTaskJson.Read<PuloniaGenshinAccountSettings>(json)
            : PuloniaGenshinAccountSettings.CreateInitial(PuloniaServerTime.GetDefaultServerTimeZone());
        ValidateAccountSettings(settings);
        return settings;
    }

    /// <summary>
    /// If the account directory does not exist, create an initial directory containing only "My Account" and save it to disk. If it exists, read it directly. The caller must hold <see cref="_gate"/> and the write lock.
    /// </summary>
    /// <param name="ct">Cancel token</param>
    /// <returns>Saved Account Directory</returns>
    private async Task<PuloniaGenshinAccountSettings> EnsureAccountSettingsCoreAsync(CancellationToken ct)
    {
        // While waiting for the write lock, other processes may have created the directory and recheck after obtaining the write lock.
        if (File.Exists(AccountSettingsPath))
            return await ReadAccountSettingsAsync(ct).ConfigureAwait(false);
        var initial = PuloniaGenshinAccountSettings.CreateInitial(PuloniaServerTime.GetDefaultServerTimeZone());
        ValidateAccountSettings(initial);
        await WriteAtomicallyAsync(AccountSettingsPath, PuloniaTaskJson.Write(initial), ct).ConfigureAwait(false);
        return initial;
    }

    /// <summary>
    /// Verify the structure according to the account directory rules: format version, at least one account, ID is not repeated, name is required and not repeated,
    /// The UID should be empty or complete 9 to 10 digits and not repeated. At most one account has no UID. The server time zone and login method are valid.
    /// </summary>
    /// <param name="settings">Directory to be verified</param>
    /// <exception cref="InvalidOperationException">The directory is illegal, the message can be displayed directly to the user</exception>
    internal static void ValidateAccountSettings(PuloniaGenshinAccountSettings settings)
    {
        if (settings.SchemaVersion != PuloniaGenshinAccountSettings.CurrentSchemaVersion)
            throw new InvalidOperationException($"Account directory format version {settings.SchemaVersion} is not supported.");
        if (settings.Revision < 0 || settings.Accounts is null || settings.Accounts.Any(a => a is null))
            throw new InvalidOperationException("The account directory format is invalid.");
        if (settings.Accounts.Count == 0)
            throw new InvalidOperationException("The account directory requires at least one account.");
        if (settings.Accounts.Select(a => a.Id).Distinct(StringComparer.Ordinal).Count() != settings.Accounts.Count)
            throw new InvalidOperationException("Account identities cannot be repeated.");
        var names = new HashSet<string>(StringComparer.Ordinal);
        var uids = new HashSet<string>(StringComparer.Ordinal);
        PuloniaGenshinAccountProfile? withoutUid = null;
        foreach (var account in settings.Accounts)
        {
            PuloniaTaskValidator.ValidateId(account.Id, "account/id");
            if (string.IsNullOrWhiteSpace(account.Name))
                throw new InvalidOperationException("Account name cannot be empty.");
            if (!Enum.IsDefined(account.LoginMode) || account.ListText is null)
                throw new InvalidOperationException($"The login method for account '{account.Name}' is invalid.");
            if (!Enum.IsDefined(account.ServerTimeZone))
                throw new InvalidOperationException($"The server time zone for account '{account.Name}' is invalid.");
            if (!names.Add(account.Name.Trim()))
                throw new InvalidOperationException($"The account name '{account.Name.Trim()}' is repeated. Please give each account a different name.");
            if (account.Uid is null)
            {
                // UID can be left blank for at most one account (initial "My Account"); subsequent accounts added must be filled in.
                if (withoutUid is not null)
                    throw new InvalidOperationException(
                        $"Accounts '{withoutUid.Name}' and '{account.Name}' have no UID filled in; at most one account in the directory can have no UID filled in.");
                withoutUid = account;
            }
            else if (!Regex.IsMatch(account.Uid, "^[0-9]{9,10}\\z"))
                throw new InvalidOperationException($"The UID for account '{account.Name}' needs to be a full 9 or 10 digit number.");
            else if (!uids.Add(account.Uid))
                throw new InvalidOperationException($"UID {account.Uid} has been used for other accounts, and only one account can be created with the same UID.");
        }
    }

    /// <summary>Resolve the account picture path and only allow access to files in the account picture directory. </summary>
    public string GetAccountImagePath(string relativePath)
    {
        var directory = Path.GetFullPath(Path.Combine(RootDirectory, AccountImageDirectoryName)) + Path.DirectorySeparatorChar;
        var resolved = Path.GetFullPath(Path.Combine(RootDirectory, relativePath));
        if (!resolved.StartsWith(directory, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("账户图片必须位于 User/Pulonia/account-images 目录。");
        return resolved;
    }

    /// <summary>
    /// Create a new image for the account <c>account-images\&lt;Account ID&gt;-&lt;yyyyMMdd-HHmmss&gt;.png</c>, and return the path relative to User/Pulonia.
    /// When the file with the same name already exists, append <c>-2</c>, <c>-3</c>...; create it exclusively and never overwrite existing files.
    /// </summary>
    /// <remarks>
    /// Each time the image file is created and not overwritten, the content of the old image referenced by the existing running snapshot will not change, so the running snapshot only needs to record the ImagePath.
    /// No more saving copies of versions or reviewing content fingerprints before running. Old pictures that were replaced while the account is still there will not be cleared; when the account is deleted,
    /// After saving the directory, delete the images that are no longer referenced by it (see <see cref="DeleteRemovedAccountImages"/>).
    /// Automatic collection and manual import share this method.
    /// </remarks>
    /// <param name="accountId">The account ID to which the picture belongs, as the file name prefix </param>
    /// <param name="png">PNG encoded image content</param>
    /// <param name="ct">Cancel token</param>
    public async Task<string> CreateAccountImageAsync(string accountId, byte[] png, CancellationToken ct = default)
    {
        PuloniaTaskValidator.ValidateId(accountId, "account/id");
        ArgumentNullException.ThrowIfNull(png);
        Directory.CreateDirectory(Path.Combine(RootDirectory, AccountImageDirectoryName));
        var baseName = accountId + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        for (var index = 1; ; index++)
        {
            ct.ThrowIfCancellationRequested();
            // The first candidate does not have a sequence number. If the candidate has the same name, it will be tried sequentially starting from -2.
            var fileName = (index == 1 ? baseName : baseName + "-" + index.ToString(CultureInfo.InvariantCulture)) + ".png";
            var relative = Path.Combine(AccountImageDirectoryName, fileName);
            var path = GetAccountImagePath(relative);
            FileStream stream;
            try { stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None); }
            catch (IOException) when (File.Exists(path)) { continue; }
            try
            {
                using (stream)
                {
                    await stream.WriteAsync(png, ct).ConfigureAwait(false);
                    stream.Flush(true);
                }
            }
            catch
            {
                // The file has just been created exclusively by this method and has not yet been referenced by any account; incomplete files are deleted when writing is interrupted, and manual cleaning is left until deletion fails.
                try { File.Delete(path); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                throw;
            }
            return relative;
        }
    }
}
