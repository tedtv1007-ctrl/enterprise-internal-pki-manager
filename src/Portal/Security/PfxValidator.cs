using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace EnterprisePKI.Portal.Security;

public static class PfxValidator
{
    /// <summary>Returns what is wrong with the PFX, or null if it holds the expected certificate and its private key.</summary>
    public static string? FindProblem(string pfxBase64, string? password, string expectedThumbprint)
    {
        try
        {
            using var certificate = X509CertificateLoader.LoadPkcs12(
                Convert.FromBase64String(pfxBase64), password, X509KeyStorageFlags.EphemeralKeySet);

            if (!string.Equals(certificate.Thumbprint, expectedThumbprint, StringComparison.OrdinalIgnoreCase))
                return "The PFX does not contain the selected certificate.";

            return certificate.HasPrivateKey ? null : "The PFX does not contain the certificate's private key.";
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            return "The PFX could not be opened. Check the file and its password.";
        }
    }
}
