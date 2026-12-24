using System.Net;
using System.Net.Http.Json;
using EnterprisePKI.Portal.Services;
using EnterprisePKI.Shared.Models;
using FluentAssertions;
using Integration.Tests.Fixtures;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests;

public class CertificateIssuanceTests(PkiWebApplicationFactory factory) : IClassFixture<PkiWebApplicationFactory>
{
    private HttpClient PortalWithGatewayAnswering(HttpStatusCode status, object body) =>
        factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
            s.AddHttpClient<GatewayService>().ConfigurePrimaryHttpMessageHandler(() => new StubGateway(status, body))))
        .CreateClient();

    private static CertificateRequest NewRequest() =>
        new() { Requester = "issuance-test", CSR = "csr", TemplateName = "WebServer" };

    [Fact]
    public async Task RejectedRequest_IsRecordedAsRejected_AndExplainsWhy()
    {
        var client = PortalWithGatewayAnswering(HttpStatusCode.UnprocessableEntity,
            new ApiError("RequestRejected", "The CSR is not valid."));

        var response = await client.PostAsJsonAsync("/api/certificates/request", NewRequest());

        var result = await response.Content.ReadFromJsonAsync<CertificateRequestResult>();
        result!.Status.Should().Be("Rejected");
        result.Reason.Should().Be("The CSR is not valid.");
        result.CertificateId.Should().BeNull();
        var stored = await client.GetFromJsonAsync<CertificateRequest>($"/api/certificates/requests/{result.RequestId}");
        stored!.Status.Should().Be("Rejected");
    }

    [Fact]
    public async Task IssuedRequest_IsLinkedToTheStoredCertificate()
    {
        var thumbprint = Guid.NewGuid().ToString("N");
        var client = PortalWithGatewayAnswering(HttpStatusCode.OK, new Certificate
        {
            CommonName = "app1.corp.local", SerialNumber = thumbprint, Thumbprint = thumbprint, IssuerDN = "CN=CA",
            NotBefore = DateTime.UtcNow, NotAfter = DateTime.UtcNow.AddDays(90), Algorithm = "RSA-2048", KeySize = 2048
        });

        var response = await client.PostAsJsonAsync("/api/certificates/request", NewRequest());

        var result = await response.Content.ReadFromJsonAsync<CertificateRequestResult>();
        result!.Status.Should().Be("Issued");
        var certificate = await client.GetFromJsonAsync<Certificate>($"/api/certificates/{result.CertificateId}");
        certificate!.Thumbprint.Should().Be(thumbprint);
    }

    private sealed class StubGateway(HttpStatusCode status, object body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = JsonContent.Create(body, body.GetType()) });
    }
}
