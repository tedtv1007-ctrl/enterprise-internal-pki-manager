using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using EnterprisePKI.Shared.Interfaces;
using EnterprisePKI.Shared.Models;
using X509CertificateRequest = System.Security.Cryptography.X509Certificates.CertificateRequest;

namespace EnterprisePKI.Gateway.Services
{
    /// <summary>
    /// Submits CSRs to ADCS through the Windows Agent. Every failure is reported by an exception:
    /// this service never makes up a certificate.
    /// </summary>
    public class AdcsGatewayService : ICertificateAuthority
    {
        private readonly ILogger<AdcsGatewayService> _logger;
        private readonly HttpClient _httpClient;
        private readonly string _proxyUrl;

        public AdcsGatewayService(ILogger<AdcsGatewayService> logger, HttpClient httpClient, IConfiguration config)
        {
            _logger = logger;
            _httpClient = httpClient;
            _proxyUrl = config["AdcsProxy:Url"] ?? "";
        }

        public async Task<Certificate> IssueCertificateAsync(string csr, string templateName)
        {
            var requestedKey = ReadCsrPublicKey(csr);

            if (string.IsNullOrWhiteSpace(_proxyUrl))
            {
                throw new CertificateAuthorityUnavailableException("AdcsProxy:Url is not configured.");
            }

            var issued = await SubmitToProxyAsync(csr, templateName);
            return ToCertificate(issued, requestedKey);
        }

        public Task<bool> RevokeCertificateAsync(string serialNumber, int reason)
        {
            // The Windows Agent has no revocation endpoint yet, so nothing can be revoked at the CA.
            throw new NotSupportedException("Certificate revocation is not implemented.");
        }

        private static byte[] ReadCsrPublicKey(string csr)
        {
            try
            {
                // Also verifies the CSR's signature, i.e. that the requester holds the private key.
                return X509CertificateRequest.LoadSigningRequestPem(csr, HashAlgorithmName.SHA256)
                    .PublicKey.ExportSubjectPublicKeyInfo();
            }
            catch (Exception ex) when (ex is ArgumentException or CryptographicException or NotSupportedException)
            {
                throw new CertificateRequestRejectedException("The CSR is not a valid PEM-encoded PKCS#10 request.", ex);
            }
        }

        private async Task<string?> SubmitToProxyAsync(string csr, string templateName)
        {
            _logger.LogInformation("Forwarding CSR to Windows Proxy at {Url}", _proxyUrl);
            try
            {
                using var response = await _httpClient.PostAsJsonAsync($"{_proxyUrl.TrimEnd('/')}/api/adcs/submit", new
                {
                    Csr = csr,
                    Template = templateName,
                    CaConfig = "Internal-CA-Config" // Should come from config
                });

                if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity)
                {
                    throw new CertificateRequestRejectedException("The CA refused the certificate request.");
                }

                if (!response.IsSuccessStatusCode)
                {
                    throw new CertificateAuthorityUnavailableException($"The ADCS proxy returned {(int)response.StatusCode}.");
                }

                return (await response.Content.ReadFromJsonAsync<ProxyResponse>())?.CertificateBase64;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                throw new CertificateAuthorityUnavailableException("The ADCS proxy could not be reached or gave an unreadable answer.", ex);
            }
        }

        private static Certificate ToCertificate(string? certificateBase64, byte[] requestedKey)
        {
            X509Certificate2 certificate;
            try
            {
                certificate = X509CertificateLoader.LoadCertificate(Convert.FromBase64String(certificateBase64 ?? ""));
            }
            catch (Exception ex) when (ex is FormatException or CryptographicException)
            {
                throw new CertificateAuthorityUnavailableException("The ADCS proxy did not return a readable certificate.", ex);
            }

            using (certificate)
            {
                if (!certificate.PublicKey.ExportSubjectPublicKeyInfo().AsSpan().SequenceEqual(requestedKey))
                {
                    throw new CertificateAuthorityUnavailableException("The certificate returned does not match the key in the CSR.");
                }

                var (algorithm, keySize) = DescribeKey(certificate);
                return new Certificate
                {
                    Id = Guid.NewGuid(),
                    CommonName = certificate.GetNameInfo(X509NameType.SimpleName, forIssuer: false),
                    SerialNumber = certificate.SerialNumber,
                    Thumbprint = certificate.Thumbprint,
                    IssuerDN = certificate.Issuer,
                    NotBefore = certificate.NotBefore.ToUniversalTime(),
                    NotAfter = certificate.NotAfter.ToUniversalTime(),
                    Algorithm = algorithm,
                    KeySize = keySize,
                    RawData = certificate.RawData,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };
            }
        }

        private static (string Algorithm, int KeySize) DescribeKey(X509Certificate2 certificate)
        {
            using var rsa = certificate.GetRSAPublicKey();
            if (rsa is not null) return ($"RSA-{rsa.KeySize}", rsa.KeySize);

            using var ecdsa = certificate.GetECDsaPublicKey();
            if (ecdsa is not null) return ($"ECDSA-{ecdsa.KeySize}", ecdsa.KeySize);

            var oid = certificate.PublicKey.Oid;
            return (oid.FriendlyName ?? oid.Value ?? "Unknown", 0);
        }

        private sealed class ProxyResponse
        {
            public string? CertificateBase64 { get; set; }
        }
    }
}
