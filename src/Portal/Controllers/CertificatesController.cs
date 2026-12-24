using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Dapper;
using Npgsql;
using EnterprisePKI.Shared.Models;
using System.Data;

namespace EnterprisePKI.Portal.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    [Produces("application/json")]
    public class CertificatesController : ControllerBase
    {
        private readonly IConfiguration _configuration;
        private readonly string _connectionString;
        private readonly Services.GatewayService _gatewayService;
        private readonly ILogger<CertificatesController> _logger;

        public CertificatesController(IConfiguration configuration, Services.GatewayService gatewayService, ILogger<CertificatesController> logger)
        {
            _configuration = configuration;
            _connectionString = _configuration.GetConnectionString("DefaultConnection") ?? "";
            _gatewayService = gatewayService;
            _logger = logger;
        }

        private IDbConnection CreateConnection() => new NpgsqlConnection(_connectionString);

        private static void PrepareForDisplay(Certificate certificate)
        {
            certificate.RawData = null;

            // Nothing updates the stored status when a certificate runs out, so work it out when reading.
            if (certificate.Status != "Revoked" && certificate.NotAfter <= DateTime.UtcNow)
            {
                certificate.Status = "Expired";
            }
        }

        [HttpGet]
        [ProducesResponseType(typeof(PaginatedResult<Certificate>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiError), StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> GetAll([FromQuery] int page = 1, [FromQuery] int pageSize = 20)
        {
            if (page < 1 || pageSize < 1 || pageSize > 200)
            {
                return BadRequest(new ApiError("ValidationError", "page must be >= 1 and pageSize must be between 1 and 200."));
            }

            using var db = CreateConnection();
            var totalCount = await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM Certificates");
            var offset = (page - 1) * pageSize;
            var certs = await db.QueryAsync<Certificate>(
                "SELECT * FROM Certificates ORDER BY NotAfter ASC OFFSET @Offset LIMIT @Limit", 
                new { Offset = offset, Limit = pageSize });

            foreach (var c in certs) PrepareForDisplay(c);
            
            return Ok(new PaginatedResult<Certificate>
            {
                Items = certs,
                Page = page,
                PageSize = pageSize,
                TotalCount = totalCount
            });
        }

        [HttpGet("{id}")]
        [ProducesResponseType(typeof(Certificate), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiError), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> GetById(Guid id)
        {
            using var db = CreateConnection();
            var cert = await db.QueryFirstOrDefaultAsync<Certificate>("SELECT * FROM Certificates WHERE Id = @Id", new { Id = id });
            if (cert == null) return NotFound(new ApiError("NotFound", $"Certificate {id} not found"));
            PrepareForDisplay(cert);
            return Ok(cert);
        }

        [HttpPost]
        [ProducesResponseType(typeof(Certificate), StatusCodes.Status201Created)]
        [ProducesResponseType(typeof(ApiError), StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> Create(Certificate cert)
        {
            if (!ModelState.IsValid) return BadRequest(new ApiError("ValidationError", "Invalid certificate data", ModelState));
            cert.Id = Guid.NewGuid();
            cert.CreatedAt = DateTime.UtcNow;
            cert.UpdatedAt = DateTime.UtcNow;

            using var db = CreateConnection();
            var sql = @"INSERT INTO Certificates (Id, CommonName, SerialNumber, Thumbprint, IssuerDN, NotBefore, NotAfter, Algorithm, KeySize, IsPQC, RawData, Status, CreatedAt, UpdatedAt)
                        VALUES (@Id, @CommonName, @SerialNumber, @Thumbprint, @IssuerDN, @NotBefore, @NotAfter, @Algorithm, @KeySize, @IsPQC, @RawData, @Status, @CreatedAt, @UpdatedAt)";
            
            await db.ExecuteAsync(sql, cert);
            return CreatedAtAction(nameof(GetById), new { id = cert.Id }, cert);
        }

        [HttpPost("request")]
        [ProducesResponseType(typeof(CertificateRequestResult), StatusCodes.Status201Created)]
        [ProducesResponseType(typeof(ApiError), StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> RequestCertificate(CertificateRequest req)
        {
            if (string.IsNullOrWhiteSpace(req.Requester)
                || string.IsNullOrWhiteSpace(req.CSR)
                || string.IsNullOrWhiteSpace(req.TemplateName))
            {
                return BadRequest(new ApiError("ValidationError", "Requester, CSR, and TemplateName are required."));
            }

            var principal = User?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? "unknown";
            _logger.LogInformation("PKI_AUDIT: Certificate request initiated by {Principal} for requester {Requester}, template {Template}",
                principal, req.Requester, req.TemplateName);

            req.Id = Guid.NewGuid();
            req.RequestedAt = DateTime.UtcNow;
            req.Status = "Pending";

            using var db = CreateConnection();
            var sql = @"INSERT INTO CertificateRequests (Id, Requester, CSR, TemplateName, Status, RequestedAt)
                        VALUES (@Id, @Requester, @CSR, @TemplateName, @Status, @RequestedAt)";
            
            await db.ExecuteAsync(sql, req);

            // Forward to Gateway
            var issuance = await _gatewayService.RequestIssuanceAsync(req);
            if (issuance.Certificate is { } issuedCert)
            {
                // Save the certificate
                issuedCert.Id = Guid.NewGuid();
                issuedCert.CreatedAt = DateTime.UtcNow;
                issuedCert.UpdatedAt = DateTime.UtcNow;
                issuedCert.Status = "Active";

                var certSql = @"INSERT INTO Certificates (Id, CommonName, SerialNumber, Thumbprint, IssuerDN, NotBefore, NotAfter, Algorithm, KeySize, IsPQC, RawData, Status, CreatedAt, UpdatedAt)
                            VALUES (@Id, @CommonName, @SerialNumber, @Thumbprint, @IssuerDN, @NotBefore, @NotAfter, @Algorithm, @KeySize, @IsPQC, @RawData, @Status, @CreatedAt, @UpdatedAt)";
                await db.ExecuteAsync(certSql, issuedCert);

                // Update Request Status
                await db.ExecuteAsync("UPDATE CertificateRequests SET Status = 'Issued', CertificateId = @CertId WHERE Id = @RequestId", 
                    new { CertId = issuedCert.Id, RequestId = req.Id });

                _logger.LogInformation("PKI_AUDIT: Certificate issued — RequestId={RequestId}, CertificateId={CertificateId}, CN={CommonName}, by {Principal}",
                    req.Id, issuedCert.Id, issuedCert.CommonName, principal);

                return CreatedAtAction(
                    nameof(GetRequestById),
                    new { id = req.Id },
                    new CertificateRequestResult(req.Id, "Issued", issuedCert.Id));
            }

            if (issuance.Outcome == Services.IssuanceOutcome.Rejected)
            {
                await db.ExecuteAsync("UPDATE CertificateRequests SET Status = 'Rejected' WHERE Id = @RequestId", new { RequestId = req.Id });

                _logger.LogWarning("PKI_AUDIT: Certificate request rejected — RequestId={RequestId}, Reason={Reason}, by {Principal}",
                    req.Id, issuance.Reason, principal);

                return CreatedAtAction(
                    nameof(GetRequestById),
                    new { id = req.Id },
                    new CertificateRequestResult(req.Id, "Rejected", Reason: issuance.Reason));
            }

            return CreatedAtAction(
                nameof(GetRequestById),
                new { id = req.Id },
                new CertificateRequestResult(req.Id, "Pending"));
        }

        [HttpGet("requests/{id:guid}")]
        [ProducesResponseType(typeof(CertificateRequest), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiError), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> GetRequestById(Guid id)
        {
            using var db = CreateConnection();
            var request = await db.QueryFirstOrDefaultAsync<CertificateRequest>(
                "SELECT * FROM CertificateRequests WHERE Id = @Id",
                new { Id = id });

            if (request is null)
            {
                return NotFound(new ApiError("NotFound", $"Certificate request {id} not found"));
            }

            return Ok(request);
        }
    }
}
