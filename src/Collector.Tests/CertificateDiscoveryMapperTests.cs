using EnterprisePKI.Collector.Services;
using EnterprisePKI.Shared.Models;
using FluentAssertions;

namespace Collector.Tests;

public class CertificateDiscoveryMapperTests
{
    private static List<CertificateDiscovery> Map(IReadOnlyList<StoredCertificate> certificates, string[]? publicRoots = null, string[]? adCas = null) =>
        CertificateDiscoveryMapper.Map(new StoreScan(certificates, [], [.. publicRoots ?? []], [.. adCas ?? []]));

    [Fact]
    public void Map_ReportsTheCertificatesOwnFacts_WithDatesInUtc()
    {
        using var certificate = TestCertificates.SelfSigned("app.test");

        var found = Map([new(certificate, "LocalMachine/My", CertificateSources.Local)]).Should().ContainSingle().Subject;

        found.Thumbprint.Should().Be(certificate.Thumbprint);
        found.CommonName.Should().Be("CN=app.test");
        found.IssuerDN.Should().Be("CN=app.test");
        found.StoreLocation.Should().Be("LocalMachine/My");
        found.Algorithm.Should().Be("RSA");
        found.KeySize.Should().Be(2048);
        found.NotBefore.Should().Be(certificate.NotBefore.ToUniversalTime()).And.BeIn(DateTimeKind.Utc);
        found.NotAfter.Should().Be(certificate.NotAfter.ToUniversalTime()).And.BeIn(DateTimeKind.Utc);
    }

    [Fact]
    public void Map_SelfSignedCertificate_IsItsOwnRoot()
    {
        using var certificate = TestCertificates.SelfSigned("app.test");

        Map([new(certificate, "LocalMachine/My", CertificateSources.Local)])[0].RootThumbprint.Should().Be(certificate.Thumbprint);
    }

    [Fact]
    public void Map_FindsTheRootThroughAnIntermediateInAnotherStore()
    {
        using var root = TestCertificates.SelfSigned("Root", isCa: true);
        using var other = TestCertificates.SelfSigned("Other Root", isCa: true);
        using var intermediate = TestCertificates.IssuedBy(root, "Issuing", isCa: true);
        using var leaf = TestCertificates.IssuedBy(intermediate, "app.test");

        var found = Map(
        [
            new(leaf, "LocalMachine/My", CertificateSources.Local),
            new(intermediate, "LocalMachine/CA", CertificateSources.Local),
            new(root, "LocalMachine/Root", CertificateSources.Local),
            new(other, "LocalMachine/Root", CertificateSources.Local)
        ], publicRoots: [root.Thumbprint]);

        found.Single(c => c.Thumbprint == leaf.Thumbprint).Should().Match<CertificateDiscovery>(c => c.RootThumbprint == root.Thumbprint && c.RootIsPublic);
        found.Single(c => c.Thumbprint == other.Thumbprint).RootIsPublic.Should().BeFalse();
    }

    [Fact]
    public void Map_RootNotOnTheHost_LeavesTheRootEmpty()
    {
        using var root = TestCertificates.SelfSigned("Absent Root", isCa: true);
        using var leaf = TestCertificates.IssuedBy(root, "app.test");

        Map([new(leaf, "LocalMachine/My", CertificateSources.Local)])[0].RootThumbprint.Should().BeNull();
    }

    [Fact]
    public void Map_CertificateFromACaPublishedInActiveDirectory_SaysSo()
    {
        using var ca = TestCertificates.SelfSigned("Corp CA", isCa: true);
        using var leaf = TestCertificates.IssuedBy(ca, "app.test");

        var found = Map([new(leaf, "LocalMachine/My", CertificateSources.Local), new(ca, "LocalMachine/Root", CertificateSources.ActiveDirectory)], adCas: [ca.Thumbprint]);

        found.Should().OnlyContain(c => c.HasActiveDirectoryCa);
    }

    [Theory]
    [InlineData(CertificateSources.GroupPolicy)]
    [InlineData(CertificateSources.ActiveDirectory)]
    [InlineData(CertificateSources.MicrosoftUpdate)]
    public void Map_SameCertificateTwiceInOneStore_KeepsTheSourceThatExplainsIt(string source)
    {
        using var root = TestCertificates.SelfSigned("Root", isCa: true);

        var found = Map([new(root, "LocalMachine/Root", CertificateSources.Local), new(root, "LocalMachine/Root", source)]);

        found.Should().ContainSingle().Which.Source.Should().Be(source);
    }
}
