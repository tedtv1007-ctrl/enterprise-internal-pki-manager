using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using EnterprisePKI.Shared.Models;
using FluentAssertions;
using Integration.Tests.Fixtures;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using X509CertificateRequest = System.Security.Cryptography.X509Certificates.CertificateRequest;

namespace Integration.Tests;

/// <summary>Each Collector has its own token, and can only act for its own host.</summary>
public sealed class AgentAccessTests : IClassFixture<PkiWebApplicationFactory>
{
    private const string AdminToken = "integration-tests-token";
    private const string PfxPassword = "s3cret";
    private readonly PkiWebApplicationFactory _factory;
    private readonly HttpClient _admin;

    public AgentAccessTests(PkiWebApplicationFactory factory)
    {
        _factory = factory;
        _admin = ClientWithToken(factory, AdminToken);
    }

    private static HttpClient ClientWithToken(WebApplicationFactory<Program> factory, string token)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static string NewHost() => $"HOST-{Guid.NewGuid():N}"[..20];

    private async Task<HttpClient> RegisterAgentAsync(string hostname)
    {
        var response = await _admin.PostAsync($"/api/agents/{hostname}/token", null);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return ClientWithToken(_factory, (await response.Content.ReadFromJsonAsync<AgentToken>())!.Token);
    }

    private static X509Certificate2 NewCertificate()
    {
        using var key = RSA.Create(2048);
        return new X509CertificateRequest("CN=deploy.test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
    }

    private async Task<Guid> StoreCertificateAsync(string thumbprint, DateTime? notAfter = null)
    {
        var response = await _admin.PostAsJsonAsync("/api/certificates", new Certificate
        {
            CommonName = "deploy.test", SerialNumber = Guid.NewGuid().ToString("N"), Thumbprint = thumbprint, IssuerDN = "CN=CA",
            NotBefore = DateTime.UtcNow.AddDays(-60), NotAfter = notAfter ?? DateTime.UtcNow.AddDays(30), Algorithm = "RSA-2048", KeySize = 2048
        });
        return (await response.Content.ReadFromJsonAsync<Certificate>())!.Id;
    }

    private async Task<HttpResponseMessage> PostJobAsync(string host, Guid certificateId, byte[]? pfx, string password = PfxPassword) =>
        await _admin.PostAsJsonAsync("/api/deployments/jobs", new DeploymentJob
        {
            CertificateId = certificateId, TargetHostname = host, StoreLocation = "My/LocalMachine",
            PfxData = pfx is null ? null : Convert.ToBase64String(pfx), PfxPassword = password
        });

    private async Task<Guid> CreateJobAsync(string host)
    {
        using var certificate = NewCertificate();
        var id = await StoreCertificateAsync(certificate.Thumbprint);
        var response = await PostJobAsync(host, id, certificate.Export(X509ContentType.Pfx, PfxPassword));
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<DeploymentJob>())!.Id;
    }

    private async Task<string> JobStatusAsync(Guid id) =>
        (await _admin.GetFromJsonAsync<DeploymentJob>($"/api/deployments/jobs/id/{id}"))!.Status;

    [Fact]
    public async Task Agent_ReceivesOnlyItsOwnJobs_WithTheirSecrets()
    {
        var (hostA, hostB) = (NewHost(), NewHost());
        var agentA = await RegisterAgentAsync(hostA);
        var jobA = await CreateJobAsync(hostA.ToLowerInvariant());
        await CreateJobAsync(hostB);

        var jobs = await agentA.GetFromJsonAsync<List<DeploymentJob>>("/api/agent/jobs");

        var job = jobs.Should().ContainSingle().Subject;
        job.Id.Should().Be(jobA);
        job.PfxPassword.Should().Be(PfxPassword);
    }

    [Fact]
    public async Task Agent_CannotUpdateAnotherHostsJob()
    {
        var agentA = await RegisterAgentAsync(NewHost());
        var jobB = await CreateJobAsync(NewHost());

        var response = await agentA.PostAsJsonAsync($"/api/agent/jobs/{jobB}/status", new { Status = "Completed" });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await JobStatusAsync(jobB)).Should().Be("Pending");
    }

    [Fact]
    public async Task Agent_CompletesItsOwnJob()
    {
        var host = NewHost();
        var agent = await RegisterAgentAsync(host);
        var job = await CreateJobAsync(host);

        var response = await agent.PostAsJsonAsync($"/api/agent/jobs/{job}/status", new { Status = "Completed" });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await JobStatusAsync(job)).Should().Be("Completed");
    }

    [Fact]
    public async Task Agent_CannotChangeAFinishedJob()
    {
        var host = NewHost();
        var agent = await RegisterAgentAsync(host);
        var job = await CreateJobAsync(host);
        await agent.PostAsJsonAsync($"/api/agent/jobs/{job}/status", new { Status = "Completed" });

        var response = await agent.PostAsJsonAsync($"/api/agent/jobs/{job}/status", new { Status = "Failed" });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await JobStatusAsync(job)).Should().Be("Completed");
    }

    [Fact]
    public async Task Agent_InvalidJobStatus_ReturnsBadRequest()
    {
        var agent = await RegisterAgentAsync(NewHost());

        var response = await agent.PostAsJsonAsync($"/api/agent/jobs/{Guid.NewGuid()}/status", new { Status = "NotARealStatus" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("GET", "/api/certificates")]
    [InlineData("GET", "/api/deployments/jobs")]
    [InlineData("GET", "/api/agents")]
    [InlineData("GET", "/api/dashboard/stats")]
    [InlineData("POST", "/api/agents/SOME-HOST/token")]
    [InlineData("DELETE", "/api/agents/SOME-HOST/token")]
    public async Task Agent_CannotUseManagementEndpoints(string method, string path)
    {
        var agent = await RegisterAgentAsync(NewHost());

        var response = await agent.SendAsync(new HttpRequestMessage(new HttpMethod(method), path));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ManagementToken_CannotReadDeploymentSecrets()
    {
        var host = NewHost();
        await CreateJobAsync(host);

        (await _admin.GetAsync("/api/agent/jobs")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await _admin.GetAsync($"/api/deployments/jobs/{host}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ReissuingAToken_InvalidatesThePreviousOne()
    {
        var host = NewHost();
        var old = await RegisterAgentAsync(host);
        var current = await RegisterAgentAsync(host.ToLowerInvariant());

        (await old.GetAsync("/api/agent/jobs")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await current.GetAsync("/api/agent/jobs")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task RevokedToken_IsRefused()
    {
        var host = NewHost();
        var agent = await RegisterAgentAsync(host);

        (await _admin.DeleteAsync($"/api/agents/{host}/token")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await agent.GetAsync("/api/agent/jobs")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Heartbeat_ShowsTheAgentOnline()
    {
        var host = NewHost();
        var agent = await RegisterAgentAsync(host);
        (await FindAgentAsync(host)).Status.Should().Be("Offline");

        (await agent.PostAsync("/api/agent/heartbeat", null)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var reported = await FindAgentAsync(host);
        reported.Status.Should().Be("Online");
        reported.LastHeartbeat.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
    }

    private async Task<Agent> FindAgentAsync(string host) =>
        (await _admin.GetFromJsonAsync<PaginatedResult<Agent>>("/api/agents?pageSize=200"))!.Items.Single(a => a.Hostname == host);

    [Fact]
    public async Task Discovery_AddsCertificatesToTheInventory()
    {
        var agent = await RegisterAgentAsync(NewHost());
        var thumbprint = Guid.NewGuid().ToString("N");

        var response = await agent.PostAsJsonAsync("/api/agent/discovery", new DiscoveryReport
        {
            Certificates = [new() { Thumbprint = thumbprint, CommonName = "found.test", NotBefore = DateTime.UtcNow, NotAfter = DateTime.UtcNow.AddDays(90) }]
        });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var inventory = await _admin.GetFromJsonAsync<PaginatedResult<Certificate>>("/api/certificates?pageSize=200");
        inventory!.Items.Should().Contain(c => c.Thumbprint == thumbprint && c.Status == "Discovered");
    }

    [Fact]
    public async Task Discovery_ClaimingToBeAnotherHost_IsRefused()
    {
        var agent = await RegisterAgentAsync(NewHost());

        var response = await agent.PostAsJsonAsync("/api/agent/discovery", new DiscoveryReport { Hostname = NewHost() });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Discovery_HostWithoutCertificates_IsAccepted()
    {
        var agent = await RegisterAgentAsync(NewHost());

        var response = await agent.PostAsJsonAsync("/api/agent/discovery", new DiscoveryReport());

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task CreateJob_PfxHoldsADifferentCertificate_IsRefused()
    {
        using var certificate = NewCertificate();
        var id = await StoreCertificateAsync(Guid.NewGuid().ToString("N"));

        var response = await PostJobAsync(NewHost(), id, certificate.Export(X509ContentType.Pfx, PfxPassword));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadFromJsonAsync<ApiError>())!.Message.Should().Contain("does not contain");
    }

    [Fact]
    public async Task CreateJob_WrongPfxPassword_IsRefused()
    {
        using var certificate = NewCertificate();
        var id = await StoreCertificateAsync(certificate.Thumbprint);

        var response = await PostJobAsync(NewHost(), id, certificate.Export(X509ContentType.Pfx, PfxPassword), "wrong");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task CreateJob_PfxWithoutPrivateKey_IsRefused()
    {
        using var certificate = NewCertificate();
        using var publicOnly = X509CertificateLoader.LoadCertificate(certificate.RawData);
        var id = await StoreCertificateAsync(certificate.Thumbprint);

        var response = await PostJobAsync(NewHost(), id, publicOnly.Export(X509ContentType.Pfx, PfxPassword));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task CreateJob_UnknownCertificate_IsRefused()
    {
        var response = await PostJobAsync(NewHost(), Guid.NewGuid(), pfx: null);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task CertificatePastItsEndDate_IsReportedExpired()
    {
        var id = await StoreCertificateAsync(Guid.NewGuid().ToString("N"), notAfter: DateTime.UtcNow.AddDays(-1));

        var single = await _admin.GetFromJsonAsync<Certificate>($"/api/certificates/{id}");
        var list = await _admin.GetFromJsonAsync<PaginatedResult<Certificate>>("/api/certificates?pageSize=200");

        single!.Status.Should().Be("Expired");
        list!.Items.Single(c => c.Id == id).Status.Should().Be("Expired");
    }

    [Fact]
    public async Task RateLimit_IsCountedPerAgent()
    {
        var (hostA, hostB) = (NewHost(), NewHost());
        var limited = _factory.WithWebHostBuilder(b => b.UseSetting("Portal:RateLimiting:PermitLimit", "3"));
        var agentA = ClientWithToken(limited, (await RegisterAgentAsync(hostA)).DefaultRequestHeaders.Authorization!.Parameter!);
        var agentB = ClientWithToken(limited, (await RegisterAgentAsync(hostB)).DefaultRequestHeaders.Authorization!.Parameter!);

        for (var i = 0; i < 3; i++) await agentA.GetAsync("/api/agent/jobs");

        (await agentA.GetAsync("/api/agent/jobs")).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        (await agentB.GetAsync("/api/agent/jobs")).StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
