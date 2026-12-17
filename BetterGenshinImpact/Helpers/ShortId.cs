using System;
using System.Security.Cryptography;

namespace BetterGenshinImpact.Helpers;

/// <summary>
/// Generates short IDs that are safe to use as Windows file names; Pulonia entity IDs, repository IDs, and temporary file names share the same alphabet.
/// </summary>
public static class ShortId
{
    /// <summary>
    /// Lowercase Crockford Base32 character table; excludes confusing i, l, o, u.
    /// </summary>
    public const string Alphabet = "0123456789abcdefghjkmnpqrstvwxyz";

    /// <summary>
    /// The default number of characters for the random part of the entity ID, corresponding to 80 bits of random space.
    /// </summary>
    public const int DefaultLength = 16;

    /// <summary>
    /// The number of characters for the random portion of the temporary file name.
    /// </summary>
    private const int TemporaryLength = 8;

    /// <summary>
    /// Generate <c> prefix_random string </c>; when the prefix is ​​empty, only the random string is returned.
    /// </summary>
    /// <param name="prefix">Type prefix, such as pln, rep; no prefix is ​​added when empty </param>
    /// <param name="length">Random part number of characters</param>
    public static string Create(string? prefix, int length = DefaultLength)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(length, 1);
        // Each character carries 5 bits, rounded up to get the required number of random bytes.
        Span<byte> randomBytes = stackalloc byte[(length * 5 + 7) / 8];
        RandomNumberGenerator.Fill(randomBytes);
        return Compose(prefix, Encode(randomBytes, length));
    }

    /// <summary>
    /// Generating morphologically identical derived IDs from digests of deterministic inputs always results in the same result for the same input.
    /// </summary>
    /// <param name="prefix">Type prefix</param>
    /// <param name="value"> participated in the derived original text </param>
    /// <param name="length">Number of output characters</param>
    public static string FromText(string prefix, string value, int length = DefaultLength)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentOutOfRangeException.ThrowIfLessThan(length, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(length, 51);
        var hash = SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value));
        return Compose(prefix, Encode(hash, length));
    }

    /// <summary>
    /// Check whether the text is in the form of <c>prefix_random string </c>. Only characters in <see cref="Alphabet"/> can be used for the random part.
    /// </summary>
    /// <param name="value">Text to be checked</param>
    /// <param name="prefix">Required type prefix </param>
    /// <param name="length">Random part number of characters</param>
    public static bool IsMatch(string? value, string prefix, int length = DefaultLength)
    {
        if (value is null || value.Length != prefix.Length + 1 + length
            || !value.StartsWith(prefix + "_", StringComparison.Ordinal))
            return false;
        for (var index = prefix.Length + 1; index < value.Length; index++)
        {
            if (!Alphabet.Contains(value[index]))
                return false;
        }
        return true;
    }

    /// <summary>
    /// Generate a temporary name for the same directory that is independent of the target name, such as <c>~k3m9x2ab.tmp</c>.
    /// </summary>
    /// <param name="extension">Extension with dot, default .tmp</param>
    public static string NewTemporaryName(string extension = ".tmp")
        => "~" + Create(null, TemporaryLength) + extension;

    /// <summary>
    /// Splice prefixes with random parts.
    /// </summary>
    private static string Compose(string? prefix, string body)
        => string.IsNullOrEmpty(prefix) ? body : prefix + "_" + body;

    /// <summary>
    /// Reads bytes bitwise and encodes them into the specified number of Base32 characters; throws an exception if not enough digits are entered.
    /// </summary>
    private static string Encode(ReadOnlySpan<byte> bytes, int length)
    {
        if (bytes.Length * 8 < length * 5)
            throw new ArgumentException("Insufficient input bytes are used to generate an ID of the specified length.", nameof(bytes));
        Span<char> result = stackalloc char[length];
        uint bitBuffer = 0;
        var bitCount = 0;
        var outputIndex = 0;
        foreach (var value in bytes)
        {
            bitBuffer = (bitBuffer << 8) | value;
            bitCount += 8;
            while (bitCount >= 5 && outputIndex < length)
            {
                bitCount -= 5;
                result[outputIndex++] = Alphabet[(int)((bitBuffer >> bitCount) & 31)];
            }
            if (outputIndex == length)
                break;

            // Only the low bits that have not been output are retained to avoid the accumulation of irrelevant data in subsequent left shifts.
            bitBuffer = bitCount == 0 ? 0 : bitBuffer & ((1u << bitCount) - 1);
        }
        return new string(result);
    }
}
