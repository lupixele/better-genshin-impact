using System.Text;
using System.Text.RegularExpressions;

namespace BetterGenshinImpact.Helpers;

public partial class StringUtils
{
    /// <summary>
    ///  Remove all empty strings
    /// </summary>
    /// <param name="str"></param>
    /// <returns></returns>
    public static string RemoveAllSpace(string str)
    {
        if (string.IsNullOrEmpty(str))
        {
            return str;
        }

        return new StringBuilder(str).Replace(" ", "").Replace("\t", "").ToString();
    }

    /// <summary>
    ///  Remove all newlines
    /// </summary>
    /// <param name="str"></param>
    /// <returns></returns>
    public static string RemoveAllEnter(string str)
    {
        if (string.IsNullOrEmpty(str))
        {
            return str;
        }

        return new StringBuilder(str).Replace("\n", "").Replace("\r", "").ToString();
    }

    /// <summary>
    /// Determine whether the string is Chinese
    /// </summary>
    public static bool IsChinese(string str)
    {
        if (string.IsNullOrEmpty(str))
        {
            return false;
        }

        return ChineseRegex().IsMatch(str);
    }

    /// <summary>
    /// Keep Chinese characters
    /// </summary>
    /// <param name="str"></param>
    /// <returns></returns>
    public static string ExtractChinese(string str)
    {
        //Declare the string in which the result will be stored
        string chineseString = "";

        //Add Chinese characters in the incoming parameters to the result string
        for (int i = 0; i < str.Length; i++)
        {
            if (str[i] >= 0x4E00 && str[i] <= 0x9FA5) //Chinese character
            {
                chineseString += str[i];
            }
        }

        //Return processing results that retain Chinese characters
        return chineseString;
    }

    /// <summary>
    /// Convert full-width numbers to half-width numbers
    /// </summary>
    /// <param name="text">Text that needs to be converted</param>
    /// <returns>Converted text, full-width numbers are replaced by half-width numbers </returns>
    public static string ConvertFullWidthNumToHalfWidth(string text)
    {
        StringBuilder sb = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            if (c >= 0xFF10 && c <= 0xFF19) // Full-width numbers 0-9
                sb.Append((char)(c - 0xFF10 + '0'));
            else
                sb.Append(c);
        }
        return sb.ToString();
    }

    public static double TryParseDouble(string text)
    {
        _ = double.TryParse(text, out double result);
        return result;
    }

    public static int TryParseInt(string text)
    {
        _ = int.TryParse(text, out int result);
        return result;
    }
    
    public static int TryParseInt(string text, int defaultValue)
    {
        return int.TryParse(text, out int result) ? result : defaultValue;
    }

    public static int TryExtractPositiveInt(string text, int defaultValue = -1)
    {
        if (string.IsNullOrEmpty(text))
        {
            return defaultValue;
        }

        try
        {
            text = RegexHelper.ExcludeNumberRegex().Replace(text, "");
            return TryParseInt(text, defaultValue);
        }
        catch
        {
            return defaultValue;
        }
    }

    [GeneratedRegex(@"[\u4e00-\u9fa5]")]
    private static partial Regex ChineseRegex();
    
    /// <summary>
    /// Check if the text is in plain English
    /// </summary>
    /// <param name="text">Text to check</param>
    /// <returns>If it is pure English, return true, otherwise return false</returns>
    public static bool IsPureEnglish(string text)
    {
        if (string.IsNullOrEmpty(text))
            return false;
        
        bool hasNonAsciiLetter = false;
        bool hasAnyLetter = false;
    
        foreach (char c in text)
        {
            if (char.IsLetter(c))
            {
                hasAnyLetter = true;
                if (!char.IsAscii(c))
                {
                    hasNonAsciiLetter = true;
                    break;
                }
            }
        }
    
        // Pure English: There are letters and all are ASCII letters
        return hasAnyLetter && !hasNonAsciiLetter;
    }
}
