namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>Explicit login interface state migrated from account switching script, without executing dynamic action strings. </summary>
internal enum PuloniaGenshinAccountScreenState
{
    /// <summary>Not recognized or loading, cannot guess the click. </summary>
    Unknown,
    /// <summary>The main interface of the game. </summary>
    MainUi,
    /// <summary>Paimon Menu. </summary>
    Menu,
    /// <summary>Exit to the confirmation box of the login interface. </summary>
    LogoutConfirmation,
    /// <summary>Click to enter the game’s door interface. </summary>
    Gate,
    /// <summary>Confirmation box to log out of the account. </summary>
    ExitAccount,
    /// <summary>The account selection page of the list has been collapsed. </summary>
    AccountSelection,
    /// <summary>Expanded login account list. </summary>
    AccountList,
    /// <summary>Form to enter account and password. </summary>
    PasswordForm,
    /// <summary>Age-appropriate tips. </summary>
    AgeConfirmation,
    /// <summary>Door interface without account login. </summary>
    NoAccount
}
