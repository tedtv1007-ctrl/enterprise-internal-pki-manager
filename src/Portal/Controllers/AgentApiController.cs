using Dapper;
using EnterprisePKI.Portal.Security;
using EnterprisePKI.Portal.Services;
using EnterprisePKI.Shared.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace EnterprisePKI.Portal.Controllers;

/// <summary>
/// What a Collector may do. The host always comes from the Collector's token, never from the request,
/// so one Collector cannot act for another.
/// </summary>
[ApiController]
[Route("api/agent")]
[Authorize(Policy = "Agent")]
[Produces("application/json")]
public class AgentApiController : ControllerBase
{
    private static readonly HashSet<string> AllowedStatuses = ["InProgress", "Completed", "Failed"];

    private readonly string _connectionString;
    private readonly HashSet<string> _enterpriseRoots;
    private readonly IDataProtectorFacade _protector;
    private readonly ILogger<AgentApiController> _logger;

    public AgentApiController(IConfiguration configuration, IDataProtectorFacade protector, ILogger<AgentApiController> logger)
    {
        _connectionString = configuration.GetConnectionString("DefaultConnection") ?? "";
        _enterpriseRoots = (configuration.GetSection("Portal:EnterpriseRootThumbprints").Get<string[]>() ?? [])
            .Select(t => t.Replace(" ", "")).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _protector = protector;
        _logger = logger;
    }

    private string Host => User.FindFirst(AgentTokens.HostClaim)!.Value;

    private NpgsqlConnection CreateConnection() => new(_connectionString);

    [HttpPost("heartbeat")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Heartbeat()
    {
        using var db = CreateConnection();
        await db.ExecuteAsync("UPDATE Endpoints SET LastHeartbeat = CURRENT_TIMESTAMP WHERE Hostname = @Host", new { Host });
        return NoContent();
    }

    /// <summary>The host's pending jobs, including the PFX and its password.</summary>
    [HttpGet("jobs")]
    [ProducesResponseType(typeof(IEnumerable<DeploymentJob>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetPendingJobs()
    {
        using var db = CreateConnection();
        var jobs = (await db.QueryAsync<DeploymentJob>(
            "SELECT * FROM DeploymentJobs WHERE LOWER(TargetHostname) = LOWER(@Host) AND Status = 'Pending'", new { Host }))
            .Select(job => DeploymentJobSecretMapper.ForCollector(job, _protector))
            .ToList();

        _logger.LogInformation("PKI_AUDIT: {Count} pending deployment jobs handed to agent {Hostname}", jobs.Count, Host);
        return Ok(jobs);
    }

    [HttpPost("jobs/{id:guid}/status")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateJobStatus(Guid id, [FromBody] DeploymentStatusUpdate update)
    {
        if (!AllowedStatuses.Contains(update.Status))
        {
            return BadRequest(new ApiError("ValidationError", "Status must be InProgress, Completed or Failed."));
        }

        using var db = CreateConnection();
        var rows = await db.ExecuteAsync(
            @"UPDATE DeploymentJobs SET Status = @Status, ErrorMessage = @ErrorMessage, CompletedAt = @CompletedAt
              WHERE Id = @Id AND LOWER(TargetHostname) = LOWER(@Host) AND Status IN ('Pending', 'InProgress')",
            new
            {
                Id = id,
                Host,
                update.Status,
                update.ErrorMessage,
                CompletedAt = update.Status == "Completed" ? DateTime.UtcNow : (DateTime?)null
            });

        if (rows == 0)
        {
            return NotFound(new ApiError("NotFound", $"This host has no unfinished deployment job {id}."));
        }

        _logger.LogInformation("PKI_AUDIT: Deployment job {JobId} set to {Status} by agent {Hostname}", id, update.Status, Host);
        return Ok();
    }

    [HttpPost("discovery")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> ReportDiscovery(DiscoveryReport report)
    {
        if (!string.IsNullOrWhiteSpace(report.Hostname) && !string.Equals(report.Hostname, Host, StringComparison.OrdinalIgnoreCase))
        {
            // Usually a token copied to the wrong server. Recording it would put certificates on the wrong host.
            _logger.LogWarning("PKI_AUDIT: Agent {Hostname} sent a discovery report for another host", Host);
            return StatusCode(StatusCodes.Status403Forbidden,
                new ApiError("Forbidden", $"This token belongs to {Host}, but the report is for another host."));
        }

        using var db = CreateConnection();
        await db.OpenAsync();
        using var transaction = await db.BeginTransactionAsync();

        await SaveInstalledCertificatesAsync(report, db, transaction);

        foreach (var discovered in report.Certificates.Where(BelongsInInventory))
        {
            await db.ExecuteAsync(
                @"INSERT INTO Certificates (Id, CommonName, SerialNumber, Thumbprint, IssuerDN, NotBefore, NotAfter, Algorithm, KeySize, Status)
                  VALUES (@Id, @CommonName, @SerialNumber, @Thumbprint, @IssuerDN, @NotBefore, @NotAfter, @Algorithm, @KeySize, @Status)
                  ON CONFLICT (Thumbprint) DO UPDATE
                      SET IssuerDN = EXCLUDED.IssuerDN, Algorithm = EXCLUDED.Algorithm, KeySize = EXCLUDED.KeySize
                      WHERE Certificates.Status = 'Discovered' AND Certificates.IssuerDN = 'Unknown'",
                DiscoveredCertificateMapper.ToUnmanagedCertificate(Guid.NewGuid(), discovered),
                transaction);

            await db.ExecuteAsync(
                @"INSERT INTO CertificateDeployments (CertificateId, EndpointId, LastSeen)
                  SELECT c.Id, e.Id, CURRENT_TIMESTAMP FROM Certificates c, Endpoints e
                  WHERE c.Thumbprint = @Thumbprint AND e.Hostname = @Host
                  ON CONFLICT (CertificateId, EndpointId) DO UPDATE SET LastSeen = CURRENT_TIMESTAMP",
                new { discovered.Thumbprint, Host },
                transaction);
        }

        await transaction.CommitAsync();
        return Ok(new { Message = "Discovery processed successfully" });
    }

    /// <summary>The inventory holds the certificates that servers use, not the CAs they trust or their users' own certificates.</summary>
    private static bool BelongsInInventory(CertificateDiscovery certificate) =>
        !certificate.StoreLocation.EndsWith("/Root", StringComparison.Ordinal)
        && !certificate.StoreLocation.EndsWith("/CA", StringComparison.Ordinal)
        && !certificate.StoreLocation.StartsWith("User:", StringComparison.Ordinal);

    /// <summary>Replaces what is known about the stores in the report, so removed certificates disappear.</summary>
    private async Task SaveInstalledCertificatesAsync(DiscoveryReport report, NpgsqlConnection db, NpgsqlTransaction transaction)
    {
        var endpointId = await db.ExecuteScalarAsync<Guid>("SELECT Id FROM Endpoints WHERE Hostname = @Host", new { Host }, transaction);
        var deployedByPortal = (await db.QueryAsync<string>(
            @"SELECT c.Thumbprint FROM DeploymentJobs j JOIN Certificates c ON c.Id = j.CertificateId
              WHERE LOWER(j.TargetHostname) = LOWER(@Host) AND j.Status = 'Completed'", new { Host }, transaction))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        await db.ExecuteAsync("DELETE FROM InstalledCertificates WHERE EndpointId = @endpointId AND Store = ANY(@ScannedStores)",
            new { endpointId, report.ScannedStores }, transaction);

        var rows = report.Certificates.Where(c => report.ScannedStores.Contains(c.StoreLocation)).Select(c =>
        {
            var issuerType = CertificateOrigin.IssuerType(c, _enterpriseRoots);
            var installMethod = CertificateOrigin.InstallMethod(c, deployedByPortal);
            return new
            {
                endpointId,
                Store = c.StoreLocation,
                c.Thumbprint,
                Subject = c.CommonName,
                c.IssuerDN,
                NotAfter = c.NotAfter.ToUniversalTime(),
                issuerType,
                installMethod,
                IsUnrecognizedRoot = CertificateOrigin.IsUnrecognizedRoot(c.StoreLocation, issuerType, installMethod)
            };
        });
        await db.ExecuteAsync(
            @"INSERT INTO InstalledCertificates (EndpointId, Store, Thumbprint, Subject, IssuerDN, NotAfter, IssuerType, InstallMethod, IsUnrecognizedRoot)
              VALUES (@endpointId, @Store, @Thumbprint, @Subject, @IssuerDN, @NotAfter, @issuerType, @installMethod, @IsUnrecognizedRoot)
              ON CONFLICT DO NOTHING", rows, transaction);
    }
}

public class DeploymentStatusUpdate
{
    public string Status { get; set; } = string.Empty;
    public string? ErrorMessage { get; set; }
}
