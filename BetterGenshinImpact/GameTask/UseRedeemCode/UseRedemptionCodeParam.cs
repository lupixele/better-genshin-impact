using System.Collections.Generic;

namespace BetterGenshinImpact.GameTask.UseRedeemCode;

/// <summary>
/// Automatically use the parameters of the redemption code task.
/// </summary>
public class UseRedemptionCodeParam
{
    /// <summary>
    /// A text list of redemption codes to be used in sequence, blank items are ignored at runtime.
    /// </summary>
    public List<string> Codes { get; set; } = [];
}
