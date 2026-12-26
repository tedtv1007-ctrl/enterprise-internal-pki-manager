using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Dapper;
using EnterprisePKI.Portal.Controllers;
using EnterprisePKI.Portal.Services.Notifications;
using FluentAssertions;
using Integration.Tests.Fixtures;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Integration.Tests;

public sealed class ExpiryNotificationTests(PkiWebApplicationFactory factory) : IClassFixture<PkiWebApplicationFactory>, IAsyncLifetime, IDisposable
{
    private readonly FakeChannel _email = new("Email"), _teams = new("Teams");
    private readonly MovableClock _clock = new();
    private readonly string _name = $"CN={Guid.NewGuid():N}";
    private NpgsqlConnection _db = null!;

    public async Task InitializeAsync()
    {
        _ = factory.Server; // creates the database
        _db = new NpgsqlConnection(factory.ConnectionString);
        await _db.OpenAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    public void Dispose() => _db.Dispose();

    private async Task RunAsync(params INotificationChannel[] channels)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection([new("ConnectionStrings:DefaultConnection", factory.ConnectionString)]).Build();
        await new ExpiryNotifier(configuration, channels, Options.Create(new NotificationOptions()), _clock, NullLogger<ExpiryNotifier>.Instance)
            .RunAsync(CancellationToken.None);
    }

    private int TimesAnnounced(FakeChannel channel) => channel.Sent.Count(m => m.Items.Any(i => i.Contains(_name)));

    private async Task<Guid> AddCertificateAsync(int daysLeft, string status = "Active")
    {
        var id = Guid.NewGuid();
        await _db.ExecuteAsync(
            @"INSERT INTO Certificates (Id, CommonName, SerialNumber, Thumbprint, IssuerDN, NotBefore, NotAfter, Algorithm, KeySize, Status)
              VALUES (@id, @_name, @key, @key, 'CN=CA', NOW() - INTERVAL '1 year', @NotAfter, 'RSA', 2048, @status)",
            new { id, _name, key = id.ToString("N"), NotAfter = _clock.GetUtcNow().UtcDateTime.AddDays(daysLeft), status });
        return id;
    }

    private async Task<Guid> AddHostAsync(string hostname, TimeSpan sinceHeartbeat)
    {
        var id = Guid.NewGuid();
        await _db.ExecuteAsync("INSERT INTO Endpoints (Id, Hostname, Type, LastHeartbeat) VALUES (@id, @hostname, 'Windows', NOW() - @sinceHeartbeat)",
            new { id, hostname, sinceHeartbeat });
        return id;
    }

    private Task AddDeploymentAsync(Guid certificate, Guid host, TimeSpan sinceSeen) => _db.ExecuteAsync(
        "INSERT INTO CertificateDeployments (CertificateId, EndpointId, LastSeen) VALUES (@certificate, @host, NOW() - @sinceSeen)", new { certificate, host, sinceSeen });

    [Fact]
    public async Task EachReminder_IsSentOnce()
    {
        await AddCertificateAsync(daysLeft: 20);
        await RunAsync(_email);
        await RunAsync(_email);
        TimesAnnounced(_email).Should().Be(1);

        _clock.Advance(TimeSpan.FromDays(7)); // 13 days left
        await RunAsync(_email);
        TimesAnnounced(_email).Should().Be(2);

        _clock.Advance(TimeSpan.FromDays(14)); // expired
        await RunAsync(_email);
        await RunAsync(_email);
        TimesAnnounced(_email).Should().Be(3);
    }

    [Fact]
    public async Task FailedChannel_IsRetried_WithoutRepeatingTheOther()
    {
        await AddCertificateAsync(daysLeft: 20);
        _teams.Fails = true;
        await RunAsync(_teams, _email);
        _teams.Fails = false;
        await RunAsync(_teams, _email);

        TimesAnnounced(_email).Should().Be(1);
        TimesAnnounced(_teams).Should().Be(1);
    }

    [Theory]
    [InlineData(60, "Active")]
    [InlineData(-90, "Active")]
    [InlineData(5, "Revoked")]
    public async Task CertificatesNobodyNeedsToActOn_AreLeftOut(int daysLeft, string status)
    {
        await AddCertificateAsync(daysLeft, status);
        await RunAsync(_email);
        TimesAnnounced(_email).Should().Be(0);
    }

    [Fact]
    public async Task DiscoveredCertificate_IsAnnouncedWithItsHost_EvenIfTheHostIsOffline()
    {
        var host = $"HOST-{Guid.NewGuid():N}"[..20];
        await AddDeploymentAsync(await AddCertificateAsync(5, "Discovered"), await AddHostAsync(host, TimeSpan.FromDays(20)), TimeSpan.FromDays(20));

        await RunAsync(_email);

        _email.Sent.SelectMany(m => m.Items).Should().ContainSingle(i => i.Contains(_name)).Which.Should().Contain($"on {host}");
    }

    [Fact]
    public async Task DiscoveredCertificate_RemovedFromItsHost_IsLeftOut()
    {
        await AddDeploymentAsync(await AddCertificateAsync(5, "Discovered"), await AddHostAsync($"H-{Guid.NewGuid():N}", TimeSpan.Zero), TimeSpan.FromDays(3));
        await RunAsync(_email);
        TimesAnnounced(_email).Should().Be(0);
    }

    [Theory]
    [InlineData("LocalMachine/Root", "Enterprise", 1)]
    [InlineData("LocalMachine/CA", "Enterprise", 1)]
    [InlineData("LocalMachine/Root", "Public", 0)]
    [InlineData("User:alice/My", "Enterprise", 0)]
    public async Task CompanyCas_AreAnnouncedOnce_ForAllHosts(string store, string issuerType, int expected)
    {
        var thumbprint = Guid.NewGuid().ToString("N");
        foreach (var _ in Enumerable.Range(0, 2))
        {
            await _db.ExecuteAsync(
                @"INSERT INTO InstalledCertificates (EndpointId, Store, Thumbprint, Subject, IssuerDN, NotAfter, IssuerType, InstallMethod, IsUnrecognizedRoot)
                  VALUES (@host, @store, @thumbprint, @_name, @_name, NOW() + INTERVAL '20 days', @issuerType, 'GroupPolicy', FALSE)",
                new { host = await AddHostAsync($"H-{Guid.NewGuid():N}", TimeSpan.Zero), store, thumbprint, _name, issuerType });
        }

        await RunAsync(_email);

        _email.Sent.SelectMany(m => m.Items).Count(i => i.Contains(_name) && i.Contains("company CA")).Should().Be(expected);
    }

    [Fact]
    public async Task TestEndpoint_ReportsEachChannel()
    {
        _teams.Fails = true;
        var client = factory.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<INotificationChannel>(_email).AddSingleton<INotificationChannel>(_teams))).CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "integration-tests-token");

        var response = await client.PostAsync("/api/notifications/test", null);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<List<ChannelTestResult>>()).Should().BeEquivalentTo(
            [new ChannelTestResult("Email", true, null), new ChannelTestResult("Teams", false, "channel is down")]);
    }

    [Fact]
    public async Task TestEndpoint_NothingConfigured_SaysSo()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "integration-tests-token");
        (await client.PostAsync("/api/notifications/test", null)).StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    private sealed class MovableClock : TimeProvider
    {
        private TimeSpan _offset;
        public void Advance(TimeSpan by) => _offset += by;
        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + _offset;
    }

    private sealed class FakeChannel(string name) : INotificationChannel
    {
        public bool Fails { get; set; }
        public List<NotificationMessage> Sent { get; } = [];
        public string Name => name;
        public bool IsConfigured => true;
        public int MaxItems => 1000;

        public Task SendAsync(NotificationMessage message, CancellationToken cancellationToken)
        {
            if (Fails) throw new HttpRequestException("channel is down");
            Sent.Add(message);
            return Task.CompletedTask;
        }
    }
}
