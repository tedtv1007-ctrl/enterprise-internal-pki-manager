using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Portal.UI.Client.Pages;

namespace Portal.UI.Tests;

/// <summary>When the Portal API fails, a page must say so. It must never show invented data.</summary>
public class ApiFailureTests : UiTestContext
{
    [Fact] public void Certificates() => ShowsErrorWithoutData<Certificates>("internal.enterprise.com");
    [Fact] public void Hosts() => ShowsErrorWithoutData<HostCertificates>("No certificates");
    [Fact] public void Agents() => ShowsErrorWithoutData<Agents>("WIN-COLLECTOR-01");
    [Fact] public void Deployments() => ShowsErrorWithoutData<Deployments>("WIN-IIS-PROD-02");
    [Fact] public void Dashboard() => ShowsErrorWithoutData<Home>("Total Certificates");

    private void ShowsErrorWithoutData<TPage>(string inventedText) where TPage : IComponent
    {
        var page = Render<TPage>();

        page.WaitForAssertion(() => page.FindAll("[data-testid=load-error]").Should().ContainSingle());
        page.Markup.Should().NotContain(inventedText);
    }
}
