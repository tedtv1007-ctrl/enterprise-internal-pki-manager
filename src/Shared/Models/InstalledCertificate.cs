namespace EnterprisePKI.Shared.Models;

/// <summary>A certificate in one certificate store of one host, and where it seems to come from.</summary>
public class InstalledCertificate
{
    public string Hostname { get; set; } = string.Empty;
    public string Store { get; set; } = string.Empty;
    public string Thumbprint { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    public string IssuerDN { get; set; } = string.Empty;
    public DateTime NotAfter { get; set; }
    public string IssuerType { get; set; } = IssuerTypes.Unknown;
    public string InstallMethod { get; set; } = InstallMethods.Unknown;

    /// <summary>The host trusts this CA, but nothing explains why. It could be used to impersonate any website.</summary>
    public bool IsUnrecognizedRoot { get; set; }

    public DateTime LastSeen { get; set; }
}

/// <summary>Where Windows keeps a certificate, which tells how it got there.</summary>
public static class CertificateSources
{
    public const string Local = "Local";
    public const string MicrosoftUpdate = "MicrosoftUpdate";
    public const string GroupPolicy = "GroupPolicy";
    public const string ActiveDirectory = "ActiveDirectory";
}

/// <summary>Who issued a certificate.</summary>
public static class IssuerTypes
{
    public const string Microsoft = "Microsoft";
    public const string Public = "Public";
    public const string Enterprise = "Enterprise";
    public const string SelfSigned = "SelfSigned";
    public const string Unknown = "Unknown";

}

/// <summary>How a certificate got onto a host. Unknown includes manual installation, which Windows does not record.</summary>
public static class InstallMethods
{
    public const string Windows = "Windows";
    public const string GroupPolicy = "GroupPolicy";
    public const string ActiveDirectory = "ActiveDirectory";
    public const string Portal = "Portal";
    public const string Unknown = "Unknown";

}
