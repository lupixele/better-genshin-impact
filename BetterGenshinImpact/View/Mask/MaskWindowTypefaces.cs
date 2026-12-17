using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace BetterGenshinImpact.View.Mask;

/// <summary>
/// Fonts and cultural information shared by mask draw layers
/// </summary>
internal static class MaskWindowTypefaces
{
    /// <summary>
    /// Cultural information used in text typesetting
    /// </summary>
    public static readonly CultureInfo TextCulture = CultureInfo.GetCultureInfo("zh-cn");

    /// <summary>
    /// Interface font (consistent with main program TextThemeFontFamily)
    /// </summary>
    public static readonly Lazy<Typeface> Text = new(CreateTextTypeface);

    /// <summary>
    /// Bold interface font (emulated by WPF when the font lacks bold glyphs)
    /// </summary>
    public static readonly Lazy<Typeface> BoldText = new(() =>
        new Typeface(Text.Value.FontFamily, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal));

    /// <summary>
    /// Numeric font (Fgi), used for numerical display such as skill CD
    /// </summary>
    public static readonly Lazy<Typeface> Numeric = new(CreateNumericTypeface);

    private static Typeface CreateTextTypeface()
    {
        if (Application.Current?.TryFindResource("TextThemeFontFamily") is FontFamily fontFamily)
        {
            return fontFamily.GetTypefaces().First();
        }

        return new FontFamily("Microsoft Yahei UI").GetTypefaces().First();
    }

    private static Typeface CreateNumericTypeface()
    {
        try
        {
            var fgi = new FontFamily(new Uri("pack://application:,,,/"), "./Resources/Fonts/Fgi-Regular.ttf#Fgi-Regular")
                .GetTypefaces()
                .First();
            return new Typeface(fgi.FontFamily, fgi.Style, FontWeights.Medium, fgi.Stretch);
        }
        catch
        {
            return Text.Value;
        }
    }
}
