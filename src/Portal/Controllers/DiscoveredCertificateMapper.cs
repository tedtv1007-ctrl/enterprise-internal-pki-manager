using EnterprisePKI.Shared.Models;

namespace EnterprisePKI.Portal.Controllers;

internal static class DiscoveredCertificateMapper
{
    public static Certificate ToUnmanagedCertificate(Guid certificateId, CertificateDiscovery discovery)
    {
        return new Certificate
        {
            Id = certificateId,
            CommonName = discovery.CommonName,
            SerialNumber = $"DISCOVERED-{discovery.Thumbprint}",
            Thumbprint = discovery.Thumbprint,
            IssuerDN = OrUnknown(discovery.IssuerDN),
            NotBefore = discovery.NotBefore.ToUniversalTime(),
            NotAfter = discovery.NotAfter.ToUniversalTime(),
            Algorithm = OrUnknown(discovery.Algorithm),
            KeySize = discovery.KeySize,
            Status = "Discovered"
        };
    }

    private static string OrUnknown(string value) => string.IsNullOrWhiteSpace(value) ? "Unknown" : value;
}
