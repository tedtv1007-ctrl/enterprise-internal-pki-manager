using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Dapper;
using Npgsql;
using EnterprisePKI.Portal.Security;
using EnterprisePKI.Shared.Models;
using System.ComponentModel.DataAnnotations;
using System.Data;

namespace EnterprisePKI.Portal.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    [Produces("application/json")]
    public class AgentsController : ControllerBase
    {
        private readonly IConfiguration _configuration;
        private readonly string _connectionString;

        private readonly ILogger<AgentsController> _logger;

        public AgentsController(IConfiguration configuration, ILogger<AgentsController> logger)
        {
            _logger = logger;
            _configuration = configuration;
            _connectionString = _configuration.GetConnectionString("DefaultConnection") ?? "";
        }

        /// <summary>Issues the Collector token for a host, registering the host if needed. Replaces any earlier token.</summary>
        [HttpPost("{hostname}/token")]
        [ProducesResponseType(typeof(AgentToken), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiError), StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> IssueToken([StringLength(255)] string hostname)
        {
            var token = AgentTokens.Create();

            using var db = CreateConnection();
            var registeredName = await db.ExecuteScalarAsync<string>(
                @"INSERT INTO Endpoints (Id, Hostname, Type, TokenHash) VALUES (@Id, @Hostname, 'Windows', @TokenHash)
                  ON CONFLICT (LOWER(Hostname)) DO UPDATE SET TokenHash = @TokenHash
                  RETURNING Hostname",
                new { Id = Guid.NewGuid(), Hostname = hostname, TokenHash = AgentTokens.Hash(token) });

            _logger.LogWarning("PKI_AUDIT: Agent token issued for {Hostname}", registeredName);
            return Ok(new AgentToken(registeredName!, token));
        }

        [HttpDelete("{hostname}/token")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType(typeof(ApiError), StatusCodes.Status404NotFound)]
        public async Task<IActionResult> RevokeToken(string hostname)
        {
            using var db = CreateConnection();
            var rows = await db.ExecuteAsync(
                "UPDATE Endpoints SET TokenHash = NULL WHERE LOWER(Hostname) = LOWER(@Hostname)", new { Hostname = hostname });
            if (rows == 0) return NotFound(new ApiError("NotFound", $"Agent {hostname} was not found."));

            _logger.LogWarning("PKI_AUDIT: Agent token revoked for {Hostname}", hostname);
            return NoContent();
        }

        private IDbConnection CreateConnection() => new NpgsqlConnection(_connectionString);

        [HttpGet]
        [ProducesResponseType(typeof(PaginatedResult<Agent>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiError), StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> GetAll([FromQuery] int page = 1, [FromQuery] int pageSize = 20)
        {
            if (page < 1 || pageSize < 1 || pageSize > 200)
            {
                return BadRequest(new ApiError("ValidationError", "page must be >= 1 and pageSize must be between 1 and 200."));
            }

            using var db = CreateConnection();
            var totalCount = await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM Endpoints");
            var offset = (page - 1) * pageSize;
            var agents = await db.QueryAsync<Agent>(
                @"SELECT Id, Hostname, IPAddress, Type, LastHeartbeat,
                         CASE WHEN LastHeartbeat > CURRENT_TIMESTAMP - INTERVAL '5 minutes' THEN 'Online' ELSE 'Offline' END AS Status
                  FROM Endpoints ORDER BY LastHeartbeat DESC NULLS LAST OFFSET @Offset LIMIT @Limit",
                new { Offset = offset, Limit = pageSize });
                
            return Ok(new PaginatedResult<Agent>
            {
                Items = agents,
                Page = page,
                PageSize = pageSize,
                TotalCount = totalCount
            });
        }
    }
}
