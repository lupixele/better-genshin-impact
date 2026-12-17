using BetterGenshinImpact.Service.I18n;

namespace BetterGenshinImpact.ViewModel.Pages.Plugins;

/// <summary>
/// Interface copy in the plug-in page code: Keyed by the original Simplified Chinese text, translated by <see cref="I18nService"/>.
/// </summary>
internal static class PluginText
{
    /// <summary>
    /// Translate a piece of copy.
    /// </summary>
    public static string T(string text) => I18nService.Instance.Translate(text);

    /// <summary>
    /// Translate the copy with placeholders ({0}, {1}…) and fill in the parameters.
    /// </summary>
    public static string F(string format, params object?[] args) => string.Format(T(format), args);
}
