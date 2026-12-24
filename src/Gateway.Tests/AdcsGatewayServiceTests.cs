using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using EnterprisePKI.Gateway.Services;
using EnterprisePKI.Shared.Interfaces;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Gateway.Tests;

public sealed class AdcsGatewayServiceTests : IDisposable
{
    private const string ProxyUrl = "http://windows-proxy:5050";
    private readonly RSA _key = RSA.Create(2048);

    public void Dispose() => _key.Dispose();

    private static AdcsGatewayService CreateService(HttpMessageHandler handler, string proxyUrl = ProxyUrl)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["AdcsProxy:Url"] = proxyUrl })
            .Build();
        return new AdcsGatewayService(NullLogger<AdcsGatewayService>.Instance, new HttpClient(handler), config);
    }

    private static string CreateCsr(RSA key, string cn = "app1.corp.local") =>
        new CertificateRequest($"CN={cn}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSigningRequestPem();

    /// <summary>Stands in for the CA: a real certificate for the given key.</summary>
    private static X509Certificate2 Issue(AsymmetricAlgorithm key, string cn = "app1.corp.local")
    {
        var request = key is ECDsa ec
            ? new CertificateRequest($"CN={cn}", ec, HashAlgorithmName.SHA256)
            : new CertificateRequest($"CN={cn}", (RSA)key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(90));
    }

    private static MockHandler ProxyReturning(string certificateBase64) =>
        new(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new { CertificateBase64 = certificateBase64 })
        });

    [Fact]
    public async Task Issue_ProxyReturnsCertificate_StoresTheIssuedCertificateBytes()
    {
        using var issued = Issue(_key);
        var service = CreateService(ProxyReturning(Convert.ToBase64String(issued.RawData)));

        var cert = await service.IssueCertificateAsync(CreateCsr(_key), "WebServer");

        cert.RawData.Should().Equal(issued.RawData);
    }

    [Fact]
    public async Task Issue_ProxyReturnsCertificate_ReadsDetailsFromTheCertificateItself()
    {
        using var issued = Issue(_key);
        var service = CreateService(ProxyReturning(Convert.ToBase64String(issued.RawData)));

        var cert = await service.IssueCertificateAsync(CreateCsr(_key), "WebServer");

        cert.CommonName.Should().Be("app1.corp.local");
        cert.SerialNumber.Should().Be(issued.SerialNumber);
        cert.Thumbprint.Should().Be(issued.Thumbprint);
        cert.IssuerDN.Should().Be(issued.Issuer);
        cert.NotBefore.Should().Be(issued.NotBefore.ToUniversalTime());
        cert.NotAfter.Should().Be(issued.NotAfter.ToUniversalTime());
        cert.Algorithm.Should().Be("RSA-2048");
        cert.KeySize.Should().Be(2048);
    }

    [Fact]
    public async Task Issue_EcdsaCertificate_ReportsEcdsaAlgorithm()
    {
        using var ec = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        using var issued = Issue(ec);
        var csr = new CertificateRequest("CN=app1.corp.local", ec, HashAlgorithmName.SHA256).CreateSigningRequestPem();
        var service = CreateService(ProxyReturning(Convert.ToBase64String(issued.RawData)));

        var cert = await service.IssueCertificateAsync(csr, "WebServer");

        cert.Algorithm.Should().Be("ECDSA-384");
        cert.KeySize.Should().Be(384);
    }

    [Fact]
    public async Task Issue_NoProxyConfigured_ReportsCaUnavailable()
    {
        var service = CreateService(new MockHandler(), proxyUrl: "");

        var act = () => service.IssueCertificateAsync(CreateCsr(_key), "WebServer");

        await act.Should().ThrowAsync<CertificateAuthorityUnavailableException>();
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.NotImplemented)]
    [InlineData(HttpStatusCode.Unauthorized)]
    public async Task Issue_ProxyFails_ReportsCaUnavailable(HttpStatusCode status)
    {
        var service = CreateService(new MockHandler(new HttpResponseMessage(status)));

        var act = () => service.IssueCertificateAsync(CreateCsr(_key), "WebServer");

        await act.Should().ThrowAsync<CertificateAuthorityUnavailableException>();
    }

    [Fact]
    public async Task Issue_ProxyUnreachable_ReportsCaUnavailable()
    {
        var service = CreateService(new MockHandler(exception: new HttpRequestException("refused")));

        var act = () => service.IssueCertificateAsync(CreateCsr(_key), "WebServer");

        await act.Should().ThrowAsync<CertificateAuthorityUnavailableException>();
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.UnprocessableEntity)]
    public async Task Issue_CaRefusesRequest_ReportsRejected(HttpStatusCode status)
    {
        var service = CreateService(new MockHandler(new HttpResponseMessage(status)));

        var act = () => service.IssueCertificateAsync(CreateCsr(_key), "WebServer");

        await act.Should().ThrowAsync<CertificateRequestRejectedException>();
    }

    [Theory]
    [InlineData("not a csr")]
    [InlineData("-----BEGIN CERTIFICATE REQUEST-----\nAAAA\n-----END CERTIFICATE REQUEST-----")]
    public async Task Issue_MalformedCsr_IsRejectedWithoutContactingCa(string csr)
    {
        var handler = new MockHandler(new HttpResponseMessage(HttpStatusCode.OK));

        var act = () => CreateService(handler).IssueCertificateAsync(csr, "WebServer");

        await act.Should().ThrowAsync<CertificateRequestRejectedException>();
        handler.Calls.Should().Be(0);
    }

    [Theory]
    [InlineData("")]
    [InlineData("AAAA")]
    [InlineData("MOCK_CERT_DATA_FROM_ADCS")]
    public async Task Issue_ProxyReturnsUnreadableCertificate_ReportsCaUnavailable(string certificateBase64)
    {
        var service = CreateService(ProxyReturning(certificateBase64));

        var act = () => service.IssueCertificateAsync(CreateCsr(_key), "WebServer");

        await act.Should().ThrowAsync<CertificateAuthorityUnavailableException>();
    }

    [Fact]
    public async Task Issue_CertificateIsForAnotherKey_ReportsCaUnavailable()
    {
        using var otherKey = RSA.Create(2048);
        using var issued = Issue(otherKey);
        var service = CreateService(ProxyReturning(Convert.ToBase64String(issued.RawData)));

        var act = () => service.IssueCertificateAsync(CreateCsr(_key), "WebServer");

        await act.Should().ThrowAsync<CertificateAuthorityUnavailableException>();
    }

    [Fact]
    public async Task Revoke_IsNotImplemented_DoesNotReportSuccess()
    {
        var act = () => CreateService(new MockHandler()).RevokeCertificateAsync("SN-12345", 1);

        await act.Should().ThrowAsync<NotSupportedException>();
    }
}

public class MockHandler : HttpMessageHandler
{
    private readonly HttpResponseMessage? _response;
    private readonly Exception? _exception;
    public int Calls { get; private set; }

    public MockHandler(HttpResponseMessage? response = null, Exception? exception = null)
    {
        _response = response;
        _exception = exception;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Calls++;
        if (_exception != null) throw _exception;
        return Task.FromResult(_response!);
    }
}
