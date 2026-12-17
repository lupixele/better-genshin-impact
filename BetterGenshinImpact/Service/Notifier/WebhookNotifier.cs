using BetterGenshinImpact.Service.Notifier.Exception;
using BetterGenshinImpact.Service.Notifier.Interface;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using BetterGenshinImpact.Service.Notification;
using BetterGenshinImpact.Service.Notification.Model;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;

namespace BetterGenshinImpact.Service.Notifier;

public class WebhookNotifier : INotifier
{
    public string Name { get; set; } = "Webhook";

    public string Endpoint { get; set; }

    // Add send_to attribute
    private string SendTo { get; set; }

    private readonly HttpClient _httpClient;

    private readonly JsonSerializerOptions _jsonSerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    public WebhookNotifier(HttpClient httpClient, NotificationConfig config)
    {
        _httpClient = httpClient;
        Endpoint = config.WebhookEndpoint;
        SendTo = config.WebhookSendTo; // Initialize send_to attribute
    }

    public async Task SendAsync(BaseNotificationData content)
    {
        if (string.IsNullOrEmpty(Endpoint))
        {
            throw new NotifierException("Webhook address is empty");
        }

        try
        {
            var response = await _httpClient.PostAsync(Endpoint, TransformData(content));

            if (!response.IsSuccessStatusCode)
            {
                throw new NotifierException($"Webhook call failed with code: {response.StatusCode}");
            }
        }
        catch (NotifierException)
        {
            throw;
        }
        catch (System.Exception ex)
        {
            throw new NotifierException($"Error sending webhook: {ex.Message}");
        }
    }

    private StringContent TransformData(BaseNotificationData notificationData)
    {
        // Use the SendTo attribute to set the send_to field and merge the contents of notification_data into the outer dictionary
        var dataToSend = new Dictionary<string, object?>
        {
            { "send_to", SendTo },
            { "event", notificationData.Event },
            { "result", notificationData.Result },
            { "timestamp", notificationData.Timestamp },
            // Modify the processing method of screenshot data, first convert it to a byte array and then encode it in Base64
            { "screenshot", ConvertToBase64(notificationData.Screenshot) },
            { "message", notificationData.Message },
            { "data", notificationData.Data }
        };

        var serializedData = JsonSerializer.Serialize(dataToSend, _jsonSerializerOptions);

        return new StringContent(serializedData, Encoding.UTF8, "application/json");
    }

    // Added new helper method for converting images to Base64 strings
    private static string? ConvertToBase64(Image<Rgb24>? imageObj)
    {
        if (imageObj == null)
        {
            return null;
        }

        using var ms = new MemoryStream();
        imageObj.Save(ms, new JpegEncoder());
        return Convert.ToBase64String(ms.ToArray());
    }
}
