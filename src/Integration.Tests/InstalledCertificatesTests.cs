using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using EnterprisePKI.Shared.Models;
using FluentAssertions;
using Integration.Tests.Fixtures;

namespace Integration.Tests;

public sealed class InstalledCertificatesTests : IClassFixture<PkiWebApplicationFactory>, IAsyncLifetime
{
    private readonly PkiWebApplicationFactory _factory;
    private readonly HttpClient _admin;
    private readonly string _host = $"HOST-{Guid.NewGuid():N}"[..20];
    private HttpClient _agent = null!;

    public InstalledCertificatesTests(PkiWebApplicationFactory factory)
    {
        _factory = factory;
        _admin = ClientWithToken("integration-tests-token");
    }

    public async Task InitializeAsync()
    {
        var response = await _admin.PostAsync($"/api/agents/{_host}/token", null);
        _agent = ClientWithToken((await response.Content.ReadFromJsonAsync<AgentToken>())!.Token);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private HttpClient ClientWithToken(string token)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static CertificateDiscovery Found(string store, string? thumbprint = null, Action<CertificateDiscovery>? with = null)
    {
        thumbprint ??= Guid.NewGuid().ToString("N").ToUpperInvariant();
        var certificate = new CertificateDiscovery
        {
            Thumbprint = thumbprint, RootThumbprint = thumbprint, StoreLocation = store, CommonName = $"CN={thumbprint}", IssuerDN = "CN=Some CA",
            Algorithm = "RSA", KeySize = 2048, NotBefore = DateTime.UtcNow.AddDays(-1), NotAfter = DateTime.UtcNow.AddDays(90)
        };
        with?.Invoke(certificate);
        return certificate;
    }

    private async Task ReportAsync(string[] scanned, params CertificateDiscovery[] certificates)
    {
        var response = await _agent.PostAsJsonAsync("/api/agent/discovery", new DiscoveryReport { ScannedStores = [.. scanned], Certificates = [.. certificates] });
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private async Task<PaginatedResult<InstalledCertificate>> ListAsync(string query = "") =>
        (await _admin.GetFromJsonAsync<PaginatedResult<InstalledCertificate>>($"/api/installed-certificates?hostname={_host}&{query}"))!;

    [Fact]
    public async Task Report_ShowsWhereEachCertificateComesFrom()
    {
        var policy = Found("LocalMachine/Root", with: c => c.Source = CertificateSources.GroupPolicy);
        var builtIn = Found("LocalMachine/Root", with: c => c.RootIsPublic = true);
        var suspicious = Found("LocalMachine/Root");
        await ReportAsync(["LocalMachine/Root"], policy, builtIn, suspicious);

        var items = (await ListAsync()).Items.ToDictionary(c => c.Thumbprint);

        items[policy.Thumbprint].InstallMethod.Should().Be(InstallMethods.GroupPolicy);
        items[builtIn.Thumbprint].Should().Match<InstalledCertificate>(c => c.IssuerType == IssuerTypes.Public && c.InstallMethod == InstallMethods.Windows && !c.IsUnrecognizedRoot);
        items[suspicious.Thumbprint].Should().Match<InstalledCertificate>(c =>
            c.IsUnrecognizedRoot && c.Hostname == _host && c.Store == "LocalMachine/Root" && c.IssuerDN == "CN=Some CA");
    }

    [Fact]
    public async Task List_CanBeFiltered()
    {
        var root = Found("User:alice/Root");
        var publicLeaf = Found("LocalMachine/My", with: c => { c.RootThumbprint = "PUBLIC"; c.RootIsPublic = true; });
        await ReportAsync(["LocalMachine/My", "User:alice/Root"], root, publicLeaf);

        (await ListAsync("unrecognizedRoots=true")).Items.Should().ContainSingle(c => c.Thumbprint == root.Thumbprint);
        (await ListAsync("issuerType=Public")).Items.Should().ContainSingle(c => c.Thumbprint == publicLeaf.Thumbprint);
        (await ListAsync("installMethod=Unknown")).TotalCount.Should().Be(2);
        (await ListAsync($"search={root.Thumbprint.ToLowerInvariant()}")).Items.Should().ContainSingle(c => c.Thumbprint == root.Thumbprint);
        (await ListAsync("search=%25")).TotalCount.Should().Be(0, "a percent sign is text to look for, not a wildcard");
    }

    [Fact]
    public async Task RemovedCertificate_DisappearsOnlyIfItsStoreWasRead()
    {
        await ReportAsync(["LocalMachine/Root", "User:alice/Root"], Found("LocalMachine/Root"), Found("User:alice/Root"));

        // Alice has logged off, so her store cannot be read.
        await ReportAsync(["LocalMachine/Root"]);

        (await ListAsync()).Items.Should().ContainSingle(c => c.Store == "User:alice/Root");
    }

    [Fact]
    public async Task TrustedRoots_DoNotFloodTheCertificateInventory()
    {
        var root = Found("LocalMachine/Root");
        var server = Found("LocalMachine/My");
        await ReportAsync(["LocalMachine/Root", "LocalMachine/My"], root, server);

        var inventory = await _admin.GetFromJsonAsync<PaginatedResult<Certificate>>("/api/certificates?pageSize=200");

        inventory!.Items.Should().NotContain(c => c.Thumbprint == root.Thumbprint);
        inventory.Items.Single(c => c.Thumbprint == server.Thumbprint).Should().Match<Certificate>(c => c.IssuerDN == "CN=Some CA" && c.Algorithm == "RSA" && c.KeySize == 2048);
    }

    [Fact]
    public async Task CertificateDeployedByThePortal_IsRecognised()
    {
        var thumbprint = Guid.NewGuid().ToString("N").ToUpperInvariant();
        var certificate = await (await _admin.PostAsJsonAsync("/api/certificates", new Certificate
        {
            CommonName = "app", SerialNumber = thumbprint, Thumbprint = thumbprint, IssuerDN = "CN=CA", Algorithm = "RSA", NotBefore = DateTime.UtcNow, NotAfter = DateTime.UtcNow.AddDays(9)
        })).Content.ReadFromJsonAsync<Certificate>();
        var job = await (await _admin.PostAsJsonAsync("/api/deployments/jobs", new DeploymentJob
        {
            CertificateId = certificate!.Id, TargetHostname = _host, StoreLocation = "My/LocalMachine"
        })).Content.ReadFromJsonAsync<DeploymentJob>();
        await _agent.PostAsJsonAsync($"/api/agent/jobs/{job!.Id}/status", new { Status = "Completed" });

        await ReportAsync(["LocalMachine/My"], Found("LocalMachine/My", thumbprint));

        (await ListAsync()).Items.Single().InstallMethod.Should().Be(InstallMethods.Portal);
    }

    [Fact]
    public async Task Report_FromAHostInAnotherTimeZone_IsAccepted()
    {
        var json = """
            {"scannedStores":["LocalMachine/My"],"certificates":[{"thumbprint":"TZ-1","storeLocation":"LocalMachine/My","commonName":"CN=tz",
             "notBefore":"2026-01-01T08:00:00+08:00","notAfter":"2027-01-01T08:00:00+08:00"}]}
            """;

        var response = await _agent.PostAsync("/api/agent/discovery", new StringContent(json, Encoding.UTF8, "application/json"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await ListAsync()).Items.Single().NotAfter.ToUniversalTime().Should().Be(new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc));
    }

    [Fact]
    public async Task Agents_CannotReadTheList() =>
        (await _agent.GetAsync("/api/installed-certificates")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
}
