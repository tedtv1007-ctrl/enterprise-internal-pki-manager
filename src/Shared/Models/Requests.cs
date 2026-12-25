using System;
using System.Collections.Generic;

namespace EnterprisePKI.Shared.Models
{
    public class CertificateRequest
    {
        public Guid Id { get; set; }
        public string Requester { get; set; } = string.Empty;
        public string CSR { get; set; } = string.Empty;
        public string TemplateName { get; set; } = string.Empty;
        public string Status { get; set; } = "Pending"; // Pending, Approved, Rejected, Issued
        public Guid? CertificateId { get; set; }
        public DateTime RequestedAt { get; set; }
    }

    /// <summary>Portal's answer to a certificate request. Status is Issued, Rejected or Pending.</summary>
    public record CertificateRequestResult(Guid RequestId, string Status, Guid? CertificateId = null, string? Reason = null);

    public class Endpoint
    {
        public Guid Id { get; set; }
        public string Hostname { get; set; } = string.Empty;
        public string IPAddress { get; set; } = string.Empty;
        public string Type { get; set; } = string.Empty; // IIS, F5, K8s, etc.
    }

    public class DiscoveryReport
    {
        public string Hostname { get; set; } = string.Empty;
        public List<CertificateDiscovery> Certificates { get; set; } = new();

        /// <summary>Stores that were read completely. A certificate missing from one of these is gone from the host.</summary>
        public List<string> ScannedStores { get; set; } = new();
    }

    public class CertificateDiscovery
    {
        public string Thumbprint { get; set; } = string.Empty;
        public string StoreLocation { get; set; } = string.Empty; // "LocalMachine/Root" or "User:alice/My"
        public string CommonName { get; set; } = string.Empty;
        public DateTime NotBefore { get; set; }
        public DateTime NotAfter { get; set; }
        public string BindingInfo { get; set; } = string.Empty; // e.g. "1.1.1.1:443"
        public string IssuerDN { get; set; } = string.Empty;
        public string Algorithm { get; set; } = string.Empty;
        public int KeySize { get; set; }

        /// <summary>Where the host keeps the certificate: one of <see cref="CertificateSources"/>.</summary>
        public string Source { get; set; } = CertificateSources.Local;

        /// <summary>The root of the certificate's chain (itself if self-signed), or null if the host does not have it.</summary>
        public string? RootThumbprint { get; set; }

        /// <summary>The root is on the list of public CAs that Microsoft sends to Windows.</summary>
        public bool RootIsPublic { get; set; }

        /// <summary>A CA in the chain is published in the company's Active Directory.</summary>
        public bool HasActiveDirectoryCa { get; set; }
    }
}
