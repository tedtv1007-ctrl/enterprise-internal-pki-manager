using Dapper;
using EnterprisePKI.Shared.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace EnterprisePKI.Portal.Controllers;

/// <summary>The certificates in every host's stores, and where they seem to come from.</summary>
[ApiController]
[Route("api/installed-certificates")]
[Authorize]
[Produces("application/json")]
public class InstalledCertificatesController(IConfiguration configuration) : ControllerBase
{
    private const string Filter = @"
        FROM InstalledCertificates i JOIN Endpoints e ON e.Id = i.EndpointId
        WHERE (@Hostname IS NULL OR LOWER(e.Hostname) = LOWER(@Hostname))
          AND (@IssuerType IS NULL OR i.IssuerType = @IssuerType)
          AND (@InstallMethod IS NULL OR i.InstallMethod = @InstallMethod)
          AND (NOT @UnrecognizedRoots OR i.IsUnrecognizedRoot)
          AND (@Search IS NULL OR POSITION(LOWER(@Search) IN LOWER(CONCAT_WS(' ', i.Subject, i.IssuerDN, i.Thumbprint, i.Store, e.Hostname))) > 0)";

    [HttpGet]
    [ProducesResponseType(typeof(PaginatedResult<InstalledCertificate>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> GetAll(
        string? hostname, string? issuerType, string? installMethod, string? search, bool unrecognizedRoots = false, int page = 1, int pageSize = 20)
    {
        if (page < 1 || pageSize < 1 || pageSize > 200)
        {
            return BadRequest(new ApiError("ValidationError", "page must be >= 1 and pageSize must be between 1 and 200."));
        }

        var parameters = new
        {
            Hostname = hostname,
            IssuerType = issuerType,
            InstallMethod = installMethod,
            Search = search,
            UnrecognizedRoots = unrecognizedRoots,
            Offset = (page - 1) * pageSize,
            Limit = pageSize
        };

        await using var db = new NpgsqlConnection(configuration.GetConnectionString("DefaultConnection"));
        return Ok(new PaginatedResult<InstalledCertificate>
        {
            TotalCount = await db.ExecuteScalarAsync<int>("SELECT COUNT(*)" + Filter, parameters),
            Items = await db.QueryAsync<InstalledCertificate>(
                "SELECT e.Hostname, i.*" + Filter + @"
                 ORDER BY i.IsUnrecognizedRoot DESC, e.Hostname, i.Store, i.Subject, i.Thumbprint OFFSET @Offset LIMIT @Limit", parameters),
            Page = page,
            PageSize = pageSize
        });
    }
}
