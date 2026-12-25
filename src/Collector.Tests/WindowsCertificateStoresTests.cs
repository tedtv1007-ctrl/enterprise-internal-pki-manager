using System.Security.Cryptography.X509Certificates;
using EnterprisePKI.Collector.Services;
using EnterprisePKI.Shared.Models;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;
using Xunit.Abstractions;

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
public class WindowsCertificateStoresTests(ITestOutputHelper output)
{
    private static readonly Lazy<StoreScan> Scan = new(() => new WindowsCertificateStores(NullLogger<WindowsCertificateStores>.Instance).Read());

    /// <summary>Helps to explain a failure: where Windows keeps a certificate that the Collector did not find.</summary>
    private static IEnumerable<string> FindInRegistry(string thumbprint)
    {
        foreach (var path in new[] { @"SOFTWARE\Microsoft\SystemCertificates", @"SOFTWARE\Policies\Microsoft\SystemCertificates", @"SOFTWARE\Microsoft\EnterpriseCertificates" })
        {
            using var stores = Registry.LocalMachine.OpenSubKey(path);
            foreach (var name in stores?.GetSubKeyNames() ?? [])
            {
                using var key = stores!.OpenSubKey($@"{name}\Certificates\{thumbprint}");
                if (key is not null) yield return $@"{path}\{name}";
            }
        }
    }

    [WindowsFact]
    public void Read_FindsEveryCertificateWindowsShows()
    {
        foreach (var root in CertificateDiscoveryMapper.Map(Scan.Value).Where(c => c.StoreLocation == "LocalMachine/Root" && c.Source == CertificateSources.Local && !c.RootIsPublic))
        {
            output.WriteLine($"Root that Microsoft does not list: {root.Thumbprint} {root.CommonName}");
        }

        foreach (var name in new[] { StoreName.Root, StoreName.CertificateAuthority, StoreName.My })
        {
            using var store = new X509Store(name, StoreLocation.LocalMachine);
            store.Open(OpenFlags.ReadOnly);
            var storeName = name == StoreName.CertificateAuthority ? "LocalMachine/CA" : $"LocalMachine/{name}";

            Scan.Value.ScannedStores.Should().Contain(storeName);
            var found = Scan.Value.Certificates.Where(c => c.Store == storeName).Select(c => c.Certificate.Thumbprint).ToHashSet();
            var missing = store.Certificates.Where(c => !found.Contains(c.Thumbprint)).ToList();
            foreach (var certificate in missing)
            {
                output.WriteLine($"{storeName} misses {certificate.Thumbprint} {certificate.Subject}, kept in: {string.Join("; ", FindInRegistry(certificate.Thumbprint))}");
            }

            missing.Should().BeEmpty("the Collector must see everything Windows trusts in {0}", storeName);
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
