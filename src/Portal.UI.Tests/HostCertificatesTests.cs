using System.Net;
using Bunit;
using EnterprisePKI.Shared.Models;
using FluentAssertions;
using Portal.UI.Client.Pages;

namespace Portal.UI.Tests;

public class HostCertificatesTests : UiTestContext
{
    private void ApiReturns(int total, params InstalledCertificate[] certificates)
    {
        Api.Status = HttpStatusCode.OK;
        Api.Body = new PaginatedResult<InstalledCertificate> { Items = certificates, TotalCount = total, Page = 1, PageSize = 20 };
    }

    private static InstalledCertificate Root() => new()
    {
        Hostname = "WEB-01", Store = "LocalMachine/Root", Subject = "CN=Strange CA", IssuerDN = "CN=Strange CA", Thumbprint = "AB12",
        IssuerType = IssuerTypes.SelfSigned, InstallMethod = InstallMethods.Unknown, IsUnrecognizedRoot = true, NotAfter = DateTime.UtcNow.AddYears(1)
    };

    [Fact]
    public void ShowsWhereACertificateComesFrom()
    {
        ApiReturns(1, Root());

        var page = Render<HostCertificates>();

        page.WaitForAssertion(() => page.Markup.Should().ContainAll("WEB-01", "CN=Strange CA", "Self-signed", "Unknown (possibly manual)", "UNRECOGNIZED ROOT"));
    }

    [Fact]
    public void UnrecognizedRoots_AreAnnounced_AndCanBeShown()
    {
        ApiReturns(3, Root());
        var page = Render<HostCertificates>();
        page.WaitForAssertion(() => page.Find("[data-testid=unrecognized-roots]").TextContent.Should().Contain("3 trusted roots"));

        page.Find("[data-testid=show-unrecognized]").Click();

        page.WaitForAssertion(() => Api.Gets.Should().Contain(url => url.Contains("pageSize=20") && url.Contains("unrecognizedRoots=true")));
    }

    [Fact]
    public void NoUnrecognizedRoots_NoWarning()
    {
        ApiReturns(0);

        var page = Render<HostCertificates>();

        page.WaitForAssertion(() => Api.Gets.Should().HaveCount(2));
        page.FindAll("[data-testid=unrecognized-roots]").Should().BeEmpty();
    }
}
