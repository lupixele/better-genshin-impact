using System.Security.Cryptography;
using System.Text;

namespace BetterGenshinImpact.Helpers.Security;

public static class MD5Helper
{
    /// <summary>
    /// Calculate the MD5 hash of a string
    /// </summary>
    /// <param name="input">Input string </param>
    /// <param name="encoding">Character encoding, default is UTF-8</param>
    /// <returns>32-bit lowercase MD5 hash value </returns>
    public static string ComputeMD5(string input, Encoding encoding = null)
    {
        if (string.IsNullOrEmpty(input))
            return string.Empty;

        encoding = encoding ?? Encoding.UTF8;
        
        using (var md5 = MD5.Create())
        {
            byte[] inputBytes = encoding.GetBytes(input);
            byte[] hashBytes = md5.ComputeHash(inputBytes);
            
            // Convert byte array to hex string
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < hashBytes.Length; i++)
            {
                sb.Append(hashBytes[i].ToString("x2"));
            }
            return sb.ToString();
        }
    }
}