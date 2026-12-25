using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Collector.Tests;

internal static class TestCertificates
{
    private static readonly DateTimeOffset From = DateTimeOffset.UtcNow.AddDays(-1);
    private static readonly DateTimeOffset To = DateTimeOffset.UtcNow.AddDays(30);

    public static X509Certificate2 SelfSigned(string name, bool isCa = false) =>
        Request(name, RSA.Create(2048), isCa).CreateSelfSigned(From, To);

    public static X509Certificate2 IssuedBy(X509Certificate2 issuer, string name, bool isCa = false)
    {
        var key = RSA.Create(2048);
        return Request(name, key, isCa).Create(issuer, From, To, RandomNumberGenerator.GetBytes(8)).CopyWithPrivateKey(key);
    }

    private static CertificateRequest Request(string name, RSA key, bool isCa)
    {
        var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(isCa, false, 0, true));
        return request;
    }
}
