using System;

namespace BetterGenshinImpact.GameTask.AutoCombo.ComboBuild;

/// <summary>
/// Automatically recruit available LLM service providers.
///
/// The value will be written to the configuration JSON, which is persistent data. Existing values ​​cannot be changed and can only be added.
/// </summary>
public static class AutoComboLlmProvider
{
    /// <summary>
    /// OpenAI compatible endpoint (/chat/completions). Can point to any compatible service, or to the native model.
    /// </summary>
    public const string OpenAiCompatible = "openai";

    /// <summary>
    /// Anthropic official Messages API.
    /// </summary>
    public const string Anthropic = "anthropic";

    /// <summary>
    /// Fayu Station: OpenAI compatible endpoint, service address and key can be left blank, prompt words and tools are rebuilt by the gateway according to the list.
    /// </summary>
    public const string FishRelief = "fishrelief";

    /// <summary>
    /// The service provider used when it is not configured or configured with a value that is not recognized by the current version.
    /// Using the OpenAI compatible endpoint as the default value allows the old configuration that only filled in the service address before the upgrade to continue to work as expected.
    /// </summary>
    public const string Default = OpenAiCompatible;

    /// <summary>
    /// Convergence the values ​​in the configuration to a supported set, and unknown values ​​​​will be processed by the default service provider.
    /// </summary>
    public static string Normalize(string? provider)
    {
        if (Anthropic.Equals(provider, StringComparison.OrdinalIgnoreCase))
        {
            return Anthropic;
        }

        return FishRelief.Equals(provider, StringComparison.OrdinalIgnoreCase) ? FishRelief : Default;
    }
}
