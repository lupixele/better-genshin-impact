namespace BetterGenshinImpact.Pulonia.Models;

/// <summary> PC official server account login selection method. </summary>
public enum PuloniaGenshinAccountLoginMode
{
    /// <summary>Try images, list text, and optional login credentials in order. </summary>
    Automatic,
    /// <summary> Match the account logo picture. </summary>
    Image,
    /// <summary>Uniquely match list text via OCR. </summary>
    ListText,
    /// <summary>Enter your account and password via Windows credentials. </summary>
    Password
}
