using System.Net;
using EnterprisePKI.Collector.Services;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Collector.Tests;

public class CollectorWorkerTests
{
    [Fact]
    public async Task Worker_SendsHeartbeat_EvenWhileDiscoveryIsStuck()
    {
        var portal = new RecordingPortal();
        var discovery = new Mock<IDiscoveryService>();
        discovery.Setup(d => d.DiscoverCertificatesAsync()).Returns(new TaskCompletionSource<List<EnterprisePKI.Shared.Models.CertificateDiscovery>>().Task);
        await using var services = new ServiceCollection()
            .AddTransient(_ => new ReportingService(new HttpClient(portal) { BaseAddress = new Uri("http://portal.test") }, NullLogger<ReportingService>.Instance))
            .BuildServiceProvider();
        using var worker = new CollectorWorker(NullLogger<CollectorWorker>.Instance, discovery.Object, Mock.Of<IDeploymentService>(), services);

        await worker.StartAsync(CancellationToken.None);

        (await portal.FirstPath.Task.WaitAsync(TimeSpan.FromSeconds(5))).Should().Be("/api/agent/heartbeat");
        await worker.StopAsync(new CancellationTokenSource(100).Token);
    }

    private sealed class RecordingPortal : HttpMessageHandler
    {
        public TaskCompletionSource<string> FirstPath { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            FirstPath.TrySetResult(request.RequestUri!.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
        }
    }
}
