using System.Text.Json.Serialization;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace EnterprisePKI.Portal.Services.Notifications;

public interface INotificationChannel
{
    /// <summary>Stored with every reminder sent, so do not change it.</summary>
    string Name { get; }
    bool IsConfigured { get; }
    int MaxItems { get; }

    /// <summary>Throws if the message was not accepted.</summary>
    Task SendAsync(NotificationMessage message, CancellationToken cancellationToken);
}

public sealed class EmailChannel(IOptions<NotificationOptions> options, ILogger<EmailChannel> logger) : INotificationChannel
{
    private readonly EmailOptions _options = options.Value.Email;

    public string Name => "Email";
    public bool IsConfigured => !string.IsNullOrWhiteSpace(_options.Host);
    public int MaxItems => 200;

    public async Task SendAsync(NotificationMessage message, CancellationToken cancellationToken)
    {
        using var email = new MimeMessage();
        email.From.Add(MailboxAddress.Parse(_options.From));
        email.To.AddRange(_options.To.Select(to => MailboxAddress.Parse(to)));
        email.Subject = message.Subject;
        email.Body = new TextPart("plain") { Text = string.Join("\r\n", message.Items.Select(i => $"- {i}")) + "\r\n" };

        using var client = new SmtpClient { Timeout = 30_000 };
        await client.ConnectAsync(_options.Host!, _options.Port, _options.Security switch
        {
            EmailSecurity.Tls => SecureSocketOptions.SslOnConnect,
            EmailSecurity.None => SecureSocketOptions.None,
            _ => SecureSocketOptions.StartTls
        }, cancellationToken);
        if (!string.IsNullOrEmpty(_options.UserName))
        {
            await client.AuthenticateAsync(_options.UserName, _options.Password ?? "", cancellationToken);
        }

        var result = await client.SendAsync(new TolerantRequest(email), cancellationToken);
        if (result.RejectedRecipients.Count > 0)
        {
            // Not a failure: sending again would only repeat the message for everybody else.
            logger.LogWarning("The mail server refused {Refused} of {Total} recipients", result.RejectedRecipients.Count, _options.To.Length);
        }

        await client.DisconnectAsync(true, cancellationToken);
    }

    /// <summary>By default one closed mailbox stops the message for everybody. MailKit still throws if nobody is accepted.</summary>
    private sealed class TolerantRequest(MimeMessage message) : SmtpSendRequest(message)
    {
        public override void OnRecipientNotAccepted(MailboxAddress recipient, SmtpResponse response)
        {
        }
    }
}

public sealed class TeamsChannel(HttpClient http, IOptions<NotificationOptions> options) : INotificationChannel
{
    private readonly string? _url = options.Value.TeamsWebhookUrl;

    public string Name => "Teams";
    public bool IsConfigured => !string.IsNullOrWhiteSpace(_url);
    public int MaxItems => 30; // Teams refuses messages over 28 KB.

    public async Task SendAsync(NotificationMessage message, CancellationToken cancellationToken)
    {
        // Items hold names from certificates. A RichTextBlock shows them as they are, while a TextBlock would make links of them.
        object title = new { type = "TextBlock", text = message.Subject, weight = "Bolder", size = "Medium", wrap = true };
        var items = message.Items.Select(object (i) => new { type = "RichTextBlock", inlines = new[] { new { type = "TextRun", text = i } } });

        using var response = await http.PostAsJsonAsync(_url, new
        {
            type = "message",
            attachments = new[]
            {
                new
                {
                    contentType = "application/vnd.microsoft.card.adaptive",
                    content = new AdaptiveCard([title, .. items])
                }
            }
        }, cancellationToken);

        // The address is a secret, so it must stay out of the error.
        if (!response.IsSuccessStatusCode) throw new HttpRequestException($"Teams answered with status {(int)response.StatusCode}.");
    }

    private sealed record AdaptiveCard(object[] Body)
    {
        [JsonPropertyName("$schema")] public string Schema => "http://adaptivecards.io/schemas/adaptive-card.json";
        public string Type => "AdaptiveCard";
        public string Version => "1.4";
    }
}
