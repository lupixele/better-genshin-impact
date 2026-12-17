using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace BetterGenshinImpact.Service.ChildSession;

/// <summary>
/// Login credentials for the desktop clone. Some computers (e.g. PIN/Windows Hello login, password credentials not cached)
/// RDP authentication cannot be completed automatically with the current login credentials, and the password box will pop up every time you connect;
/// After saving once, BetterGI directly provides it to the RDP control when connecting.
/// </summary>
internal sealed record ChildSessionCredential(string UserName, string Password);

/// <summary>
/// Save the desktop clone credentials in Windows Credential Manager (current user, local machine) and do not write to the BetterGI configuration file.
/// </summary>
internal static class ChildSessionCredentialStore
{
    private const string TargetName = "BetterGI/ChildSession";
    private const uint CredTypeGeneric = 1;
    private const uint CredPersistLocalMachine = 2;
    private const int ErrorNotFound = 1168;
    private const int ErrorCancelled = 1223;
    private const int ErrorInsufficientBuffer = 122;
    private const int CredUiWinGeneric = 0x1;
    private const int CredPackGenericCredentials = 0x4;
    private const int MaxCredentialFieldLength = 1024;

    public static bool Exists()
    {
        return TryRead() is not null;
    }

    public static ChildSessionCredential? TryRead()
    {
        if (!CredRead(TargetName, CredTypeGeneric, 0, out var credentialPointer))
        {
            var error = Marshal.GetLastWin32Error();
            if (error == ErrorNotFound)
            {
                return null;
            }

            throw new Win32Exception(error, "Failed to read the saved desktop clone login password.");
        }

        try
        {
            var credential = Marshal.PtrToStructure<NativeCredential>(credentialPointer);
            if (string.IsNullOrEmpty(credential.UserName)
                || credential.CredentialBlob == IntPtr.Zero
                || credential.CredentialBlobSize == 0)
            {
                return null;
            }

            var password = Marshal.PtrToStringUni(
                credential.CredentialBlob,
                (int)credential.CredentialBlobSize / sizeof(char));
            return new ChildSessionCredential(credential.UserName, password);
        }
        finally
        {
            CredFree(credentialPointer);
        }
    }

    public static void Save(ChildSessionCredential credential)
    {
        var passwordBytes = Encoding.Unicode.GetBytes(credential.Password);
        var blob = Marshal.AllocCoTaskMem(Math.Max(passwordBytes.Length, 1));
        try
        {
            Marshal.Copy(passwordBytes, 0, blob, passwordBytes.Length);
            var nativeCredential = new NativeCredential
            {
                Type = CredTypeGeneric,
                TargetName = TargetName,
                Comment = "BetterGI desktop clone login credentials",
                CredentialBlobSize = (uint)passwordBytes.Length,
                CredentialBlob = blob,
                Persist = CredPersistLocalMachine,
                UserName = credential.UserName
            };

            if (!CredWrite(ref nativeCredential, 0))
            {
                throw new Win32Exception(
                    Marshal.GetLastWin32Error(),
                    "Failed to save desktop clone login password to Windows Credential Manager.");
            }
        }
        finally
        {
            ZeroMemory(blob, passwordBytes.Length);
            Array.Clear(passwordBytes);
            Marshal.FreeCoTaskMem(blob);
        }
    }

    public static void Delete()
    {
        if (!CredDelete(TargetName, CredTypeGeneric, 0))
        {
            var error = Marshal.GetLastWin32Error();
            if (error != ErrorNotFound)
            {
                throw new Win32Exception(error, "Failed to delete the saved desktop clone login password.");
            }
        }
    }

    /// <summary>
    /// Default username: the currently logged in Windows account (computer name\username).
    /// </summary>
    public static string GetDefaultUserName()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.Name;
    }

    /// <summary>
    /// The credentials input box that comes with Windows pops up. Returns null when user cancels.
    /// </summary>
    public static ChildSessionCredential? Prompt(IntPtr owner, string? defaultUserName)
    {
        var uiInfo = new CredUiInfo
        {
            Size = Marshal.SizeOf<CredUiInfo>(),
            ParentWindow = owner,
            CaptionText = "BetterGI Virtual Desktop",
            MessageText =
                "Please enter your current Windows account username and password (not your PIN). \n"
                + "The user name of the Microsoft account can be filled in MicrosoftAccount\\your email address. \n"
                + "The password is only saved in the local Windows Credential Manager and is automatically logged in later when connecting to the desktop clone."
        };

        var inBuffer = IntPtr.Zero;
        var inBufferSize = 0;
        if (!string.IsNullOrEmpty(defaultUserName))
        {
            inBuffer = PackUserName(defaultUserName, out inBufferSize);
        }

        var outBuffer = IntPtr.Zero;
        uint outBufferSize = 0;
        try
        {
            uint authPackage = 0;
            var save = false;
            var result = CredUIPromptForWindowsCredentials(
                ref uiInfo,
                0,
                ref authPackage,
                inBuffer,
                (uint)inBufferSize,
                out outBuffer,
                out outBufferSize,
                ref save,
                CredUiWinGeneric);
            if (result == ErrorCancelled)
            {
                return null;
            }

            if (result != 0)
            {
                throw new Win32Exception(result, "Failed to open Windows Credentials input box.");
            }

            var userName = new StringBuilder(MaxCredentialFieldLength);
            var domainName = new StringBuilder(MaxCredentialFieldLength);
            var password = new StringBuilder(MaxCredentialFieldLength);
            var userNameLength = MaxCredentialFieldLength;
            var domainNameLength = MaxCredentialFieldLength;
            var passwordLength = MaxCredentialFieldLength;
            if (!CredUnPackAuthenticationBuffer(
                    0,
                    outBuffer,
                    outBufferSize,
                    userName,
                    ref userNameLength,
                    domainName,
                    ref domainNameLength,
                    password,
                    ref passwordLength))
            {
                throw new Win32Exception(
                    Marshal.GetLastWin32Error(),
                    "Failed to read the entered credentials.");
            }

            var fullUserName = domainName.Length > 0
                ? $"{domainName}\\{userName}"
                : userName.ToString();
            var credential = new ChildSessionCredential(fullUserName.Trim(), password.ToString());
            password.Clear();
            return credential;
        }
        finally
        {
            if (inBuffer != IntPtr.Zero)
            {
                ZeroMemory(inBuffer, inBufferSize);
                Marshal.FreeCoTaskMem(inBuffer);
            }

            if (outBuffer != IntPtr.Zero)
            {
                ZeroMemory(outBuffer, (int)outBufferSize);
                Marshal.FreeCoTaskMem(outBuffer);
            }
        }
    }

    private static IntPtr PackUserName(string userName, out int size)
    {
        size = 0;
        CredPackAuthenticationBuffer(
            CredPackGenericCredentials,
            userName,
            string.Empty,
            IntPtr.Zero,
            ref size);
        if (Marshal.GetLastWin32Error() != ErrorInsufficientBuffer || size <= 0)
        {
            size = 0;
            return IntPtr.Zero;
        }

        var buffer = Marshal.AllocCoTaskMem(size);
        if (CredPackAuthenticationBuffer(
                CredPackGenericCredentials,
                userName,
                string.Empty,
                buffer,
                ref size))
        {
            return buffer;
        }

        Marshal.FreeCoTaskMem(buffer);
        size = 0;
        return IntPtr.Zero;
    }

    private static void ZeroMemory(IntPtr buffer, int size)
    {
        if (buffer == IntPtr.Zero || size <= 0)
        {
            return;
        }

        Marshal.Copy(new byte[size], 0, buffer, size);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NativeCredential
    {
        public uint Flags;
        public uint Type;
        public string TargetName;
        public string? Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias;
        public string UserName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CredUiInfo
    {
        public int Size;
        public IntPtr ParentWindow;
        public string MessageText;
        public string CaptionText;
        public IntPtr Banner;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredRead(
        string targetName,
        uint type,
        uint flags,
        out IntPtr credential);

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredWrite(ref NativeCredential credential, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredDelete(string targetName, uint type, uint flags);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr buffer);

    [DllImport("credui.dll", EntryPoint = "CredUIPromptForWindowsCredentialsW", CharSet = CharSet.Unicode)]
    private static extern int CredUIPromptForWindowsCredentials(
        ref CredUiInfo uiInfo,
        int authError,
        ref uint authPackage,
        IntPtr inAuthBuffer,
        uint inAuthBufferSize,
        out IntPtr outAuthBuffer,
        out uint outAuthBufferSize,
        [MarshalAs(UnmanagedType.Bool)] ref bool save,
        int flags);

    [DllImport("credui.dll", EntryPoint = "CredUnPackAuthenticationBufferW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredUnPackAuthenticationBuffer(
        int flags,
        IntPtr authBuffer,
        uint authBufferSize,
        StringBuilder userName,
        ref int maxUserName,
        StringBuilder domainName,
        ref int maxDomainName,
        StringBuilder password,
        ref int maxPassword);

    [DllImport("credui.dll", EntryPoint = "CredPackAuthenticationBufferW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredPackAuthenticationBuffer(
        int flags,
        string userName,
        string password,
        IntPtr packedCredentials,
        ref int packedCredentialsSize);
}
