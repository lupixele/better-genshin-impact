using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Input.Backends.Win32;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Script.Dependence;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Helpers.Win32;
using BetterGenshinImpact.Pulonia.Models;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using Vanara.PInvoke;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// Port the PC official server process of AccountSwitchStateMachine and SwitchAccountMultipleMode to C#.
/// The caller owns the input lease; all recognition loops share a limited budget, stop hotkeys are not emulated, and JS is not run.
/// </summary>
public sealed class PuloniaGenshinAccountSwitcher(PuloniaTaskStore store) : IPuloniaGenshinAccountSwitcher
{
    /// <summary>The limited total time of the entire login preparation. </summary>
    private static readonly TimeSpan PreparationBudget = TimeSpan.FromSeconds(180);
    /// <summary>Keyboard and mouse response and screenshot refresh waiting time. </summary>
    private const int ResponseDelayMilliseconds = 500;
    /// <summary>The interval prompted by the log window while waiting to enter the main interface. </summary>
    private static readonly TimeSpan WaitingHintInterval = TimeSpan.FromSeconds(15);

    /// <inheritdoc />
    public async Task<string> PrepareAsync(GameRuntime runtime, PuloniaGenshinAccountProfile account, Action switchStarted,
        CancellationToken ct)
    {
        // The branch of the original default account "return when reading any UID" has been deleted: only the designated account with the UID filled in will enter the account preparation.
        if (!Regex.IsMatch(account.Uid ?? "", "^[0-9]{9,10}$"))
            throw new InvalidOperationException("The specified account needs to fill in the complete UID, and cannot be switched by unspecified targets.");
        // Running environments that cannot be switched (Yun Yuanshen, etc.) can still be read-only for verification: the game will still run as usual when the target account is logged in (Overall Design 4.4)
        var unsupportedReason = GetUnsupportedRuntimeReason(runtime);
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(PreparationBudget);
        try
        {
            using var recognition = new PuloniaGenshinAccountRecognition();
            // 1. Verify the current account: When the environment that can be switched is stopped at the Paimon menu or the in-game interface that can be closed, return to the main interface first, and do not press Esc on the login interface;
            //    Environments that cannot be switched do not press buttons, only screenshots are read.
            TaskControl.Logger.LogInformation("Account preparation: Verifying the currently logged in account");
            if (unsupportedReason is null)
                await ReturnFromGameMenuAsync(runtime, recognition, budget.Token).ConfigureAwait(false);
            var current = await ReadStableUidAsync(runtime, null, budget.Token).ConfigureAwait(false);
            if (current is not null && current == account.Uid)
            {
                TaskControl.Logger.LogInformation("Account preparation: Account verified");
                return current;
            }
            // 2. Switching is required but cannot be done in this instance: do not log out of the current account and enter pending processing.
            if (unsupportedReason is not null)
                throw new InvalidOperationException($"The one logged in in the game is not '{account.Name}', and this instance cannot be switched to '{account.Name}' ({unsupportedReason}).");
            var hasLoginSelection = account.LoginMode switch
            {
                PuloniaGenshinAccountLoginMode.Image => account.ImagePath is not null,
                PuloniaGenshinAccountLoginMode.ListText => !string.IsNullOrWhiteSpace(account.ListText),
                PuloniaGenshinAccountLoginMode.Password => account.CredentialReference is not null,
                PuloniaGenshinAccountLoginMode.Automatic => account.ImagePath is not null
                    || !string.IsNullOrWhiteSpace(account.ListText) || account.CredentialReference is not null,
                _ => false
            };
            if (!hasLoginSelection)
                throw new InvalidOperationException($"The person logged in in the game is not '{account.Name}', and the account has not been configured with a picture, list text or password, and has not logged out of the current account.");
            TaskControl.Logger.LogInformation("Account preparation: Switching to account '{Name}'", account.Name);
            // 3. Switch first, then enter the main interface to re-verify the UID; before leaving the main interface, notify the caller that the switching has started.
            switchStarted();
            for (var attempt = 0; attempt < 2; attempt++)
            {
                await GoToAccountSelectionAsync(runtime, recognition, budget.Token).ConfigureAwait(false);
                await SelectAccountAsync(runtime, account, recognition, budget.Token).ConfigureAwait(false);
                await EnterMainUiAsync(runtime, recognition, budget.Token).ConfigureAwait(false);
                current = await ReadStableUidAsync(runtime, account.Uid, budget.Token).ConfigureAwait(false);
                if (current is not null)
                {
                    TaskControl.Logger.LogInformation("Account preparation: Account verified");
                    return current;
                }
            }
            throw new InvalidOperationException("After the switch, the target UID could not be fully verified and no business tasks were performed.");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new InvalidOperationException("Account preparation took more than 180 seconds and has been stopped pending manual processing.");
        }
    }

    /// <inheritdoc />
    public async Task<string?> TryReadUidAsync(GameRuntime runtime, CancellationToken ct)
    {
        // Only screenshot recognition, without pressing Esc or clicking: When not in the main interface, each frame cannot be read, and null will be returned after about 3 seconds.
        try { return await ReadStableUidAsync(runtime, null, ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            TaskControl.Logger.LogDebug(ex, "Pulonia failed to read the current UID and was treated as unmatched");
            return null;
        }
    }

    /// <inheritdoc />
    public async Task VerifyAsync(GameRuntime runtime, string expectedUid, CancellationToken ct)
    {
        if (await ReadStableUidAsync(runtime, expectedUid, ct).ConfigureAwait(false) is null)
            throw new InvalidOperationException("The current UID is inconsistent with the account that has been verified this time, and subsequent game tasks have been stopped.");
    }

    /// <summary>
    /// Whether the operating environment bound to the current lease can automatically switch accounts: Only the PC official server local window and keyboard and mouse input are supported to avoid using the official server template for other login channels.
    /// </summary>
    /// <param name="runtime">The running environment held by the caller’s lease</param>
    /// <returns>The reason why switching is not possible; when switching is possible, it is null</returns>
    private static string? GetUnsupportedRuntimeReason(GameRuntime runtime)
    {
        if (InputHub.Backend is not Win32InputBackend)
            return "Automatic account switching only supports the local PC official server window. Yuanyuanshen instances cannot switch accounts.";
        User32.GetWindowThreadProcessId(runtime.Window.Handle, out var processId);
        using var process = Process.GetProcessById((int)processId);
        // Server B is also a YuanShen process, but the login interface is different from the official server template. It will stop during the template matching stage without misoperation, so config.ini is no longer read to distinguish channels.
        return string.Equals(process.ProcessName, "YuanShen", StringComparison.OrdinalIgnoreCase)
            ? null
            : "Automatic account switching only supports local PC official server";
    }

    /// <summary>Requires the current lease to be bound to the PC official server local window for functions such as collecting account pictures that must operate the login interface. </summary>
    /// <param name="runtime">The running environment held by the caller’s lease</param>
    private static void EnsureSupportedRuntime(GameRuntime runtime)
    {
        if (GetUnsupportedRuntimeReason(runtime) is { } reason)
            throw new InvalidOperationException(reason + "。");
    }

    /// <summary>Read the complete UID twice in a row in separate new screenshots, and the failure of recognition is not regarded as the UID being zero. </summary>
    private static async Task<string?> ReadStableUidAsync(GameRuntime runtime, string? expected, CancellationToken ct)
    {
        string? previous = null;
        for (var i = 0; i < 6; i++)
        {
            ct.ThrowIfCancellationRequested();
            using (var frame = runtime.CaptureToRectArea())
            {
                if (Bv.IsInMainUi(frame))
                {
                    var ocr = RecognitionObject.Ocr(PuloniaGenshinAccountRecognition.Scale(frame, new Rect(1683, 1051, 234, 28)));
                    using var pen = ocr.DrawOnWindowPen;
                    using var result = frame.Find(ocr);
                    var rawText = result.Text ?? "";
                    var uid = Regex.Match(rawText.Replace(" ", ""), @"(?<!\d)\d{9,10}(?!\d)").Value;
                    // When UID verification fails, the reason can only be determined from the original OCR text; the Debug level is only written to the log file and is not displayed in the mask log box.
                    TaskControl.Logger.LogDebug("Pulonia UID 识别第 {Frame}/6 帧：OCR 原文“{Text}”，提取 UID“{Uid}”，目标 UID“{Expected}”",
                        i + 1, rawText, uid, expected ?? "Not limited");
                    if (uid.Length > 0 && (expected is null || uid == expected))
                    {
                        if (previous == uid) return uid;
                        previous = uid;
                    }
                    else previous = null;
                }
                else previous = null;
            }
            await Task.Delay(ResponseDelayMilliseconds, ct).ConfigureAwait(false);
        }
        return null;
    }

    /// <summary>Identify verification codes and clarify login errors, and do not submit credentials repeatedly. </summary>
    private static void CheckLoginFailure(ImageRegion frame, PuloniaGenshinAccountRecognition recognition)
    {
        using var verification = recognition.Find(frame, "verification");
        if (verification.IsExist()) throw new InvalidOperationException("Login requires a verification code, please process it manually and run again.");
        var ocr = RecognitionObject.Ocr(PuloniaGenshinAccountRecognition.Scale(frame, new Rect(450, 160, 1020, 780)));
        using var pen = ocr.DrawOnWindowPen;
        using var text = frame.Find(ocr);
        // Regularly matches the original text on the game login interface ("Account or password is wrong", etc.) and cannot be changed to "Account" along with the wording on the interface.
        if (Regex.IsMatch(text.Text, "Wrong password | Wrong account or password | Account does not exist | Account frozen | Login failed | Security verification | Human-computer verification | Verification code"))
            throw new InvalidOperationException("If the verification code, security verification, or account password is incorrect when logging in, please handle it manually.");
    }

    /// <summary>Enter the account selection login page; status judgment uses JS state machine templates and clear transfers. </summary>
    private static async Task GoToAccountSelectionAsync(GameRuntime runtime, PuloniaGenshinAccountRecognition recognition, CancellationToken ct)
    {
        var timer = Stopwatch.StartNew();
        while (timer.Elapsed < TimeSpan.FromSeconds(60))
        {
            ct.ThrowIfCancellationRequested();
            using (var frame = runtime.CaptureToRectArea())
            {
                CheckLoginFailure(frame, recognition);
                switch (DetectState(frame, recognition))
                {
                    case PuloniaGenshinAccountScreenState.AccountSelection:
                    case PuloniaGenshinAccountScreenState.AccountList:
                    case PuloniaGenshinAccountScreenState.PasswordForm: return;
                    case PuloniaGenshinAccountScreenState.MainUi: InputHub.Foreground.Keyboard.KeyPress(User32.VK.VK_ESCAPE); break;
                    case PuloniaGenshinAccountScreenState.Menu: ClickReference(frame, 50, 1025); break;
                    case PuloniaGenshinAccountScreenState.LogoutConfirmation: ClickTemplate(frame, recognition, "PrepareToLogOut"); break;
                    case PuloniaGenshinAccountScreenState.ExitAccount: ClickTemplate(frame, recognition, "Exit"); break;
                    case PuloniaGenshinAccountScreenState.AgeConfirmation: ClickTemplate(frame, recognition, "Confirm"); break;
                    case PuloniaGenshinAccountScreenState.Gate: ClickTemplate(frame, recognition, "SwitchAccount"); break;
                    case PuloniaGenshinAccountScreenState.NoAccount: ClickTemplate(frame, recognition, "Login"); break;
                }
            }
            await Task.Delay(ResponseDelayMilliseconds, ct).ConfigureAwait(false);
        }
        throw new InvalidOperationException("Unable to reach the account selection interface, please check the login status manually.");
    }

    /// <summary>Select the account as configured; use the optional password backup only if the target is not found. </summary>
    private async Task SelectAccountAsync(GameRuntime runtime, PuloniaGenshinAccountProfile account,
        PuloniaGenshinAccountRecognition recognition, CancellationToken ct)
    {
        if (account.LoginMode != PuloniaGenshinAccountLoginMode.Password
            && (account.ImagePath is not null || !string.IsNullOrWhiteSpace(account.ListText)))
        {
            // When you are stuck in the password form, use the picture or list mode to exit the form first and return to the login selection.
            using (var frame = runtime.CaptureToRectArea())
                if (Exists(frame, recognition, "EnterAccountAndPassword")) ClickReference(frame, 1260, 259);
            await Task.Delay(ResponseDelayMilliseconds, ct).ConfigureAwait(false);
            using (var frame = runtime.CaptureToRectArea())
                if (Exists(frame, recognition, "EnterGame") && !Exists(frame, recognition, "SelectAccount")) ClickReference(frame, 974, 496);
            await Task.Delay(ResponseDelayMilliseconds, ct).ConfigureAwait(false);
            if (account.LoginMode is PuloniaGenshinAccountLoginMode.Automatic or PuloniaGenshinAccountLoginMode.Image
                && account.ImagePath is not null && await SelectByImageAsync(runtime, account, ct).ConfigureAwait(false)) return;
            if (account.LoginMode is PuloniaGenshinAccountLoginMode.Automatic or PuloniaGenshinAccountLoginMode.ListText
                && !string.IsNullOrWhiteSpace(account.ListText) && await SelectByTextAsync(runtime, account.ListText, ct).ConfigureAwait(false)) return;
        }
        if (account.LoginMode is not (PuloniaGenshinAccountLoginMode.Automatic or PuloniaGenshinAccountLoginMode.Password)
            || account.CredentialReference is null)
            throw new InvalidOperationException("The target account was not found. Please update the account picture or login list text on the account page.");
        await LoginWithPasswordAsync(runtime, account, recognition, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Match the account picture recorded in the running snapshot; use unique results and cannot click on multiple identical logos.
    /// Every time a picture file is created without overwriting, the ImagePath in the snapshot fixes the picture content, so the content fingerprint is no longer reviewed.
    /// </summary>
    private async Task<bool> SelectByImageAsync(GameRuntime runtime, PuloniaGenshinAccountProfile account, CancellationToken ct)
    {
        var bytes = await File.ReadAllBytesAsync(store.GetAccountImagePath(account.ImagePath!), ct).ConfigureAwait(false);
        using var original = Cv2.ImDecode(bytes, ImreadModes.Color);
        for (var i = 0; i < 6; i++)
        {
            using var frame = runtime.CaptureToRectArea();
            using var scaled = new Mat();
            Cv2.Resize(original, scaled, new Size(Math.Max(1, (int)Math.Round(original.Width * frame.Width / 1920d)),
                Math.Max(1, (int)Math.Round(original.Height * frame.Width / 1920d))));
            var template = RecognitionObject.TemplateMatch(scaled);
            try
            {
                template.Threshold = 0.9;
                var matches = frame.FindMulti(template);
                try
                {
                    if (matches.Count > 1) throw new InvalidOperationException("The account picture matches multiple candidates, please re-collect a more clear account identification.");
                    if (matches.Count == 1)
                    {
                        matches[0].Click();
                        await Task.Delay(ResponseDelayMilliseconds, ct).ConfigureAwait(false);
                        return true;
                    }
                }
                finally { foreach (var match in matches) match.Dispose(); }
            }
            finally { template.TemplateImageGreyMat?.Dispose(); template.DrawOnWindowPen.Dispose(); }
            await Task.Delay(ResponseDelayMilliseconds, ct).ConfigureAwait(false);
        }
        return false;
    }

    /// <summary>Normalize OCR account text; the mask only matches the corresponding character position and does not use any substring similarity. </summary>
    internal static bool MatchesListText(string actual, string target)
    {
        static string Normalize(string value) => Regex.Replace(value.Normalize().ToLowerInvariant(), @"\s+", "")
            .Replace('＊', '*').Replace('•', '*').Replace('●', '*');
        actual = Normalize(actual); target = Normalize(target);
        return actual.Length == target.Length && actual.Length > 0
            && actual.Zip(target).All(pair => pair.First == pair.Second || pair.First == '*' || pair.Second == '*');
    }

    /// <summary>Only recognize text in the account list range, and stop directly when matching multiple accounts. </summary>
    private static async Task<bool> SelectByTextAsync(GameRuntime runtime, string target, CancellationToken ct)
    {
        for (var i = 0; i < 6; i++)
        {
            using var frame = runtime.CaptureToRectArea();
            var ocr = RecognitionObject.Ocr(PuloniaGenshinAccountRecognition.Scale(frame, new Rect(640, 440, 650, 580)));
            using var pen = ocr.DrawOnWindowPen;
            var results = frame.FindMulti(ocr);
            try
            {
                var matches = results.Where(result => MatchesListText(result.Text, target)).ToArray();
                if (matches.Length > 1) throw new InvalidOperationException("There are multiple matches in the login list. Please log in with your account picture or password instead.");
                if (matches.Length == 1)
                {
                    matches[0].Click();
                    await Task.Delay(ResponseDelayMilliseconds, ct).ConfigureAwait(false);
                    return true;
                }
            }
            finally { foreach (var result in results) result.Dispose(); }
            await Task.Delay(ResponseDelayMilliseconds, ct).ConfigureAwait(false);
        }
        return false;
    }

    /// <summary>Use Windows credentials to populate recognized login forms, passwords do not enter snapshots and logs. </summary>
    private static async Task LoginWithPasswordAsync(GameRuntime runtime, PuloniaGenshinAccountProfile account,
        PuloniaGenshinAccountRecognition recognition, CancellationToken ct)
    {
        var credential = CredentialManagerHelper.ReadCredential(account.CredentialReference!)
                         ?? throw new InvalidOperationException("The login credentials do not exist. Please refill the account number and password on the account page and save it.");
        var alreadyInForm = false;
        using (var frame = runtime.CaptureToRectArea())
        {
            alreadyInForm = Exists(frame, recognition, "EnterAccountAndPassword");
            if (Exists(frame, recognition, "SelectAccount")) ClickReference(frame, 957, 404);
        }
        await Task.Delay(ResponseDelayMilliseconds, ct).ConfigureAwait(false);
        if (!alreadyInForm) await WaitAndClickAsync(runtime, recognition, "LoginOther", ct).ConfigureAwait(false);
        // Login forms are entered only once; error or validation screens are explicitly stopped by subsequent state recognition.
        await WaitAndClickAsync(runtime, recognition, "EnterAccount", ct).ConfigureAwait(false);
        GlobalMethod.InputText(credential.UserName);
        await Task.Delay(ResponseDelayMilliseconds, ct).ConfigureAwait(false);
        await WaitAndClickAsync(runtime, recognition, "EnterPassword", ct).ConfigureAwait(false);
        GlobalMethod.InputText(credential.Password);
        await Task.Delay(ResponseDelayMilliseconds, ct).ConfigureAwait(false);
        using (var frame = runtime.CaptureToRectArea()) ClickTemplate(frame, recognition, "Agree");
        await Task.Delay(ResponseDelayMilliseconds, ct).ConfigureAwait(false);
        await WaitAndClickAsync(runtime, recognition, "EnterGame2", ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Enter the main interface from a clear login state; only handle recognized buttons, monthly card prompts and in-game menus.
    /// Other interfaces (loading, dialogue, cutscenes, etc.) do not require guessing operations. They are prompted in the log window at intervals. The total duration is limited by the caller's preparation budget.
    /// </summary>
    private static async Task EnterMainUiAsync(GameRuntime runtime, PuloniaGenshinAccountRecognition recognition, CancellationToken ct)
    {
        // The wait timer is only used for prompts
        var waited = Stopwatch.StartNew();
        var nextHintAt = TimeSpan.Zero;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var inGameMenu = false;
            using (var frame = runtime.CaptureToRectArea())
            {
                if (Bv.IsInMainUi(frame)) return;
                CheckLoginFailure(frame, recognition);
                var state = DetectState(frame, recognition);
                switch (state)
                {
                    case PuloniaGenshinAccountScreenState.AccountSelection: ClickTemplate(frame, recognition, "EnterGame"); break;
                    case PuloniaGenshinAccountScreenState.AccountList: ClickReference(frame, 957, 404); break;
                    case PuloniaGenshinAccountScreenState.Gate: ClickReference(frame, 960, 990); break;
                    case PuloniaGenshinAccountScreenState.AgeConfirmation: ClickTemplate(frame, recognition, "Confirm"); break;
                    default:
                        if (Bv.IsInBlessingOfTheWelkinMoon(frame)) ClickReference(frame, 960, 900);
                        else inGameMenu = IsInGameMenu(frame, state);
                        break;
                }
            }

            // 1. In-game menu: Press Esc to return to the main interface and re-identify
            if (inGameMenu)
            {
                await ReturnMainUiFromMenuAsync(runtime, ct).ConfigureAwait(false);
                continue;
            }

            // 2. Other interfaces: prompt immediately for the first time, then prompt at intervals and still waiting.
            if (waited.Elapsed >= nextHintAt)
            {
                if (nextHintAt == TimeSpan.Zero)
                    TaskControl.Logger.LogInformation("Account preparation: Currently not in the main game interface, waiting to enter the main interface (account preparation takes up to {Seconds} seconds). If the game stops at the dialogue, cutscene, etc. interface, please return to the main interface manually.",
                        (int)PreparationBudget.TotalSeconds);
                else
                    TaskControl.Logger.LogInformation("Account preparation: Still waiting to enter the game main interface, has waited {Seconds} seconds", (int)waited.Elapsed.TotalSeconds);
                nextHintAt += WaitingHintInterval;
            }
            await Task.Delay(ResponseDelayMilliseconds, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// When starting to prepare, the game stops at the Paimon menu or the in-game interface that can be closed. Press Esc first to return to the main interface; the main interface, login interface and other interfaces will not operate.
    /// </summary>
    private static async Task ReturnFromGameMenuAsync(GameRuntime runtime, PuloniaGenshinAccountRecognition recognition, CancellationToken ct)
    {
        using (var frame = runtime.CaptureToRectArea())
        {
            if (Bv.IsInMainUi(frame) || !IsInGameMenu(frame, DetectState(frame, recognition))) return;
        }
        await ReturnMainUiFromMenuAsync(runtime, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Determine whether it is stopped at the in-game menu: Paimon menu, or an interface that is not recognized as any login interface and has a close button.
    /// Login-related interfaces are not counted. Avoid pressing Esc to pop up the exit confirmation.
    /// </summary>
    /// <param name="frame">Current screenshot. </param>
    /// <param name="state">The login interface status of the same screenshot. </param>
    private static bool IsInGameMenu(ImageRegion frame, PuloniaGenshinAccountScreenState state)
        => state == PuloniaGenshinAccountScreenState.Menu
           || (state == PuloniaGenshinAccountScreenState.Unknown && Bv.IsInAnyClosableUi(frame));

    /// <summary>Prompt and press Esc to return to the main interface; the wait after returning to the main interface task comes with the key, and whether it is successful will be re-identified by the caller. </summary>
    private static async Task ReturnMainUiFromMenuAsync(GameRuntime runtime, CancellationToken ct)
    {
        TaskControl.Logger.LogInformation("Account preparation: Currently in the in-game menu, pressing Esc to return to the main interface");
        await new ReturnMainUiTask(runtime).Start(ct).ConfigureAwait(false);
    }

    /// <summary>The wait button is within the same cancellation budget. If it is not recognized, the click position cannot be guessed. </summary>
    private static async Task WaitAndClickAsync(GameRuntime runtime, PuloniaGenshinAccountRecognition recognition, string name, CancellationToken ct)
    {
        for (var i = 0; i < 60; i++)
        {
            ct.ThrowIfCancellationRequested();
            using (var frame = runtime.CaptureToRectArea())
            {
                CheckLoginFailure(frame, recognition);
                if (ClickTemplate(frame, recognition, name))
                {
                    await Task.Delay(ResponseDelayMilliseconds, ct).ConfigureAwait(false);
                    return;
                }
            }
            await Task.Delay(ResponseDelayMilliseconds, ct).ConfigureAwait(false);
        }
        throw new InvalidOperationException("The expected button does not appear on the login interface:" + name);
    }

    /// <summary>Find the template once and read the result before releasing the screenshot. </summary>
    private static bool Exists(ImageRegion frame, PuloniaGenshinAccountRecognition recognition, string name)
    {
        using var region = recognition.Find(frame, name);
        return region.IsExist();
    }

    /// <summary>Identify the status according to the priority of the dialog box, login form, account list and background interface to avoid preemptive matching of background buttons. </summary>
    private static PuloniaGenshinAccountScreenState DetectState(ImageRegion frame, PuloniaGenshinAccountRecognition recognition)
    {
        if (Exists(frame, recognition, "Confirm")) return PuloniaGenshinAccountScreenState.AgeConfirmation;
        if (Exists(frame, recognition, "Exit")) return PuloniaGenshinAccountScreenState.ExitAccount;
        if (Exists(frame, recognition, "PrepareToLogOut")) return PuloniaGenshinAccountScreenState.LogoutConfirmation;
        if (Exists(frame, recognition, "EnterAccountAndPassword")) return PuloniaGenshinAccountScreenState.PasswordForm;
        if (Exists(frame, recognition, "SelectAccount")) return PuloniaGenshinAccountScreenState.AccountList;
        if (Exists(frame, recognition, "EnterGame") && Exists(frame, recognition, "LoginOther")) return PuloniaGenshinAccountScreenState.AccountSelection;
        if (Exists(frame, recognition, "SwitchAccount")) return PuloniaGenshinAccountScreenState.Gate;
        if (Exists(frame, recognition, "Login")) return PuloniaGenshinAccountScreenState.NoAccount;
        if (Exists(frame, recognition, "Menu")) return PuloniaGenshinAccountScreenState.Menu;
        return Bv.IsInMainUi(frame) ? PuloniaGenshinAccountScreenState.MainUi : PuloniaGenshinAccountScreenState.Unknown;
    }

    /// <summary>Only click the button if the image matching is successful, and the caller will wait for new frames for subsequent recognition. </summary>
    private static bool ClickTemplate(ImageRegion frame, PuloniaGenshinAccountRecognition recognition, string name)
    {
        using var region = recognition.Find(frame, name);
        if (!region.IsExist()) return false;
        region.Click();
        return true;
    }

    /// <summary>In the verified state, use the reference coordinates of the script to perform coordinate conversion through the screenshot area. </summary>
    private static void ClickReference(ImageRegion frame, int x, int y)
    {
        var scale = frame.Width / 1920d;
        frame.ClickTo(x * scale, y * scale);
    }

    /// <inheritdoc />
    public async Task<(string Uid, string ImagePath)> CaptureCurrentAccountAsync(GameRuntime runtime, string accountId,
        CancellationToken ct)
    {
        // Verify the account ID first to avoid logging out to the login interface only to find that the picture cannot be saved.
        PuloniaTaskValidator.ValidateId(accountId, "account/id");
        EnsureSupportedRuntime(runtime);
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(PreparationBudget);
        using var recognition = new PuloniaGenshinAccountRecognition();
        var uid = await ReadStableUidAsync(runtime, null, budget.Token).ConfigureAwait(false)
                  ?? throw new InvalidOperationException("Please log in to the account to be collected first and return to the main interface.");
        await GoToAccountSelectionAsync(runtime, recognition, budget.Token).ConfigureAwait(false);
        using (var frame = runtime.CaptureToRectArea())
            if (Exists(frame, recognition, "SelectAccount")) ClickReference(frame, 957, 404);
        await Task.Delay(ResponseDelayMilliseconds, budget.Token).ConfigureAwait(false);
        using (var frame = runtime.CaptureToRectArea())
        {
            if (!Exists(frame, recognition, "EnterGame") || !Exists(frame, recognition, "LoginOther"))
                throw new InvalidOperationException("To collect the account ID, you need to close the login list and display the enter game button. Please return to the main interface and try again.");
        }
        // Account pictures are unified to the 1080p reference size and scaled according to the actual screenshot width during runtime.
        byte[] png;
        using (var frame = runtime.CaptureToRectArea())
        using (var crop = frame.DeriveCrop(PuloniaGenshinAccountRecognition.Scale(frame, new Rect(780, 481, 150, 27))))
        using (var normalized = new Mat())
        {
            Cv2.Resize(crop.SrcMat, normalized, new Size(150, 27));
            png = normalized.ImEncode(".png");
        }
        // Account-images\<账号ID>-<时间>.png is created for each collection, and existing images are not overwritten. The images referenced by the old running snapshot remain unchanged.
        var relative = await store.CreateAccountImageAsync(accountId, png, budget.Token).ConfigureAwait(false);
        await EnterMainUiAsync(runtime, recognition, budget.Token).ConfigureAwait(false);
        await VerifyAsync(runtime, uid, budget.Token).ConfigureAwait(false);
        return (uid, relative);
    }
}
