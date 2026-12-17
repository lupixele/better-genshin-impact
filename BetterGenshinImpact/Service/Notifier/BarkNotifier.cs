using System;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Linq;
using BetterGenshinImpact.Service.Notification.Model;
using BetterGenshinImpact.Service.Notifier.Exception;
using BetterGenshinImpact.Service.Notifier.Interface;

namespace BetterGenshinImpact.Service.Notifier
{
    /// <summary>
    /// Bark notification configuration options
    /// </summary>
    public class BarkOptions
    {
        /// <summary>
        /// push title
        /// </summary>
        public string Title { get; set; }

        /// <summary>
        /// Push subtitle
        /// </summary>
        public string Subtitle { get; set; }

        /// <summary>
        /// push content
        /// </summary>
        public string Body { get; set; }

        /// <summary>
        /// DeviceKey
        /// </summary>
        public string DeviceKey { get; set; }

        /// <summary>
        /// Push interruption level: critical (important warning), active (default value), timeSensitive (time-sensitive notification), passive (only added to the notification list)
        /// </summary>
        public string Level { get; set; } = "active";

        /// <summary>
        /// Notification sound, the ringtone will play repeatedly when filling in 1
        /// </summary>
        public string Sound { get; set; } = "bell";

        /// <summary>
        /// Notification volume of important warnings, value range: 0-10, default value is 5 if not passed
        /// </summary>
        public int? Volume { get; set; }

        /// <summary>
        /// Push badge, can be any number
        /// </summary>
        public int? Badge { get; set; }

        /// <summary>
        /// Notification ringtone plays repeatedly, transmit 1 to turn on
        /// </summary>
        public string Call { get; set; }

        /// <summary>
        /// iOS14.5 or below automatically copies push content, and transfers 1 to enable it.
        /// </summary>
        public string AutoCopy { get; set; }

        /// <summary>
        /// Specify the copied content when copying and pushing
        /// </summary>
        public string Copy { get; set; }

        /// <summary>
        /// Set a custom icon for push. The set icon will replace the default Bark icon.
        /// </summary>
        public string Icon { get; set; }

        /// <summary>
        /// Group the messages and the push will be displayed in the notification center by group
        /// </summary>
        public string Group { get; set; } = "default";

        /// <summary>
        /// Encrypted pushed ciphertext
        /// </summary>
        public string Ciphertext { get; set; }

        /// <summary>
        /// Pass 1 to save the push, and pass others without saving the push.
        /// </summary>
        public string IsArchive { get; set; }

        /// <summary>
        /// The URL that jumps when you click push
        /// </summary>
        public string Url { get; set; }

        /// <summary>
        /// When "none" is passed, no pop-up window will pop up when clicking push.
        /// </summary>
        public string Action { get; set; }
    }

    public class BarkNotifier : INotifier
    {
        public string Name { get; set; } = "Bark";

        // Bark API configuration
        private readonly string _apiBaseUrl;
        private readonly string[] _deviceKeys;
        private readonly string[] _group;
        private readonly string[] _sound;
        private readonly HttpClient _httpClient;
        private readonly BarkOptions _defaultOptions;

        /// <summary>
        /// Bark notifier constructor
        /// </summary>
        /// <param name="httpClient">Notifies the client, created by the caller, on which this notifier sets a 10-second timeout </param>
        /// <param name="deviceKeys">Device key, multiple devices separated by comma, semicolon or space </param>
        /// <param name="apiHost">Bark API Basic URL</param>
        /// <param name="options">Bark notification default option </param>
        public BarkNotifier(
            HttpClient httpClient,
            string deviceKeys,
            string apiHost,
            string group,
            string sound,
            string icon,
            BarkOptions options = null)
        {
            // Input validation
            if (string.IsNullOrEmpty(deviceKeys))
                throw new ArgumentException("At least one device key must be provided", nameof(deviceKeys));

            // Make sure the hostname is formatted correctly
            apiHost = apiHost.TrimEnd('/');
            if (!apiHost.StartsWith("http://") && !apiHost.StartsWith("https://"))
                apiHost = "https://" + apiHost;
                
            _apiBaseUrl = apiHost;
            
            // Convert comma separated device key string to array
            _deviceKeys = deviceKeys.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            
            if (_deviceKeys.Length == 0)
                throw new ArgumentException("At least one valid device key must be provided", nameof(deviceKeys));
            
            // Initialize default options
            _defaultOptions = options ?? new BarkOptions();
            _defaultOptions.Group = group;
            _defaultOptions.Sound = sound;
            _defaultOptions.Icon = icon;

            // Using HttpClient to make API calls
            _httpClient = httpClient;
            _httpClient.Timeout = TimeSpan.FromSeconds(10); // Set a reasonable timeout
        }

        /// <summary>
        /// Send notifications asynchronously (use default options)
        /// </summary>
        /// <param name="content">Notification content</param>
        public async Task SendAsync(BaseNotificationData content)
        {
            await SendAsync(content, null);
        }

        /// <summary>
        /// Send notifications asynchronously (custom option)
        /// </summary>
        /// <param name="content">Notification content</param>
        /// <param name="options">Custom Bark Options</param>
        public async Task SendAsync(BaseNotificationData content, BarkOptions options)
        {
            try
            {
                // Merge default and custom options
                var mergedOptions = MergeOptions(_defaultOptions, options);
                
                // Format notification data
                var payload = new Dictionary<string, object>
                {
                    ["title"] = mergedOptions.Title ?? FormatNotificationTitle(content),
                    ["body"] = mergedOptions.Body ?? FormatNotificationBody(content)
                };

                // Add other optional parameters
                if (!string.IsNullOrEmpty(mergedOptions.Subtitle))
                    payload["subtitle"] = mergedOptions.Subtitle;
                
                if (!string.IsNullOrEmpty(mergedOptions.Level))
                    payload["level"] = mergedOptions.Level;
                
                if (!string.IsNullOrEmpty(mergedOptions.Sound))
                    payload["sound"] = mergedOptions.Sound;
                
                if (mergedOptions.Volume.HasValue)
                    payload["volume"] = mergedOptions.Volume.Value;
                
                if (mergedOptions.Badge.HasValue)
                    payload["badge"] = mergedOptions.Badge.Value;
                
                if (!string.IsNullOrEmpty(mergedOptions.Call))
                    payload["call"] = mergedOptions.Call;
                
                if (!string.IsNullOrEmpty(mergedOptions.AutoCopy))
                    payload["autoCopy"] = mergedOptions.AutoCopy;
                
                if (!string.IsNullOrEmpty(mergedOptions.Copy))
                    payload["copy"] = mergedOptions.Copy;
                
                if (!string.IsNullOrEmpty(mergedOptions.Icon))
                    payload["icon"] = mergedOptions.Icon;
                
                if (!string.IsNullOrEmpty(mergedOptions.Group))
                    payload["group"] = mergedOptions.Group;
                
                if (!string.IsNullOrEmpty(mergedOptions.Ciphertext))
                    payload["ciphertext"] = mergedOptions.Ciphertext;
                
                if (!string.IsNullOrEmpty(mergedOptions.IsArchive))
                    payload["isArchive"] = mergedOptions.IsArchive;
                
                if (!string.IsNullOrEmpty(mergedOptions.Url))
                    payload["url"] = mergedOptions.Url;
                
                if (!string.IsNullOrEmpty(mergedOptions.Action))
                    payload["action"] = mergedOptions.Action;

                // Serialized notification data
                var jsonPayload = JsonSerializer.Serialize(payload);
                var httpContent = new StringContent(jsonPayload, Encoding.UTF8, "application/json");

                // Send separate requests for each device
                var tasks = new List<Task>();
                foreach (var deviceKey in _deviceKeys)
                {
                    tasks.Add(SendToDeviceAsync(deviceKey, httpContent, jsonPayload));
                }
                
                // Wait for all requests to complete
                await Task.WhenAll(tasks);
                
                // Check whether there are any exceptions in the task
                foreach (var task in tasks)
                {
                    if (task.Exception != null)
                    {
                        throw task.Exception;
                    }
                }
            }
            catch (System.Exception ex)
            {
                throw new NotifierException($"Bark notification failed to send: {ex.Message}");
            }
        }
        
        /// <summary>
        /// Send a request to a single device
        /// </summary>
        private async Task SendToDeviceAsync(string deviceKey, HttpContent httpContent, string jsonPayload)
        {
            try
            {
                // Build the URL (according to API requirements, the device Key is placed in the URL path)
                var requestUrl = $"{_apiBaseUrl}/{deviceKey}";
                
                // Output request information for debugging
                Console.WriteLine($"Send notification to: {requestUrl}");
                Console.WriteLine($"Request content: {jsonPayload}");
                
                // Send to API endpoint
                var response = await _httpClient.PostAsync(requestUrl, httpContent);
                
                // Read response content
                var responseContent = await response.Content.ReadAsStringAsync();
                
                if (!response.IsSuccessStatusCode)
                {
                    Console.Error.WriteLine($"Server returned error: {(int)response.StatusCode} {response.StatusCode}");
                    Console.Error.WriteLine($"Response content: {responseContent}");
                    throw new HttpRequestException($"Server returned error: {(int)response.StatusCode} {response.StatusCode}, response content: {responseContent}");
                }
                
                Console.WriteLine($"Notification sent successfully: {responseContent}");
            }
            catch (HttpRequestException ex)
            {
                // Record sending failed
                Console.Error.WriteLine($"Notification sending failed for device {deviceKey}: {ex.Message}");
                throw new NotifierException($"Bark notification failed to send (device: {deviceKey}): {ex.Message}");
            }
        }

        /// <summary>
        /// Merge default and custom options
        /// </summary>
        private BarkOptions MergeOptions(BarkOptions defaultOptions, BarkOptions customOptions)
        {
            if (customOptions == null)
                return defaultOptions;

            Console.Error.WriteLine($"customOptions {customOptions}");
            return new BarkOptions
            {
                Title = customOptions.Title ?? defaultOptions.Title,
                Subtitle = customOptions.Subtitle ?? defaultOptions.Subtitle,
                Body = customOptions.Body ?? defaultOptions.Body,
                DeviceKey = customOptions.DeviceKey ?? defaultOptions.DeviceKey,
                Level = customOptions.Level ?? defaultOptions.Level,
                Sound = customOptions.Sound ?? defaultOptions.Sound,
                Volume = customOptions.Volume ?? defaultOptions.Volume,
                Badge = customOptions.Badge ?? defaultOptions.Badge,
                Call = customOptions.Call ?? defaultOptions.Call,
                AutoCopy = customOptions.AutoCopy ?? defaultOptions.AutoCopy,
                Copy = customOptions.Copy ?? defaultOptions.Copy,
                Icon = customOptions.Icon ?? defaultOptions.Icon,
                Group = customOptions.Group ?? defaultOptions.Group,
                Ciphertext = customOptions.Ciphertext ?? defaultOptions.Ciphertext,
                IsArchive = customOptions.IsArchive ?? defaultOptions.IsArchive,
                Url = customOptions.Url ?? defaultOptions.Url,
                Action = customOptions.Action ?? defaultOptions.Action
            };
        }

        /// <summary>
        /// Format notification title
        /// </summary>
        private string FormatNotificationTitle(BaseNotificationData content)
        {
            return $"Notification - {content.GetType().Name}";
        }

        /// <summary>
        /// Format notification text
        /// </summary>
        private string FormatNotificationBody(BaseNotificationData content)
        {
            var bodyBuilder = new StringBuilder();

            foreach (var prop in content.GetType().GetProperties())
            {
                var value = prop.GetValue(content);
                if (value != null)
                {
                    bodyBuilder.AppendLine($"{prop.Name}: {value}");
                }
            }

            return bodyBuilder.ToString();
        }
    }
}