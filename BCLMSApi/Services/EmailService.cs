using System.Net;
using System.Net.Mail;
using System.Net.Mime;
using System.Text;

namespace BCLMSApi.Services;

public class EmailService(ISystemSettingsService systemSettings, IWebHostEnvironment environment) : IEmailService
{
    private const int SmtpTimeoutMilliseconds = 30000;

    public async Task SendEmailOffice365Async(string to, string subject, string body, IReadOnlyDictionary<string, string>? inlineImages = null)
    {
        var settings = await systemSettings.GetEmailSettingsAsync();
        if (!int.TryParse(settings.Port, out var port) || string.IsNullOrWhiteSpace(settings.Host)
            || string.IsNullOrWhiteSpace(settings.FromAddress)
            || string.IsNullOrWhiteSpace(settings.Username)
            || string.IsNullOrWhiteSpace(settings.Password))
        {
            throw new InvalidOperationException("Office 365 email settings are incomplete. Configure the SMTP host, port, sender, username, and password.");
        }

        using var smtpClient = new SmtpClient(settings.Host, port)
        {
            EnableSsl = true,
            UseDefaultCredentials = false,
            Credentials = new NetworkCredential(settings.Username, settings.Password),
            Timeout = SmtpTimeoutMilliseconds,
        };
        using var mailMessage = new MailMessage
        {
            From = new MailAddress(settings.FromAddress),
            Subject = subject,
        };
        mailMessage.To.Add(new MailAddress(to));

        using var htmlView = AlternateView.CreateAlternateViewFromString(body, Encoding.UTF8, MediaTypeNames.Text.Html);
        var imageStreams = new List<FileStream>();
        var linkedResources = new List<LinkedResource>();
        try
        {
            if (inlineImages is not null)
            {
                foreach (var image in inlineImages)
                {
                    var filePath = Path.Combine(environment.ContentRootPath, "EmailAssets", image.Value);
                    if (!File.Exists(filePath))
                    {
                        throw new InvalidOperationException($"Email image asset '{image.Value}' is missing.");
                    }

                    var stream = File.OpenRead(filePath);
                    var resource = new LinkedResource(stream, GetImageMediaType(filePath))
                    {
                        ContentId = image.Key,
                        TransferEncoding = TransferEncoding.Base64
                    };
                    imageStreams.Add(stream);
                    linkedResources.Add(resource);
                    htmlView.LinkedResources.Add(resource);
                }
            }

            mailMessage.AlternateViews.Add(htmlView);

            await smtpClient.SendMailAsync(mailMessage);
        }
        catch (SmtpException)
        {
            throw;
        }
        finally
        {
            foreach (var resource in linkedResources) resource.Dispose();
            foreach (var stream in imageStreams) stream.Dispose();
        }
    }

    private static string GetImageMediaType(string filePath) =>
        string.Equals(Path.GetExtension(filePath), ".jpg", StringComparison.OrdinalIgnoreCase)
            || string.Equals(Path.GetExtension(filePath), ".jpeg", StringComparison.OrdinalIgnoreCase)
            ? MediaTypeNames.Image.Jpeg
            : MediaTypeNames.Image.Png;
}
