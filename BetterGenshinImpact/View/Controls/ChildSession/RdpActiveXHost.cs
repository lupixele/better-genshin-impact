using System;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using BetterGenshinImpact.Service.ChildSession;
using DrawingSize = System.Drawing.Size;

namespace BetterGenshinImpact.View.Controls.ChildSession;

internal sealed class RdpActiveXHost : AxHost
{
    // Windows 10+ comes with a non-scriptable RDP ActiveX control (MsRdpClient10).
    private const string RdpClientClsid = "A0C63C30-F08D-4AB4-907C-34905D770C7D";
    private const short VariantFalse = 0;
    private const short VariantTrue = -1;
    private const int RedirectAudioToClient = 0;
    private const int DisableRemoteAudio = 2;
    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(1);

    private static readonly RemoteKey LeftWindowsKey = new(0x5B, IsExtended: true);
    private static readonly RemoteKey DKey = new(0x20, IsExtended: false);
    private static readonly RemoteKey TabKey = new(0x0F, IsExtended: false);
    private ConnectionPointCookie? _eventCookie;
    private RdpEventSink? _eventSink;
    private bool _connectionAttemptInProgress;
    private bool _connectionFailureReported;
    private ChildSessionConnectionFailedEventArgs? _lastConnectionDiagnostic;
    private bool _disconnectRequested;
    private bool _sendSystemShortcutsToRemote = true;
    private bool _audioMuted;
    private DrawingSize? _pendingReconnectDesktopSize;
    private bool _smartSizingEnabled = true;
    private bool _inputBlocked;
    private ChildSessionCredential? _credential;
    private bool _credentialApplied;
    private bool _credentialUsedForCurrentAttempt;

    internal event EventHandler<ChildSessionConnectionFailedEventArgs>? ConnectionFailed;

    internal event EventHandler? LoginCompleted;

    internal ChildSessionConnectionFailedEventArgs? LastConnectionDiagnostic =>
        _lastConnectionDiagnostic;

    internal RdpActiveXHost()
        : base(RdpClientClsid)
    {
        Dock = DockStyle.Fill;
    }

    internal int ConnectedState
    {
        get
        {
            if (!IsHandleCreated)
            {
                return 0;
            }

            return Convert.ToInt32(
                GetComProperty(GetRequiredOcx(), "Connected"),
                CultureInfo.InvariantCulture);
        }
    }

    internal void ConnectToChildSession(DrawingSize desktopSize)
    {
        if (ConnectedState != 0)
        {
            return;
        }

        ChildSessionNativeMethods.ClearRdpInputWindowCache(Handle);
        var client = GetRequiredOcx();
        var width = Math.Clamp(desktopSize.Width, 200, 8192);
        var height = Math.Clamp(desktopSize.Height, 200, 8192);

        SetComProperty(client, "Server", "localhost");
        SetComProperty(client, "DesktopWidth", width);
        SetComProperty(client, "DesktopHeight", height);
        SetComProperty(client, "ColorDepth", 32);
        SetComProperty(client, "ConnectingText", "Creating BetterGI desktop clone...");
        SetComProperty(client, "DisconnectedText", "BetterGI desktop clone has been disconnected");

        var securedSettings = GetComProperty(client, "SecuredSettings2")
            ?? throw new COMException("RDP ActiveX did not return SecuredSettings2.");
        RunComStep("Set the system key combination sending location", () =>
            SetComProperty(
                securedSettings,
                "KeyboardHookMode",
                _sendSystemShortcutsToRemote ? 1 : 0));
        RunComStep("Set up remote audio redirection", () =>
            SetComProperty(
                securedSettings,
                "AudioRedirectionMode",
                _audioMuted ? DisableRemoteAudio : RedirectAudioToClient));

        var advancedSettings = GetComProperty(client, "AdvancedSettings7")
            ?? throw new COMException("RDP ActiveX did not return AdvancedSettings7.");
        RunComStep("Set RDP connection port", () =>
            SetComProperty(
                advancedSettings,
                "RDPPort",
                ChildSessionNativeMethods.GetConfiguredRdpPort()));
        RunComStep("Enable CredSSP", () =>
            SetComProperty(advancedSettings, "EnableCredSspSupport", true));
        RunComStep("Enable remote Windows key", () =>
            SetComProperty(advancedSettings, "EnableWindowsKey", 1));
        RunComStep("Set display zoom", () =>
            SetComProperty(advancedSettings, "SmartSizing", _smartSizingEnabled));

        object connectToChildSession = true;
        RunComStep("Set ConnectToChildSession", () =>
        {
            var extendedSettings = (IMsRdpExtendedSettings)client;
            TrySetExtendedProperty(extendedSettings, "EnableZoom", true);
            extendedSettings.set_Property("ConnectToChildSession", ref connectToChildSession);
        });

        ApplyCredential(client);

        _connectionAttemptInProgress = true;
        _connectionFailureReported = false;
        _lastConnectionDiagnostic = null;
        _disconnectRequested = false;
        try
        {
            RunComStep("Call RDP Connect()", () => InvokeComMethod(client, "Connect"));
        }
        catch
        {
            _connectionAttemptInProgress = false;
            throw;
        }
    }

    internal void SendShowDesktopShortcut()
    {
        KeyStroke[] strokes =
        [
            new KeyStroke(LeftWindowsKey, IsKeyUp: false),
            new KeyStroke(DKey, IsKeyUp: false),
            new KeyStroke(DKey, IsKeyUp: true),
            new KeyStroke(LeftWindowsKey, IsKeyUp: true)
        ];

        SendShortcut(strokes, "Win+D");
    }

    internal void SendTaskViewShortcut()
    {
        KeyStroke[] strokes =
        [
            new KeyStroke(LeftWindowsKey, IsKeyUp: false),
            new KeyStroke(TabKey, IsKeyUp: false),
            new KeyStroke(TabKey, IsKeyUp: true),
            new KeyStroke(LeftWindowsKey, IsKeyUp: true)
        ];

        SendShortcut(strokes, "Win+Tab");
    }

    internal void SetSmartSizing(bool enabled)
    {
        _smartSizingEnabled = enabled;
        if (!IsHandleCreated)
        {
            return;
        }

        var advancedSettings = GetComProperty(GetRequiredOcx(), "AdvancedSettings7")
            ?? throw new COMException("RDP ActiveX did not return AdvancedSettings7.");
        RunComStep("Set display zoom", () =>
            SetComProperty(advancedSettings, "SmartSizing", enabled));
    }

    internal void SetSendSystemShortcutsToRemote(bool enabled)
    {
        _sendSystemShortcutsToRemote = enabled;
    }

    internal void SetAudioMuted(bool muted)
    {
        _audioMuted = muted;
    }

    /// <summary>
    /// Set the login credentials to be used for the next connection; if null, hand it back to RDP for processing (current login credentials or pop-up password box).
    /// </summary>
    internal void SetCredential(ChildSessionCredential? credential)
    {
        _credential = credential;
    }

    private void ApplyCredential(object client)
    {
        _credentialUsedForCurrentAttempt = false;
        if (_credential is { } credential)
        {
            RunComStep("Set login username", () =>
                SetComProperty(client, "UserName", credential.UserName));
            RunComStep("Set login password", () =>
                ((IMsRdpClientNonScriptable)client).put_ClearTextPassword(credential.Password));
            _credentialApplied = true;
            _credentialUsedForCurrentAttempt = true;
            return;
        }

        if (!_credentialApplied)
        {
            return;
        }

        // Cleared saved credentials: Clear the username and password previously written into the control and restore the default login method.
        try
        {
            ((IMsRdpClientNonScriptable)client).ResetPassword();
            SetComProperty(client, "UserName", string.Empty);
        }
        catch (Exception exception) when (exception is COMException
                                              or TargetInvocationException
                                              or InvalidCastException)
        {
            // Failure to clean up does not affect the connection, and RDP will prompt itself when the credentials are invalid.
        }

        _credentialApplied = false;
    }

    /// <summary>
    /// Block or restore the mouse and keyboard input of the local computer into the desktop clone. Expect the state to be remembered,
    /// Reapplied by ChildSessionService after each connection login.
    /// </summary>
    internal void SetInputBlocked(bool blocked)
    {
        _inputBlocked = blocked;
        if (!IsHandleCreated)
        {
            return;
        }

        ChildSessionNativeMethods.SetRdpInputWindowEnabled(Handle, !blocked);
    }

    internal void ReconnectToChildSession(DrawingSize desktopSize)
    {
        if (_disconnectRequested || _pendingReconnectDesktopSize.HasValue)
        {
            _pendingReconnectDesktopSize = desktopSize;
            return;
        }

        if (ConnectedState == 0)
        {
            ConnectToChildSession(desktopSize);
            return;
        }

        _pendingReconnectDesktopSize = desktopSize;
        try
        {
            if (!DisconnectCore())
            {
                _pendingReconnectDesktopSize = null;
                ConnectToChildSession(desktopSize);
            }
        }
        catch
        {
            _pendingReconnectDesktopSize = null;
            throw;
        }
    }

    internal void DisconnectSession()
    {
        _pendingReconnectDesktopSize = null;
        _ = DisconnectCore();
    }

    private bool DisconnectCore()
    {
        if (IsHandleCreated)
        {
            ChildSessionNativeMethods.ClearRdpInputWindowCache(Handle);
        }

        if (ConnectedState == 0)
        {
            return false;
        }

        _disconnectRequested = true;
        try
        {
            InvokeComMethod(GetRequiredOcx(), "Disconnect");
            return true;
        }
        catch
        {
            _disconnectRequested = false;
            throw;
        }
    }

    internal bool IsInputWindowFocused()
    {
        return ConnectedState == 1
               && ChildSessionNativeMethods.IsRdpInputWindowFocused(Handle);
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        if (IsHandleCreated)
        {
            ChildSessionNativeMethods.ClearRdpInputWindowCache(Handle);
        }

        base.OnHandleDestroyed(e);
    }

    protected override void CreateSink()
    {
        base.CreateSink();

        _eventSink = new RdpEventSink(this);
        _eventCookie = new ConnectionPointCookie(
            GetOcx(),
            _eventSink,
            typeof(IMsTscAxEvents));
    }

    protected override void DetachSink()
    {
        try
        {
            _eventCookie?.Disconnect();
            _eventCookie = null;
            _eventSink = null;
        }
        finally
        {
            base.DetachSink();
        }
    }

    private void SendShortcut(KeyStroke[] strokes, string displayName)
    {
        if (ConnectedState != 1)
        {
            throw new InvalidOperationException(
                $"The desktop clone is not fully connected and cannot send {displayName}.");
        }

        // The key combination is explicitly initiated by the caller. The input window is briefly restored during sending, and returns to the shielded state immediately after sending.
        if (_inputBlocked)
        {
            ChildSessionNativeMethods.SetRdpInputWindowEnabled(Handle, true);
        }

        try
        {
            if (!ChildSessionNativeMethods.TryFocusRdpInputWindow(Handle))
            {
                throw new InvalidOperationException("Unable to switch keyboard focus to desktop clone.");
            }

            RunComStep($"Send {displayName} to Child Session", () => SendKeyStrokes(strokes));
        }
        finally
        {
            if (_inputBlocked)
            {
                ChildSessionNativeMethods.SetRdpInputWindowEnabled(Handle, false);
            }
        }
    }

    private void SendKeyStrokes(KeyStroke[] strokes)
    {
        var keyUpStates = new short[strokes.Length];
        var keyData = new int[strokes.Length];

        for (var index = 0; index < strokes.Length; index++)
        {
            var stroke = strokes[index];
            keyUpStates[index] = stroke.IsKeyUp ? VariantTrue : VariantFalse;
            keyData[index] = CreateRdpScanCode(stroke.Key);
        }

        var nonScriptableClient = (IMsRdpClientNonScriptable)GetRequiredOcx();
        nonScriptableClient.SendKeys(
            strokes.Length,
            ref keyUpStates[0],
            ref keyData[0]);
    }

    private static int CreateRdpScanCode(RemoteKey key)
    {
        const int extendedScanCodeFlag = 0x0100;
        return key.ScanCode | (key.IsExtended ? extendedScanCodeFlag : 0);
    }

    private void OnLoginComplete()
    {
        _connectionAttemptInProgress = false;
        _connectionFailureReported = false;
        _lastConnectionDiagnostic = null;
        LoginCompleted?.Invoke(this, EventArgs.Empty);
    }

    private void OnDisconnected(int disconnectReason)
    {
        var failedWhileConnecting = _connectionAttemptInProgress;
        _connectionAttemptInProgress = false;

        if (_disconnectRequested)
        {
            _disconnectRequested = false;
            if (_pendingReconnectDesktopSize.HasValue && !IsDisposed && !Disposing)
            {
                try
                {
                    BeginInvoke(new Action(ConnectPendingReconnect));
                }
                catch (InvalidOperationException)
                {
                    _pendingReconnectDesktopSize = null;
                }
            }
            return;
        }

        var extendedDisconnectReason = TryGetExtendedDisconnectReason();
        if (_connectionFailureReported
            || (!failedWhileConnecting
                && IsNormalDisconnect(disconnectReason, extendedDisconnectReason)))
        {
            return;
        }

        var errorDescription = TryGetErrorDescription(
            disconnectReason,
            extendedDisconnectReason);
        var failureTitle = failedWhileConnecting
            ? "RDP connection failed"
            : "RDP connection unexpectedly dropped";
        var message = string.IsNullOrWhiteSpace(errorDescription)
            ? $"{failureTitle}. \n\nDisconnection reason: {FormatErrorCode(disconnectReason)}\nExtension reason: {FormatErrorCode(extendedDisconnectReason)}"
            : $"{failureTitle}: {errorDescription}\n\nDisconnection reason: {FormatErrorCode(disconnectReason)}\nExtension reason: {FormatErrorCode(extendedDisconnectReason)}";

        ReportConnectionFailure(
            message,
            disconnectReason,
            extendedDisconnectReason,
            credentialRejected: failedWhileConnecting
                                && _credentialUsedForCurrentAttempt
                                && IsCredentialRejectedDisconnect(disconnectReason));
    }

    private async void ConnectPendingReconnect()
    {
        await Task.Delay(ReconnectDelay);

        var desktopSize = _pendingReconnectDesktopSize;
        _pendingReconnectDesktopSize = null;
        if (!desktopSize.HasValue || IsDisposed || Disposing)
        {
            return;
        }

        try
        {
            ConnectToChildSession(desktopSize.Value);
        }
        catch (Exception exception) when (exception is COMException
                                              or TargetInvocationException
                                              or InvalidOperationException)
        {
            var actualException = exception.GetBaseException();
            var errorCode = actualException is COMException comException
                ? comException.ErrorCode
                : 0;
            ReportConnectionFailure(
                $"RDP auto-reconnect failed: {actualException.Message}",
                errorCode);
        }
    }

    private void OnFatalError(int errorCode)
    {
        _connectionAttemptInProgress = false;
        if (_disconnectRequested)
        {
            return;
        }

        ReportConnectionFailure(
            $"RDP client fatal error: {GetFatalErrorDescription(errorCode)}\n\nError code: {FormatErrorCode(errorCode)}",
            errorCode);
    }

    private void OnLogonError(int errorCode)
    {
        if (_disconnectRequested)
        {
            return;
        }

        var message =
            $"RDP login phase: {GetLogonErrorDescription(errorCode)}\n\n Error code: {FormatErrorCode(errorCode)}";
        if (IsNonTerminalLogonEvent(errorCode))
        {
            _lastConnectionDiagnostic =
                new ChildSessionConnectionFailedEventArgs(message, errorCode);
            return;
        }

        _connectionAttemptInProgress = false;
        ReportConnectionFailure(
            message.Replace("RDP login phase:", "RDP login failed:", StringComparison.Ordinal),
            errorCode,
            credentialRejected: _credentialUsedForCurrentAttempt
                                && IsCredentialRejectedLogonError(errorCode));
    }

    private int TryGetExtendedDisconnectReason()
    {
        try
        {
            return Convert.ToInt32(
                GetComProperty(GetRequiredOcx(), "ExtendedDisconnectReason"),
                CultureInfo.InvariantCulture);
        }
        catch (Exception exception) when (exception is COMException
                                              or TargetInvocationException
                                              or InvalidOperationException)
        {
            return 0;
        }
    }

    private string? TryGetErrorDescription(
        int disconnectReason,
        int extendedDisconnectReason)
    {
        try
        {
            return Convert.ToString(
                InvokeComMethod(
                    GetRequiredOcx(),
                    "GetErrorDescription",
                    disconnectReason,
                    extendedDisconnectReason),
                CultureInfo.CurrentCulture);
        }
        catch (Exception exception) when (exception is COMException
                                              or TargetInvocationException
                                              or InvalidOperationException)
        {
            return null;
        }
    }

    private void ReportConnectionFailure(
        string message,
        int errorCode,
        int? extendedErrorCode = null,
        bool credentialRejected = false)
    {
        if (_connectionFailureReported)
        {
            return;
        }

        _connectionFailureReported = true;
        ConnectionFailed?.Invoke(
            this,
            new ChildSessionConnectionFailedEventArgs(
                message,
                errorCode,
                extendedErrorCode,
                credentialRejected));
    }

    private static bool IsCredentialRejectedDisconnect(int disconnectReason)
    {
        // 0x807: Login failed (wrong username or password); 0xA07: The user does not exist.
        return disconnectReason is 0x807 or 0xA07;
    }

    private static bool IsCredentialRejectedLogonError(int errorCode)
    {
        return errorCode is 0 or unchecked((int)0xC000006D);
    }

    private static bool IsNormalDisconnect(
        int disconnectReason,
        int extendedDisconnectReason)
    {
        // 1 to 3 respectively indicate local active disconnection, remote user disconnection and server active disconnection, which are not connection errors.
        // Extension reasons 1 and 2 indicate API active disconnection and API active logout respectively.
        return disconnectReason is 1 or 2 or 3
               && extendedDisconnectReason is 0 or 1 or 2;
    }

    private static string FormatErrorCode(int errorCode)
    {
        return $"{errorCode} (0x{unchecked((uint)errorCode):X8})";
    }

    private static string GetFatalErrorDescription(int errorCode)
    {
        return errorCode switch
        {
            0 => "An unknown error occurred.",
            1 => "An internal error(1) occurred.",
            2 => "Insufficient memory.",
            3 => "Unable to create RDP window.",
            4 => "An internal error(2) occurred.",
            5 => "The RDP client entered an invalid state.",
            6 => "An internal error occurred (4).",
            7 => "An unrecoverable error occurred while establishing the client connection.",
            100 => "Windows Sockets initialization failed.",
            _ => "An unrecognized fatal error occurred."
        };
    }

    private static string GetLogonErrorDescription(int errorCode)
    {
        return errorCode switch
        {
            -7 => "Winlogon is displaying the 'Refuse to disconnect existing session' dialog box.",
            -6 => "Winlogon is displaying the 'No permissions' dialog box.",
            -5 => "Winlogon is showing session contention options.",
            -4 => "Winlogon is showing reconnect options.",
            -3 => "Winlogon has silently terminated the login.",
            -1 => "Access denied.",
            0 => "Invalid login credentials.",
            1 => "The password has expired and must be changed first.",
            2 => "An error occurred during login or post-login processing.",
            3 => "RDP client is showing login warning.",
            unchecked((int)0xC000006D) => "The username or authentication information is invalid.",
            unchecked((int)0xC000006E) => "Authentication is subject to user account restrictions.",
            unchecked((int)0xC0000224) => "The password has expired and must be changed first.",
            _ => "An unrecognized error or event occurred during the login phase."
        };
    }

    private static bool IsNonTerminalLogonEvent(int errorCode)
    {
        // These codes indicate that the login is continuing or that ActiveX is displaying interactive options and should not be prematurely determined to be a failed connection.
        return errorCode is -5 or -4 or -2 or 3;
    }

    private object GetRequiredOcx()
    {
        if (!IsHandleCreated)
        {
            // WindowsFormsHost will be collapsed when it is not connected to the empty state, and ordinary CreateControl() will skip creation because it is invisible.
            // Reading the Handle ignores visibility and forces AxHost to create the underlying window and ActiveX instance.
            _ = Handle;
        }

        return GetOcx()
               ?? throw new InvalidOperationException(
                   "The RDP ActiveX control has not completed initialization and cannot access the COM instance.");
    }

    private static object? GetComProperty(object target, string propertyName)
    {
        return target.GetType().InvokeMember(
            propertyName,
            BindingFlags.GetProperty,
            binder: null,
            target,
            args: null,
            CultureInfo.InvariantCulture);
    }

    private static void SetComProperty(object target, string propertyName, object value)
    {
        target.GetType().InvokeMember(
            propertyName,
            BindingFlags.SetProperty,
            binder: null,
            target,
            [value],
            CultureInfo.InvariantCulture);
    }

    private static void TrySetExtendedProperty(
        IMsRdpExtendedSettings extendedSettings,
        string propertyName,
        object value)
    {
        try
        {
            extendedSettings.set_Property(propertyName, ref value);
        }
        catch (COMException)
        {
            // Older versions of MsTscAx may not support this extended attribute and continue to use the original display behavior.
        }
    }

    private static object? InvokeComMethod(object target, string methodName, params object[]? args)
    {
        return target.GetType().InvokeMember(
            methodName,
            BindingFlags.InvokeMethod,
            binder: null,
            target,
            args,
            CultureInfo.InvariantCulture);
    }

    private static void RunComStep(string stepName, Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception)
        {
            var actualException = exception.GetBaseException();
            if (actualException is COMException comException)
            {
                throw new COMException(
                    $"{stepName}Failed: {comException.Message}",
                    comException.ErrorCode);
            }

            throw;
        }
    }

    [ComImport]
    [Guid("336D5562-EFA8-482E-8CB3-C5C0FC7A7DB6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
    [TypeLibType(TypeLibTypeFlags.FDispatchable)]
    private interface IMsTscAxEvents
    {
        [DispId(1)]
        void OnConnecting();

        [DispId(2)]
        void OnConnected();

        [DispId(3)]
        void OnLoginComplete();

        [DispId(4)]
        void OnDisconnected([In] int disconnectReason);

        [DispId(5)]
        void OnEnterFullScreenMode();

        [DispId(6)]
        void OnLeaveFullScreenMode();

        [DispId(7)]
        void OnChannelReceivedData(
            [In, MarshalAs(UnmanagedType.BStr)] string channelName,
            [In, MarshalAs(UnmanagedType.BStr)] string data);

        [DispId(8)]
        void OnRequestGoFullScreen();

        [DispId(9)]
        void OnRequestLeaveFullScreen();

        [DispId(10)]
        void OnFatalError([In] int errorCode);

        [DispId(11)]
        void OnWarning([In] int warningCode);

        [DispId(12)]
        void OnRemoteDesktopSizeChange([In] int width, [In] int height);

        [DispId(13)]
        void OnIdleTimeoutNotification();

        [DispId(14)]
        void OnRequestContainerMinimize();

        [DispId(15)]
        void OnConfirmClose([Out] out bool allowClose);

        [DispId(16)]
        void OnReceivedTSPublicKey(
            [In, MarshalAs(UnmanagedType.BStr)] string publicKey,
            [Out] out bool continueLogon);

        [DispId(17)]
        void OnAutoReconnecting(
            [In] int disconnectReason,
            [In] int attemptCount,
            [Out] out AutoReconnectContinueState continueStatus);

        [DispId(18)]
        void OnAuthenticationWarningDisplayed();

        [DispId(19)]
        void OnAuthenticationWarningDismissed();

        [DispId(20)]
        void OnRemoteProgramResult(
            [In, MarshalAs(UnmanagedType.BStr)] string remoteProgram,
            [In] RemoteProgramResult error,
            [In] bool isExecutable);

        [DispId(21)]
        void OnRemoteProgramDisplayed(
            [In] bool displayed,
            [In] uint displayInformation);

        [DispId(29)]
        void OnRemoteWindowDisplayed(
            [In] bool displayed,
            [In] ref RemotableHandle windowHandle,
            [In] RemoteWindowDisplayedAttribute windowAttribute);

        [DispId(22)]
        void OnLogonError([In] int errorCode);

        [DispId(23)]
        void OnFocusReleased([In] int direction);

        [DispId(24)]
        void OnUserNameAcquired(
            [In, MarshalAs(UnmanagedType.BStr)] string userName);

        [DispId(26)]
        void OnMouseInputModeChanged([In] bool isRelativeMouseMode);

        [DispId(28)]
        void OnServiceMessageReceived(
            [In, MarshalAs(UnmanagedType.BStr)] string serviceMessage);

        [DispId(30)]
        void OnConnectionBarPullDown();

        [DispId(32)]
        void OnNetworkStatusChanged(
            [In] uint qualityLevel,
            [In] int bandwidth,
            [In] int roundTripTime);

        [DispId(35)]
        void OnDevicesButtonPressed();

        [DispId(33)]
        void OnAutoReconnected();

        [DispId(34)]
        void OnAutoReconnecting2(
            [In] int disconnectReason,
            [In] bool networkAvailable,
            [In] int attemptCount,
            [In] int maxAttemptCount);
    }

    [ComVisible(true)]
    [ClassInterface(ClassInterfaceType.None)]
    private sealed class RdpEventSink(RdpActiveXHost owner) : IMsTscAxEvents
    {
        public void OnConnecting()
        {
        }

        public void OnConnected()
        {
        }

        public void OnLoginComplete()
        {
            owner.OnLoginComplete();
        }

        public void OnDisconnected(int disconnectReason)
        {
            owner.OnDisconnected(disconnectReason);
        }

        public void OnEnterFullScreenMode()
        {
        }

        public void OnLeaveFullScreenMode()
        {
        }

        public void OnChannelReceivedData(string channelName, string data)
        {
        }

        public void OnRequestGoFullScreen()
        {
        }

        public void OnRequestLeaveFullScreen()
        {
        }

        public void OnFatalError(int errorCode)
        {
            owner.OnFatalError(errorCode);
        }

        public void OnWarning(int warningCode)
        {
        }

        public void OnRemoteDesktopSizeChange(int width, int height)
        {
        }

        public void OnIdleTimeoutNotification()
        {
        }

        public void OnRequestContainerMinimize()
        {
        }

        public void OnConfirmClose(out bool allowClose)
        {
            allowClose = true;
        }

        public void OnReceivedTSPublicKey(
            string publicKey,
            out bool continueLogon)
        {
            continueLogon = true;
        }

        public void OnAutoReconnecting(
            int disconnectReason,
            int attemptCount,
            out AutoReconnectContinueState continueStatus)
        {
            continueStatus = AutoReconnectContinueState.Automatic;
        }

        public void OnAuthenticationWarningDisplayed()
        {
        }

        public void OnAuthenticationWarningDismissed()
        {
        }

        public void OnRemoteProgramResult(
            string remoteProgram,
            RemoteProgramResult error,
            bool isExecutable)
        {
        }

        public void OnRemoteProgramDisplayed(
            bool displayed,
            uint displayInformation)
        {
        }

        public void OnRemoteWindowDisplayed(
            bool displayed,
            ref RemotableHandle windowHandle,
            RemoteWindowDisplayedAttribute windowAttribute)
        {
        }

        public void OnLogonError(int errorCode)
        {
            owner.OnLogonError(errorCode);
        }

        public void OnFocusReleased(int direction)
        {
        }

        public void OnUserNameAcquired(string userName)
        {
        }

        public void OnMouseInputModeChanged(bool isRelativeMouseMode)
        {
        }

        public void OnServiceMessageReceived(string serviceMessage)
        {
        }

        public void OnConnectionBarPullDown()
        {
        }

        public void OnNetworkStatusChanged(
            uint qualityLevel,
            int bandwidth,
            int roundTripTime)
        {
        }

        public void OnDevicesButtonPressed()
        {
        }

        public void OnAutoReconnected()
        {
            owner.OnLoginComplete();
        }

        public void OnAutoReconnecting2(
            int disconnectReason,
            bool networkAvailable,
            int attemptCount,
            int maxAttemptCount)
        {
        }
    }

    private enum AutoReconnectContinueState
    {
        Automatic,
        Stop,
        Manual
    }

    private enum RemoteProgramResult
    {
        Ok,
        Locked,
        ProtocolError,
        NotInWhitelist,
        NetworkPathDenied,
        FileNotFound,
        Failure,
        HookNotLoaded
    }

    private enum RemoteWindowDisplayedAttribute
    {
        None,
        WindowDisplayed,
        ShellIconDisplayed
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RemotableHandle
    {
        internal int Context;
        internal RemotableHandleUnion Value;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct RemotableHandleUnion
    {
        [FieldOffset(0)]
        internal int InProcessHandle;

        [FieldOffset(0)]
        internal int RemoteHandle;
    }

    [ComImport]
    [Guid("302D8188-0052-4807-806A-362B628F9AC5")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMsRdpExtendedSettings
    {
        void set_Property(
            [In, MarshalAs(UnmanagedType.BStr)] string propertyName,
            [In, MarshalAs(UnmanagedType.Struct)] ref object value);

        [return: MarshalAs(UnmanagedType.Struct)]
        object get_Property([In, MarshalAs(UnmanagedType.BStr)] string propertyName);
    }

    [ComImport]
    [Guid("2F079C4C-87B2-4AFD-97AB-20CDB43038AE")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMsRdpClientNonScriptable
    {
        void put_ClearTextPassword([In, MarshalAs(UnmanagedType.BStr)] string value);

        void put_PortablePassword([In, MarshalAs(UnmanagedType.BStr)] string value);

        [return: MarshalAs(UnmanagedType.BStr)]
        string get_PortablePassword();

        void put_PortableSalt([In, MarshalAs(UnmanagedType.BStr)] string value);

        [return: MarshalAs(UnmanagedType.BStr)]
        string get_PortableSalt();

        void put_BinaryPassword([In, MarshalAs(UnmanagedType.BStr)] string value);

        [return: MarshalAs(UnmanagedType.BStr)]
        string get_BinaryPassword();

        void put_BinarySalt([In, MarshalAs(UnmanagedType.BStr)] string value);

        [return: MarshalAs(UnmanagedType.BStr)]
        string get_BinarySalt();

        void ResetPassword();

        void NotifyRedirectDeviceChange(nuint wParam, nint lParam);

        void SendKeys(
            int numKeys,
            [In] ref short keyUpStates,
            [In] ref int keyData);
    }

    private readonly record struct RemoteKey(int ScanCode, bool IsExtended);

    private readonly record struct KeyStroke(RemoteKey Key, bool IsKeyUp);
}
