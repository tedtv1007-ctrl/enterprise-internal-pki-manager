using Microsoft.Extensions.Options;
using MimeKit;

namespace EnterprisePKI.Portal.Services.Notifications;

/// <summary>Settings under "Portal:Notifications". Each channel is used only if it is filled in.</summary>
public class NotificationOptions
{
    public const string Section = "Portal:Notifications";

    /// <summary>When to remind before the end date. Leave empty for 30, 14, 7 and 1. A last message follows after it.</summary>
    public int[] DaysBefore { get; set; } = [];

    public EmailOptions Email { get; set; } = new();

    /// <summary>The address from the Teams workflow "When a Teams webhook request is received". Anyone who has it can post, so keep it secret.</summary>
    public string? TeamsWebhookUrl { get; set; }

    public int[] EffectiveDaysBefore => DaysBefore.Length > 0 ? DaysBefore : [30, 14, 7, 1];

    /// <summary>Explains the first mistake, or returns null if the settings can be used.</summary>
    public string? FindProblem()
    {
        if (DaysBefore.Any(d => d is < 1 or > 365)) return $"{Section}:DaysBefore must hold numbers from 1 to 365.";

        if (!string.IsNullOrWhiteSpace(TeamsWebhookUrl)
            && !(Uri.TryCreate(TeamsWebhookUrl, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps))
        {
            return $"{Section}:TeamsWebhookUrl must be an https address.";
        }

        if (string.IsNullOrWhiteSpace(Email.Host)) return null;
        if (!MailboxAddress.TryParse(Email.From, out _)) return $"{Section}:Email:From must be an email address.";
        if (Email.To.Length == 0 || !Email.To.All(to => MailboxAddress.TryParse(to, out _))) return $"{Section}:Email:To must hold at least one email address, and only valid ones.";
        if (!string.IsNullOrEmpty(Email.UserName) && Email.Security == EmailSecurity.None) return $"{Section}:Email would send the password unencrypted. Set Security to StartTls or Tls.";
        return null;
    }
}

public class EmailOptions
{
    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public EmailSecurity Security { get; set; } = EmailSecurity.StartTls;
    public string? UserName { get; set; }
    public string? Password { get; set; }
    public string From { get; set; } = string.Empty;
    public string[] To { get; set; } = [];
}

public enum EmailSecurity
{
    /// <summary>Starts unencrypted and must switch to encryption. Usually port 587.</summary>
    StartTls,

    /// <summary>Encrypted from the start. Usually port 465.</summary>
    Tls,

    /// <summary>Never encrypted. Only for an internal mail relay without a password, usually port 25.</summary>
    None
}

/// <summary>Stops the Portal from starting with settings that could never send anything.</summary>
public sealed class NotificationOptionsValidator : IValidateOptions<NotificationOptions>
{
    public ValidateOptionsResult Validate(string? name, NotificationOptions options) =>
        options.FindProblem() is { } problem
            ? ValidateOptionsResult.Fail(problem)
            : ValidateOptionsResult.Success;
}
