using System;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using BetterGenshinImpact.Service.Notification.Model;
using BetterGenshinImpact.Service.Notifier.Exception;
using BetterGenshinImpact.Service.Notifier.Interface;

namespace BetterGenshinImpact.Service.Notifier;

/// <summary>
/// ServerChan notifier
/// </summary>
public class ServerChanNotifier : INotifier
{
    /// <summary>
    /// ServerChan Max SendKey format matching rules (strictly case-sensitive)
    /// </summary>
    private static readonly Regex MaxSendKeyRegex = new(@"^scx-([1-9][0-9]{0,19})-(.+)\z", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// ServerChan3 (sctp) SendKey format matching rules (strictly case-sensitive)
    /// </summary>
    private static readonly Regex Sc3SendKeyRegex = new(@"^sctp([0-9]+)t", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public string Name { get; set; } = "ServerChan";

    private readonly HttpClient _httpClient;
    private readonly string _sendKey;


    public ServerChanNotifier(HttpClient httpClient, string sendKey)
    {
        _httpClient = httpClient;
        _sendKey = sendKey;
    }

    public async Task SendAsync(BaseNotificationData content)
    {
        var sendKey = _sendKey?.Trim();
        if (string.IsNullOrEmpty(sendKey))
        {
            throw new NotifierException("ServerChan SendKey is empty");
        }

        try
        {
            // Get the correct API URL
            string apiUrl = GetServerChanApiUrl(sendKey);

            // Generate notification title and content
            string title = $"BetterGI·Better Genshin Impact";
            string desp = GenerateDescription(content);

            // Prepare form data
            var postData = $"title={Uri.EscapeDataString(title)}&desp={Uri.EscapeDataString(desp)}";

            // Create request
            using var request = new HttpRequestMessage(HttpMethod.Post, apiUrl);
            request.Content = new StringContent(postData, Encoding.UTF8, "application/x-www-form-urlencoded");

            // Send request
            using var response = await _httpClient.SendAsync(request);

            // Check response status
            if (!response.IsSuccessStatusCode)
            {
                throw new NotifierException($"ServerChan call failed, status code: {response.StatusCode}");
            }
        }
        catch (NotifierException)
        {
            throw;
        }
        catch (System.Exception ex)
        {
            var safeMessage = ex.Message.Replace(sendKey, "***", StringComparison.Ordinal);
            throw new NotifierException($"Error sending ServerChan message: {safeMessage}");
        }
    }

    /// <summary>
    /// Get the correct API URL based on sendKey format
    /// </summary>
    internal static string GetServerChanApiUrl(string key)
    {
        var sendKey = key?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(sendKey))
        {
            throw new ArgumentException("ServerChan SendKey is empty");
        }

        // Determine whether sendKey is in ServerChan Max (scx-) format and extract UID (strictly case-sensitive)
        if (sendKey.StartsWith("scx-", StringComparison.Ordinal))
        {
            var match = MaxSendKeyRegex.Match(sendKey);
            if (match.Success)
            {
                var uid = match.Groups[1].Value;
                return $"https://{uid}.max.ft07.com/{sendKey}.send";
            }

            throw new ArgumentException("Invalid key format for scx-.");
        }

        // Determine whether sendkey starts with "sctp" and extract the numeric part
        if (sendKey.StartsWith("sctp", StringComparison.Ordinal))
        {
            var match = Sc3SendKeyRegex.Match(sendKey);
            if (match.Success)
            {
                var num = match.Groups[1].Value;
                return $"https://{num}.push.ft07.com/send/{sendKey}.send";
            }

            throw new ArgumentException("Invalid key format for sctp.");
        }

        return $"https://sctapi.ftqq.com/{sendKey}.send";
    }

    /// <summary>
    /// Generate notification description content
    /// </summary>
    private string GenerateDescription(BaseNotificationData data)
    {
        var sb = new StringBuilder();

        // Add event time
        sb.AppendLine($"**time**:{data.Timestamp.ToString("yyyy-MM-dd HH:mm:ss")}");

        // Add event message
        if (!string.IsNullOrEmpty(data.Message))
        {
            sb.AppendLine();
            sb.AppendLine($"**information**:{data.Message}");
        }

        return sb.ToString();
    }
}