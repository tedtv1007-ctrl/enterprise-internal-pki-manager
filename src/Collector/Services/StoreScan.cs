using System.Security.Cryptography.X509Certificates;
using EnterprisePKI.Shared.Models;

namespace EnterprisePKI.Collector.Services;

/// <param name="Store">For example "LocalMachine/Root" or "User:alice/My".</param>
/// <param name="Source">One of <see cref="CertificateSources"/>.</param>
internal sealed record StoredCertificate(X509Certificate2 Certificate, string Store, string Source);

/// <param name="ScannedStores">Stores that were read completely.</param>
/// <param name="PublicRoots">Thumbprints of the roots Microsoft trusts, whether or not this host has them.</param>
/// <param name="ActiveDirectoryCas">Thumbprints of the CAs published in Active Directory.</param>
internal sealed record StoreScan(
    IReadOnlyList<StoredCertificate> Certificates,
    IReadOnlyList<string> ScannedStores,
    HashSet<string> PublicRoots,
    HashSet<string> ActiveDirectoryCas);
