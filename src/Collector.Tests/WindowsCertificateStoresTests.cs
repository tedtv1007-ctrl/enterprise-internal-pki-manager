using System.Security.Cryptography.X509Certificates;
using EnterprisePKI.Collector.Services;
using EnterprisePKI.Shared.Models;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;

namespace Collector.Tests;

public sealed class WindowsFactAttribute : FactAttribute
{
    public WindowsFactAttribute()
    {
        if (!OperatingSystem.IsWindows()) Skip = "Reads the real Windows certificate stores.";
    }
}

#pragma warning disable CA1416 // WindowsFact skips these tests on other systems.
/// <summary>Run against the machine's real stores. The only change is a temporary test certificate for the current user.</summary>
public class WindowsCertificateStoresTests
{
    private static readonly Lazy<StoreScan> Scan = new(() => new WindowsCertificateStores(NullLogger<WindowsCertificateStores>.Instance).Read());

    [WindowsFact]
    public void Read_FindsEveryCertificateWindowsShows()
    {
        foreach (var name in new[] { StoreName.Root, StoreName.CertificateAuthority, StoreName.My })
        {
            using var store = new X509Store(name, StoreLocation.LocalMachine);
            store.Open(OpenFlags.ReadOnly);
            var expected = store.Certificates.Select(c => c.Thumbprint).Distinct();
            var storeName = name == StoreName.CertificateAuthority ? "LocalMachine/CA" : $"LocalMachine/{name}";

            Scan.Value.ScannedStores.Should().Contain(storeName);
            Scan.Value.Certificates.Where(c => c.Store == storeName).Select(c => c.Certificate.Thumbprint).Should().Contain(expected);
        }
    }

    [WindowsFact]
    public void Read_FindsTheCurrentUsersOwnCertificates()
    {
        using var certificate = TestCertificates.SelfSigned("pki-manager-test-user-store");
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadWrite);
        store.Add(certificate);
        try
        {
            new WindowsCertificateStores(NullLogger<WindowsCertificateStores>.Instance).Read().Certificates
                .Should().Contain(c => c.Certificate.Thumbprint == certificate.Thumbprint && c.Store.StartsWith("User:") && c.Store.EndsWith("/My"));
        }
        finally
        {
            store.Remove(certificate);
        }
    }

    [WindowsFact]
    public void Read_KnowsTheRootsMicrosoftDistributes()
    {
        var updated = Scan.Value.Certificates.Where(c => c.Source == CertificateSources.MicrosoftUpdate).Select(c => c.Certificate.Thumbprint).ToList();

        updated.Should().NotBeEmpty();
        Scan.Value.PublicRoots.Should().Contain(updated).And.HaveCountGreaterThan(100, "the whole trust list is read, not only the roots already in use");
    }

    [WindowsFact]
    public void Map_CompletesForEveryCertificateOnTheMachine()
    {
        var found = CertificateDiscoveryMapper.Map(Scan.Value);

        found.Should().Contain(c => c.StoreLocation == "LocalMachine/Root" && c.RootThumbprint == c.Thumbprint && c.RootIsPublic);
    }
}
