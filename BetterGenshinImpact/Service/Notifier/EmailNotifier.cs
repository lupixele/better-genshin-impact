using System.IO;
using System.Text;
using System.Threading.Tasks;
using BetterGenshinImpact.Service.Notification.Model;
using BetterGenshinImpact.Service.Notifier.Exception;
using BetterGenshinImpact.Service.Notifier.Interface;
using MailKit.Security;
using MimeKit;
using SixLabors.ImageSharp;

namespace BetterGenshinImpact.Service.Notifier
{
    public class EmailNotifier : INotifier
    {
        // Sender configuration
        private readonly string _fromEmail;
        private readonly string _fromName;
        private readonly string _smtpPassword;
        private readonly int _smtpPort;

        // SMTP server configuration
        private readonly string _smtpServer;
        private readonly string _smtpUsername;

        public EmailNotifier(
            string smtpServer,
            int smtpPort,
            string smtpUsername,
            string smtpPassword,
            string fromEmail,
            string fromName,
            string toEmail = "")
        {
            _smtpServer = smtpServer;
            _smtpPort = smtpPort;
            _smtpUsername = smtpUsername;
            _smtpPassword = smtpPassword;
            _fromEmail = fromEmail;
            _fromName = fromName;
            ToEmail = toEmail;
        }

        // Recipient Email
        public string ToEmail { get; set; }
        public string Name { get; set; } = "Email";

        public async Task SendAsync(BaseNotificationData content)
        {
            if (string.IsNullOrEmpty(ToEmail))
            {
                throw new NotifierException("Recipient email address is empty");
            }

            // Create email message
            var message = new MimeMessage();
            message.From.Add(new MailboxAddress(_fromName, _fromEmail));
            message.To.Add(new MailboxAddress("", ToEmail));
            message.Subject = FormatEmailSubject(content);

            var bodyBuilder = new BodyBuilder
            {
                HtmlBody = FormatEmailBody(content)
            };

            // Add image attachment if present
            if (content.Screenshot != null)
            {
                using var memoryStream = new MemoryStream();
                // Save image to memory stream
                await content.Screenshot.SaveAsJpegAsync(memoryStream);
                memoryStream.Position = 0; // reset stream position
                    
                // Add attachment
                var attachment = await bodyBuilder.Attachments.AddAsync("screenshot.jpg", memoryStream, ContentType.Parse("image/jpeg"));
                attachment.ContentId = "screenshot";
            }

            message.Body = bodyBuilder.ToMessageBody();

            // Send email using MailKit
            using var smtpClient = new MailKit.Net.Smtp.SmtpClient();
            try
            {
                // Choose the appropriate connection method based on the server and port
                var secureSocketOptions = GetSecureSocketOptions();
                    
                await smtpClient.ConnectAsync(_smtpServer, _smtpPort, secureSocketOptions);
                    
                // If the server requires authentication, log in
                if (!string.IsNullOrEmpty(_smtpUsername))
                {
                    await smtpClient.AuthenticateAsync(_smtpUsername, _smtpPassword);
                }

                await smtpClient.SendAsync(message);
                await smtpClient.DisconnectAsync(true);
            }
            catch (System.Exception ex)
            {
                var errorMessage = $"Failed to send email: {ex.Message}";
                throw new NotifierException(errorMessage);
            }
        }

        /// <summary>
        /// Select the appropriate SecureSocketOptions based on the server address and port number
        /// </summary>
        private SecureSocketOptions GetSecureSocketOptions()
        {
            // For known special server configurations
            if (IsKnownServerWithSpecialRequirements(_smtpServer, _smtpPort, out var secureSocketOption))
            {
                return secureSocketOption;
            }

            // General rules
            return _smtpPort switch
            {
                465 => SecureSocketOptions.SslOnConnect,
                587 => SecureSocketOptions.StartTls, // Most providers use STARTTLS
                25 => SecureSocketOptions.None,
                _ => SecureSocketOptions.Auto // Other ports let MailKit auto-negotiate
            };
        }

        /// <summary>
        /// Check if it is a server known to have special requirements
        /// </summary>
        private bool IsKnownServerWithSpecialRequirements(string server, int port, out SecureSocketOptions option)
        {
            option = SecureSocketOptions.Auto;
            
            // NetEase Mailbox Series - Port 587 uses SSL
            if ((server.Contains("163.com") || 
                 server.Contains("126.com") || 
                 server.Contains("yeah.net")) && port == 587)
            {
                option = SecureSocketOptions.SslOnConnect;
                return true;
            }
            
            // You can continue to add other known special configurations
            // For example:
            // if (server.Contains("some-special-server.com") && port == 587)
            // {
            //     option = SecureSocketOptions.SslOnConnect;
            //     return true;
            // }
            
            return false;
        }
        
        private string FormatEmailSubject(BaseNotificationData content)
        {
            // The email subject format can be customized according to actual needs
            return $"Notification - {content.GetType().Name}";
        }

        private string FormatEmailBody(BaseNotificationData content)
        {
            var builder = new StringBuilder();
            builder.AppendLine("<html><body style='font-family: Arial, sans-serif;'>");

            // Add notification title
            builder.AppendLine("<h2 style='color: #333;'>通知详情</h2>");

            // Add notification content
            foreach (var prop in content.GetType().GetProperties())
            {
                // Skip the Screenshot attribute, it is handled separately
                if (prop.Name == "Screenshot")
                    continue;

                var value = prop.GetValue(content);
                if (value != null)
                {
                    builder.AppendFormat("<p><strong>{0}:</strong> {1}</p>", prop.Name, value);
                }
            }

            // Add prompt information
            if (content.Screenshot != null)
            {
                builder.AppendLine("<p><em>截图已作为附件添加到邮件中。</em></p>");
            }
            
            builder.AppendLine("</body></html>");
            return builder.ToString();
        }
    }
}