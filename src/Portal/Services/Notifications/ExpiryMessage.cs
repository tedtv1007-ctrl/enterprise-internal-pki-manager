namespace EnterprisePKI.Portal.Services.Notifications;

public class ExpiringCertificate
{
    public string Thumbprint { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public DateTime NotAfter { get; set; }
    public bool IsCa { get; set; }
    public string[] Hosts { get; set; } = [];
}

public sealed record NotificationMessage(string Subject, IReadOnlyList<string> Items);

/// <summary>Decides when a certificate needs a reminder, and what it says.</summary>
public static class ExpiryMessage
{
    private const int MaxHosts = 5;
    private const int MaxNameLength = 200;

    /// <summary>The reminder that is due: the number of days it belongs to, 0 once expired, or null if it is too early.</summary>
    public static int? Reminder(DateTime notAfter, DateTime now, IEnumerable<int> daysBefore)
    {
        if (notAfter <= now) return 0;
        var daysLeft = DaysLeft(notAfter, now);
        return daysBefore.Where(d => daysLeft <= d).Select(d => (int?)d).Min();
    }

    public static NotificationMessage Create(IReadOnlyCollection<ExpiringCertificate> certificates, DateTime now, int maxItems)
    {
        var expired = certificates.Count(c => c.NotAfter <= now);
        var expiring = certificates.Count - expired;
        var parts = new List<string>();
        if (expired > 0) parts.Add($"{Count(expired)} expired");
        if (expiring > 0) parts.Add(expired > 0 ? $"{expiring} expiring soon" : $"{Count(expiring)} expiring soon");

        var items = certificates.OrderBy(c => c.NotAfter).Take(maxItems).Select(c => Describe(c, now)).ToList();
        if (certificates.Count > maxItems) items.Add($"...and {certificates.Count - maxItems} more. See the certificate inventory.");
        return new NotificationMessage($"PKI Manager: {string.Join(", ", parts)}", items);
    }

    private static string Describe(ExpiringCertificate certificate, DateTime now)
    {
        var daysLeft = DaysLeft(certificate.NotAfter, now);
        var when = certificate.NotAfter <= now ? "EXPIRED"
            : daysLeft == 0 ? "Expires today,"
            : $"{daysLeft} {(daysLeft == 1 ? "day" : "days")} left,";

        var text = $"{when} {certificate.NotAfter:yyyy-MM-dd}: {Clean(certificate.Name)}";
        if (certificate.IsCa) text += " [company CA: every certificate it issued stops working too]";
        if (certificate.Hosts.Length > 0)
        {
            text += $" (on {string.Join(", ", certificate.Hosts.Take(MaxHosts).Select(Clean))}";
            text += certificate.Hosts.Length > MaxHosts ? $" and {certificate.Hosts.Length - MaxHosts} more)" : ")";
        }

        return text;
    }

    private static int DaysLeft(DateTime notAfter, DateTime now) => (notAfter.Date - now.Date).Days;

    private static string Count(int number) => number == 1 ? "1 certificate" : $"{number} certificates";

    // Names come from certificates found on hosts, so they may hold anything.
    private static string Clean(string text)
    {
        var clean = string.Concat(text.Select(c => char.IsControl(c) ? ' ' : c));
        return clean.Length > MaxNameLength ? clean[..MaxNameLength] + "..." : clean;
    }
}
