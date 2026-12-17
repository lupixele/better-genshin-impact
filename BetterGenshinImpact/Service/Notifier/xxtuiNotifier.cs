using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using BetterGenshinImpact.Service.Notification.Model;
using BetterGenshinImpact.Service.Notifier.Interface;

namespace BetterGenshinImpact.Service.Notifier;

/// <summary>
///     Push channel enumeration
/// </summary>
public enum XxtuiChannel
{
    /// <summary>
    ///     WeChat public account
    /// </summary>
    WX_MP,

    /// <summary>
    ///     Enterprise WeChat group robot
    /// </summary>
    WX_QY_ROBOT,

    /// <summary>
    ///     DingTalk Group Robot
    /// </summary>
    DING_ROBOT,

    /// <summary>
    ///     Bark push
    /// </summary>
    BARK,

    /// <summary>
    ///     SMS or voice call
    /// </summary>
    SMS_VOICE,

    /// <summary>
    ///     Email
    /// </summary>
    EMAIL,

    /// <summary>
    ///     Feishuqun Robot
    /// </summary>
    FEI_SHU_ROBOT,

    /// <summary>
    ///     Custom HTTP interface
    /// </summary>
    CUSTOM_HTTP
}

/// <summary>
///     Push notification implementation using xxtui.com API
/// </summary>
public class XxtuiNotifier : INotifier
{
    private readonly string _apiKey;
    private readonly string _baseUrl;
    private readonly HttpClient _httpClient;

    /// <summary>
    ///     Initialize XxtuiNotifier instance
    /// </summary>
    /// <param name="httpClient"> Notifies the client that </param> is created by the caller
    /// <param name="apiKey">API key of xxtui.com, required </param>
    /// <param name="from">Source, default is "Better Genshin Impact" </param>
    /// <param name="channels">Push channel, the default is WeChat official account </param>
    public XxtuiNotifier(
        HttpClient httpClient,
        string apiKey,
        string from = "BetterGI",
        params XxtuiChannel[] channels)
    {
        _httpClient = httpClient;
        _apiKey = apiKey;
        _baseUrl = "https://www.xxtui.com/xxtui/" + _apiKey;
        From = from.Length > 20 ? from.Substring(0, 20) : from;
        Channels = channels.Length > 0 ? channels : new[] { XxtuiChannel.WX_MP };
    }

    /// <summary>
    ///     Source
    /// </summary>
    public string From { get; set; }

    /// <summary>
    ///     push channel
    /// </summary>
    public XxtuiChannel[] Channels { get; set; }

    /// <summary>
    ///     Notification name
    /// </summary>
    public string Name => "Information push";

    /// <summary>
    ///     Send Notification
    /// </summary>
    /// <param name="data">Notification data</param>
    /// <returns>Task</returns>
    public async Task SendAsync(BaseNotificationData data)
    {
        try
        {
            var message = data.Message ?? "";

            // Format messages, add event types
            message = string.Format("[{0}] {1}", data.Event, message);

            // Check message length limit
            if (message.Length > 2000) message = message.Substring(0, 1997) + "...";

            // Prepare POST request parameters
            var parameters = new Dictionary<string, string>
            {
                ["content"] = message,
                ["from"] = From
            };

            // Add channel parameters
            if (Channels.Length > 0)
            {
                // Use LINQ to simplify channel list generation and avoid possible string interpolation issues
                var channels = string.Join(",", Channels.Select(c => c.ToString()));
                parameters["channel"] = channels;
            }

            // Prepare POST request content
            var content = new FormUrlEncodedContent(parameters);

            // Send POST request
            var response = await _httpClient.PostAsync(_baseUrl, content);

            // Make sure the request is successful
            response.EnsureSuccessStatusCode();

            // Record results (optional)
            var responseContent = await response.Content.ReadAsStringAsync();
            Console.WriteLine("Xxtui push results:" + responseContent);
        }
        catch (System.Exception ex)
        {
            // Log errors
            Console.WriteLine("Failed to send notification via Xxtui:" + ex.Message);
        }
    }
}
