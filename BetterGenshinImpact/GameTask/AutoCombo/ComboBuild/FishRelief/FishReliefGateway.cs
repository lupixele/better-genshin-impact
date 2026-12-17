namespace BetterGenshinImpact.GameTask.AutoCombo.ComboBuild.FishRelief;

/// <summary>
/// Fayu station service address agreement
/// </summary>
internal static class FishReliefGateway
{
    /// <summary>
    /// Default service address: The only address source of Fayu Station. Only change this when switching environments.
    /// With /v1 at the end, OpenAI compatible clients will automatically splice /chat/completions and /models
    /// </summary>
    public const string DefaultEndpoint = "http://8.133.180.35:5289/v1";
}
