using EnterprisePKI.Portal.Services;
using EnterprisePKI.Shared.Models;
using FluentAssertions;

namespace Portal.Tests;

public class CertificateOriginTests
{
    private const string Root = "AAAA", Leaf = "BBBB";
    private const string MicrosoftRoot2010 = "3B1EFD3A66EA28B16697394703A72CA340A05BD5";
    private static readonly HashSet<string> None = [];

    private static CertificateDiscovery Certificate(string thumbprint = Leaf, string? root = Root, string store = "LocalMachine/My",
        string source = CertificateSources.Local, bool isPublic = false, bool inAd = false) => new()
    {
        Thumbprint = thumbprint, RootThumbprint = root, StoreLocation = store, Source = source, RootIsPublic = isPublic, HasActiveDirectoryCa = inAd
    };

    private static string Issuer(CertificateDiscovery certificate, params string[] enterpriseRoots) =>
        CertificateOrigin.IssuerType(certificate, enterpriseRoots.ToHashSet(StringComparer.OrdinalIgnoreCase));

    [Fact] public void Issuer_Public() => Issuer(Certificate(isPublic: true)).Should().Be(IssuerTypes.Public);
    [Fact] public void Issuer_Microsoft() => Issuer(Certificate(root: MicrosoftRoot2010, isPublic: true)).Should().Be(IssuerTypes.Microsoft);
    [Fact] public void Issuer_RegisteredEnterpriseRoot() => Issuer(Certificate(), "aaaa").Should().Be(IssuerTypes.Enterprise);
    [Fact] public void Issuer_CaPublishedInActiveDirectory() => Issuer(Certificate(root: null, inAd: true)).Should().Be(IssuerTypes.Enterprise);
    [Fact] public void Issuer_PublicCaAlsoPublishedInActiveDirectory() => Issuer(Certificate(isPublic: true, inAd: true)).Should().Be(IssuerTypes.Public);
    [Fact] public void Issuer_SelfSigned() => Issuer(Certificate(thumbprint: Root)).Should().Be(IssuerTypes.SelfSigned);
    [Fact] public void Issuer_PrivateCaNobodyRegistered() => Issuer(Certificate()).Should().Be(IssuerTypes.Unknown);
    [Fact] public void Issuer_RootMissing() => Issuer(Certificate(root: null)).Should().Be(IssuerTypes.Unknown);

    private static string Method(CertificateDiscovery certificate, HashSet<string>? deployed = null) =>
        CertificateOrigin.InstallMethod(certificate, deployed ?? None);

    [Theory]
    [InlineData(CertificateSources.GroupPolicy, InstallMethods.GroupPolicy)]
    [InlineData(CertificateSources.ActiveDirectory, InstallMethods.ActiveDirectory)]
    [InlineData(CertificateSources.MicrosoftUpdate, InstallMethods.Windows)]
    public void Method_FollowsTheSource(string source, string expected) =>
        Method(Certificate(Root, store: "LocalMachine/Root", source: source)).Should().Be(expected);

    [Fact]
    public void Method_RootsThatComeWithWindows()
    {
        Method(Certificate(Root, store: "LocalMachine/Root", isPublic: true)).Should().Be(InstallMethods.Windows);
        Method(Certificate(MicrosoftRoot2010, MicrosoftRoot2010, "LocalMachine/Root")).Should().Be(InstallMethods.Windows);
    }

    [Fact]
    public void MicrosoftTestRoots_AreKnown_ButOthersInTheSameStoreAreNot()
    {
        const string testRoot = "8A334AA8052DD244A647306A76B8178FA215F344";
        Issuer(Certificate(testRoot, testRoot, "LocalMachine/Root")).Should().Be(IssuerTypes.Microsoft);
        Method(Certificate(testRoot, testRoot, "LocalMachine/Root")).Should().Be(InstallMethods.Windows);
        CertificateOrigin.IsUnrecognizedRoot("LocalMachine/Root", Issuer(Certificate(Root)), Method(Certificate(Root, store: "LocalMachine/Root"))).Should().BeTrue();
    }

    [Fact]
    public void Method_PublicCertificatesOthersAdded_AreNotCreditedToWindows()
    {
        Method(Certificate(isPublic: true)).Should().Be(InstallMethods.Unknown);
        Method(Certificate(Root, store: "User:alice/Root", isPublic: true)).Should().Be(InstallMethods.Unknown);
    }

    [Fact]
    public void Method_DeployedByThePortal() => Method(Certificate(), [Leaf]).Should().Be(InstallMethods.Portal);

    [Fact]
    public void Method_UnknownRoot() => Method(Certificate(Root, store: "LocalMachine/Root")).Should().Be(InstallMethods.Unknown);
}
