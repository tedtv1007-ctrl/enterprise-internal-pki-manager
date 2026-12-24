using System.Net;
using System.Text.Json;
using AngleSharp.Dom;
using Bunit;
using EnterprisePKI.Shared.Models;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Portal.UI.Client.Components.Dialogs;
using Radzen;

namespace Portal.UI.Tests;

public class CertificateRequestDialogTests : UiTestContext
{
    private const string Csr = "-----BEGIN CERTIFICATE REQUEST-----\nabc\n-----END CERTIFICATE REQUEST-----";
    private readonly List<object?> _closedWith = [];

    public CertificateRequestDialogTests()
    {
        // DialogService only reports a close for a dialog it opened.
        var dialogs = Services.GetRequiredService<DialogService>();
        _ = dialogs.OpenAsync<CertificateRequestDialog>("Request New Certificate");
        dialogs.OnClose += result => _closedWith.Add((object?)result);
    }

    private IRenderedComponent<CertificateRequestDialog> Submit(string requester = "ops@corp.local", string csr = Csr)
    {
        var dialog = Render<CertificateRequestDialog>();
        dialog.Find("[data-testid=cert-requester-input]").Change(requester);
        dialog.Find("[data-testid=cert-csr-input]").Change(csr);
        dialog.Find("[data-testid=cert-submit-btn]").Click();
        return dialog;
    }

    private static string ErrorIn(IRenderedComponent<CertificateRequestDialog> dialog) =>
        dialog.Find("[data-testid=cert-validation-error]").Text();

    [Theory]
    [InlineData("Issued")]
    [InlineData("Pending")]
    public void Submit_SendsTheRequestAndClosesWithThePortalsAnswer(string status)
    {
        var answer = new CertificateRequestResult(Guid.NewGuid(), status);
        (Api.Status, Api.Body) = (HttpStatusCode.Created, answer);

        Submit();

        var (path, body) = Api.Posts.Should().ContainSingle().Subject;
        path.Should().Be("/api/certificates/request");
        var sent = JsonSerializer.Deserialize<CertificateRequest>(body, JsonSerializerOptions.Web)!;
        sent.Requester.Should().Be("ops@corp.local");
        sent.CSR.Should().Be(Csr);
        sent.TemplateName.Should().Be("WebServer");
        _closedWith.Should().Equal(answer);
    }

    [Fact]
    public void Rejected_KeepsDialogOpenAndShowsReason()
    {
        (Api.Status, Api.Body) = (HttpStatusCode.Created,
            new CertificateRequestResult(Guid.NewGuid(), "Rejected", Reason: "The CSR is not valid."));

        var dialog = Submit();

        ErrorIn(dialog).Should().Contain("The CSR is not valid.");
        _closedWith.Should().BeEmpty();
    }

    [Fact]
    public void ApiFailure_KeepsDialogOpenAndSaysNothingWasSubmitted()
    {
        var dialog = Submit();

        ErrorIn(dialog).Should().Contain("could not be submitted");
        _closedWith.Should().BeEmpty();
    }

    [Theory]
    [InlineData("", Csr)]
    [InlineData("ops@corp.local", "")]
    public void MissingField_ShowsErrorAndSendsNothing(string requester, string csr)
    {
        var dialog = Submit(requester, csr);

        ErrorIn(dialog).Should().Contain("required");
        Api.Posts.Should().BeEmpty();
    }
}
