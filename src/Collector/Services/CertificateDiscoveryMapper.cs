using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using EnterprisePKI.Shared.Models;

namespace EnterprisePKI.Collector.Services;

/// <summary>Turns stored certificates into facts for the Portal, which decides what they mean.</summary>
internal static class CertificateDiscoveryMapper
{
    public static List<CertificateDiscovery> Map(StoreScan scan)
    {
        var all = new X509Certificate2Collection();
        foreach (var stored in scan.Certificates) all.Add(stored.Certificate);

        // The same certificate can be in one store twice, for example added by hand and by Group Policy.
        return scan.Certificates
            .GroupBy(c => (c.Store, c.Certificate.Thumbprint))
            .Select(copies => copies.FirstOrDefault(c => c.Source != CertificateSources.Local) ?? copies.First())
            .Select(c => Map(c, FindChain(c.Certificate, all), scan))
            .ToList();
    }

    private static CertificateDiscovery Map(StoredCertificate stored, List<X509Certificate2> chain, StoreScan scan)
    {
        var certificate = stored.Certificate;
        var root = chain[^1].SubjectName.RawData.AsSpan().SequenceEqual(chain[^1].IssuerName.RawData) ? chain[^1].Thumbprint : null;
        var (algorithm, keySize) = DescribeKey(certificate);

        return new CertificateDiscovery
        {
            Thumbprint = certificate.Thumbprint,
            CommonName = certificate.Subject,
            IssuerDN = certificate.Issuer,
            NotBefore = certificate.NotBefore.ToUniversalTime(),
            NotAfter = certificate.NotAfter.ToUniversalTime(),
            Algorithm = algorithm,
            KeySize = keySize,
            StoreLocation = stored.Store,
            Source = stored.Source,
            RootThumbprint = root,
            RootIsPublic = root is not null && scan.PublicRoots.Contains(root),
            HasActiveDirectoryCa = chain.Any(c => scan.ActiveDirectoryCas.Contains(c.Thumbprint))
        };
    }

    /// <summary>The certificate and its issuers, as far as this host has them. Nothing is downloaded and nothing is judged.</summary>
    private static List<X509Certificate2> FindChain(X509Certificate2 certificate, X509Certificate2Collection candidates)
    {
        using var chain = new X509Chain();
        chain.ChainPolicy.ExtraStore.AddRange(candidates);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.DisableCertificateDownloads = true;
        chain.ChainPolicy.VerificationFlags = X509VerificationFlags.AllFlags;
        try
        {
            chain.Build(certificate);
        }
        catch (CryptographicException)
        {
            // Report the certificate even if its chain cannot be worked out.
        }

        return chain.ChainElements.Count == 0 ? [certificate] : [.. chain.ChainElements.Select(e => e.Certificate)];
    }

    private static (string Algorithm, int KeySize) DescribeKey(X509Certificate2 certificate)
    {
        try
        {
            using var rsa = certificate.GetRSAPublicKey();
            if (rsa is not null) return ("RSA", rsa.KeySize);

            using var ecdsa = certificate.GetECDsaPublicKey();
            if (ecdsa is not null) return ("ECDSA", ecdsa.KeySize);
        }
        catch (CryptographicException)
        {
            // A key type this system does not support. Its identifier is still worth reporting.
        }

        return (certificate.PublicKey.Oid.FriendlyName ?? certificate.PublicKey.Oid.Value ?? "Unknown", 0);
    }
}
