using Dapper;
using Microsoft.Extensions.Options;
using Npgsql;

namespace EnterprisePKI.Portal.Services.Notifications;

/// <summary>Sends the reminders that are due, each one once per channel.</summary>
public sealed class ExpiryNotifier(
    IConfiguration configuration,
    IEnumerable<INotificationChannel> channels,
    IOptions<NotificationOptions> options,
    TimeProvider clock,
    ILogger<ExpiryNotifier> logger)
{
    private const long LockId = 0x504B495F45585052; // any number that nothing else uses

    // Without this, the first run would list every certificate that ever expired.
    private const int DaysAfterExpiry = 30;

    // A discovered certificate counts only while it is still on a host. An offline host is judged by its last contact.
    private const string ExpiringCertificates = @"
        WITH present AS (
            SELECT d.CertificateId, e.Hostname FROM CertificateDeployments d JOIN Endpoints e ON e.Id = d.EndpointId
            WHERE e.LastHeartbeat IS NULL OR d.LastSeen > e.LastHeartbeat - INTERVAL '1 day')
        SELECT c.Thumbprint, c.CommonName AS Name, c.NotAfter, FALSE AS IsCa,
               COALESCE(ARRAY_AGG(DISTINCT p.Hostname) FILTER (WHERE p.Hostname IS NOT NULL), '{}') AS Hosts
        FROM Certificates c LEFT JOIN present p ON p.CertificateId = c.Id
        WHERE c.Status <> 'Revoked' AND c.NotAfter > @From AND c.NotAfter < @To
        GROUP BY c.Id
        HAVING c.Status <> 'Discovered' OR COUNT(p.Hostname) > 0
        UNION ALL
        SELECT i.Thumbprint, MIN(i.Subject), MIN(i.NotAfter), TRUE, ARRAY_AGG(DISTINCT e.Hostname)
        FROM InstalledCertificates i JOIN Endpoints e ON e.Id = i.EndpointId
        WHERE i.IssuerType = 'Enterprise' AND (i.Store LIKE '%/Root' OR i.Store LIKE '%/CA') AND i.NotAfter > @From AND i.NotAfter < @To
        GROUP BY i.Thumbprint";

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        await using var db = new NpgsqlConnection(configuration.GetConnectionString("DefaultConnection"));
        await db.OpenAsync(cancellationToken);

        // Several Portals can share a database. Only one of them sends.
        if (!await db.ExecuteScalarAsync<bool>("SELECT pg_try_advisory_lock(@LockId)", new { LockId })) return;
        try
        {
            await SendDueRemindersAsync(db, cancellationToken);
        }
        finally
        {
            await db.ExecuteAsync("SELECT pg_advisory_unlock(@LockId)", new { LockId });
        }
    }

    private async Task SendDueRemindersAsync(NpgsqlConnection db, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var daysBefore = options.Value.EffectiveDaysBefore;

        var due = (await db.QueryAsync<ExpiringCertificate>(ExpiringCertificates,
                new { From = now.AddDays(-DaysAfterExpiry), To = now.AddDays(daysBefore.Max() + 1) }))
            .GroupBy(c => c.Thumbprint, StringComparer.OrdinalIgnoreCase).Select(same => same.OrderByDescending(c => c.IsCa).First())
            .Select(c => (Certificate: c, Reminder: ExpiryMessage.Reminder(c.NotAfter, now, daysBefore)))
            .Where(c => c.Reminder is not null)
            .ToList();

        foreach (var channel in channels.Where(c => c.IsConfigured))
        {
            var sent = (await db.QueryAsync<(string, int)>(
                "SELECT Thumbprint, Reminder FROM ExpiryNotifications WHERE Channel = @Name", new { channel.Name })).ToHashSet();
            var unsent = due.Where(c => !sent.Contains((c.Certificate.Thumbprint, c.Reminder!.Value))).ToList();
            if (unsent.Count == 0) continue;

            try
            {
                await channel.SendAsync(ExpiryMessage.Create([.. unsent.Select(c => c.Certificate)], now, channel.MaxItems), cancellationToken);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Expiry reminders could not be sent by {Channel}. They will be tried again in an hour", channel.Name);
                continue;
            }

            // Recorded after sending: if this fails, a reminder comes twice, which is better than never.
            await db.ExecuteAsync(
                "INSERT INTO ExpiryNotifications (Thumbprint, Reminder, Channel) VALUES (@Thumbprint, @Reminder, @Name) ON CONFLICT DO NOTHING",
                unsent.Select(c => new { c.Certificate.Thumbprint, c.Reminder, channel.Name }));
            logger.LogInformation("PKI_AUDIT: Expiry reminders for {Count} certificates sent by {Channel}", unsent.Count, channel.Name);
        }
    }
}

/// <summary>Looks for due reminders every hour.</summary>
public sealed class ExpiryNotificationWorker(IServiceScopeFactory scopes, ILogger<ExpiryNotificationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using (var scope = scopes.CreateScope())
        {
            if (!scope.ServiceProvider.GetServices<INotificationChannel>().Any(c => c.IsConfigured))
            {
                logger.LogWarning("No notification channel is configured, so nobody is told about expiring certificates. See {Section}", NotificationOptions.Section);
                return;
            }
        }

        // Let the Portal finish starting first.
        await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<ExpiryNotifier>().RunAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Checking for expiring certificates failed. It will be tried again in an hour");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
