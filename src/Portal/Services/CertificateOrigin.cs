using EnterprisePKI.Shared.Models;

namespace EnterprisePKI.Portal.Services;

/// <summary>Works out who issued a certificate and how it got onto a host, from the facts its Collector reports.</summary>
public static class CertificateOrigin
{
    // Microsoft's own roots. Some come with Windows but are not on its list of public CAs. Matched by thumbprint,
    // because anyone can put "Microsoft" in a certificate's name.
    private static readonly HashSet<string> MicrosoftRoots = new(StringComparer.OrdinalIgnoreCase)
    {
        "A43489159A520F0D93D032CCAF37E7FE20A8B419", // Microsoft Root Authority
        "CDD4EEAE6000AC7F40C3802C171E30148030C072", // Microsoft Root Certificate Authority
        "3B1EFD3A66EA28B16697394703A72CA340A05BD5", // Microsoft Root Certificate Authority 2010
        "8F43288AD272F3103B6FB1428485EA3014C0BCFE", // Microsoft Root Certificate Authority 2011
        "73A5E64A3BFF8316FF0EDCCC618A906E4EAE4D74", // Microsoft RSA Root Certificate Authority 2017
        "999A64C37FF47D9FAB95F14769891460EEC4C3C5", // Microsoft ECC Root Certificate Authority 2017
        "06F1AA330B927B753A40E68CDF22E34BCBEF3352", // Microsoft ECC Product Root Certificate Authority 2018
        "31F9FC8BA3805986B721EA7295C65B3A44534274", // Microsoft ECC TS Root Certificate Authority 2018
        "0119E81BE9A14CD8E22F40AC118C687ECBA3F4D8", // Microsoft Time Stamp Root Certificate Authority 2014
        "245C97DF7514E7CF2DF8BE72AE957B9E04741E85", // Copyright (c) 1997 Microsoft Corp.
        "7F88CD7223F3C813818C994614A89C99FA3B5247", // Microsoft Authenticode(tm) Root Authority

        // For test-signed and preview versions of Windows, but present on normal ones too.
        "2BD63D28D7BCD0E251195AEB519243C13142EBC3", // Microsoft Test Root Authority
        "8A334AA8052DD244A647306A76B8178FA215F344", // Microsoft Testing Root Certificate Authority 2010
        "A4B37F4F6DE956922273D5CB8E7E0AAFB7033B90", // Microsoft ECC Testing Root Certificate Authority 2017
        "F8DB7E1C16F1FFD4AAAD4AAD8DFF0F2445184AEB", // Microsoft Development Root Certificate Authority 2014
        "6CA22E5501CC80885FF281DD8B3338E89398EE18"  // Microsoft ECC Development Root Certificate Authority 2018
    };

    public static string IssuerType(CertificateDiscovery certificate, IReadOnlySet<string> enterpriseRoots)
    {
        var root = certificate.RootThumbprint;
        if (root is not null && enterpriseRoots.Contains(root)) return IssuerTypes.Enterprise;
        if (root is not null && MicrosoftRoots.Contains(root)) return IssuerTypes.Microsoft;
        if (certificate.RootIsPublic) return IssuerTypes.Public;
        if (certificate.HasActiveDirectoryCa) return IssuerTypes.Enterprise;
        return IsRoot(certificate) ? IssuerTypes.SelfSigned : IssuerTypes.Unknown;
    }

    public static string InstallMethod(CertificateDiscovery certificate, IReadOnlySet<string> deployedByPortal) => certificate.Source switch
    {
        CertificateSources.GroupPolicy => InstallMethods.GroupPolicy,
        CertificateSources.ActiveDirectory => InstallMethods.ActiveDirectory,
        CertificateSources.MicrosoftUpdate => InstallMethods.Windows,
        _ when certificate.StoreLocation == "LocalMachine/Root" && IsRoot(certificate)
            && (certificate.RootIsPublic || MicrosoftRoots.Contains(certificate.Thumbprint)) => InstallMethods.Windows,
        _ when certificate.StoreLocation == "LocalMachine/My" && deployedByPortal.Contains(certificate.Thumbprint) => InstallMethods.Portal,
        _ => InstallMethods.Unknown
    };

    public static bool IsUnrecognizedRoot(string store, string issuerType, string installMethod) =>
        store.EndsWith("/Root", StringComparison.Ordinal)
        && installMethod == InstallMethods.Unknown
        && issuerType is IssuerTypes.SelfSigned or IssuerTypes.Unknown;

    private static bool IsRoot(CertificateDiscovery certificate) =>
        string.Equals(certificate.Thumbprint, certificate.RootThumbprint, StringComparison.OrdinalIgnoreCase);
}
