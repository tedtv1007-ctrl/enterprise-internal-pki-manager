using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Dapper;
using EnterprisePKI.Portal.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Options;
using Npgsql;

namespace EnterprisePKI.Portal;

public sealed class PortalApiBearerAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    private const string BearerPrefix = "Bearer ";
    private readonly IConfiguration _configuration;
    private readonly IWebHostEnvironment _environment;

    public PortalApiBearerAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        IConfiguration configuration,
        IWebHostEnvironment environment)
        : base(options, logger, encoder)
    {
        _configuration = configuration;
        _environment = environment;
    }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var bypassInTesting = _environment.IsEnvironment("Testing")
            && _configuration.GetValue("Portal:BypassAuthInTesting", false)
            && !Request.Headers.ContainsKey("Authorization");

        if (bypassInTesting)
        {
            var testClaims = new[]
            {
                new Claim(ClaimTypes.NameIdentifier, "integration-test-client"),
                new Claim("scope", "portal.api")
            };

            var testIdentity = new ClaimsIdentity(testClaims, Scheme.Name);
            var testPrincipal = new ClaimsPrincipal(testIdentity);
            var testTicket = new AuthenticationTicket(testPrincipal, Scheme.Name);
            return AuthenticateResult.Success(testTicket);
        }

        var configuredToken = _configuration["Portal:ApiAuthToken"];
        if (string.IsNullOrWhiteSpace(configuredToken))
        {
            return AuthenticateResult.Fail("Portal API auth token is not configured.");
        }

        if (!Request.Headers.TryGetValue("Authorization", out var authHeaderValues))
        {
            return AuthenticateResult.NoResult();
        }

        var authHeader = authHeaderValues.ToString();
        if (!authHeader.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return AuthenticateResult.NoResult();
        }

        var token = authHeader[BearerPrefix.Length..].Trim();
        if (AgentTokens.IsAgentToken(token))
        {
            return await AuthenticateAgentAsync(token);
        }

        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(token),
                Encoding.UTF8.GetBytes(configuredToken)))
        {
            return AuthenticateResult.Fail("Invalid portal API bearer token.");
        }

        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "portal-ui-service"),
            new Claim("scope", "portal.api")
        };

        var identity = new ClaimsIdentity(claims, Scheme.Name);
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, Scheme.Name);

        return AuthenticateResult.Success(ticket);
    }

    private async Task<AuthenticateResult> AuthenticateAgentAsync(string token)
    {
        using var db = new NpgsqlConnection(_configuration.GetConnectionString("DefaultConnection"));
        var hostname = await db.QueryFirstOrDefaultAsync<string>(
            "SELECT Hostname FROM Endpoints WHERE TokenHash = @Hash", new { Hash = AgentTokens.Hash(token) });
        if (hostname is null)
        {
            return AuthenticateResult.Fail("Invalid agent token.");
        }

        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, $"agent:{hostname}"),
            new Claim("scope", "portal.agent"),
            new Claim(AgentTokens.HostClaim, hostname)
        ], Scheme.Name);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name));
    }
}