using System.Net;
using System.Net.Http.Json;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Portal.UI.Client.Services;
using Radzen;

namespace Portal.UI.Tests;

/// <summary>Renders components against a fake Portal API.</summary>
public abstract class UiTestContext : BunitContext
{
    protected FakePortalApi Api { get; } = new();

    protected UiTestContext()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddRadzenComponents();
        Services.AddSingleton(new PkiApiClient(new HttpClient(Api) { BaseAddress = new Uri("http://portal.test") }));
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }
}

/// <summary>Answers 503 until told otherwise, and remembers what was posted.</summary>
public sealed class FakePortalApi : HttpMessageHandler
{
    public HttpStatusCode Status { get; set; } = HttpStatusCode.ServiceUnavailable;
    public object? Body { get; set; }
    public List<(string Path, string Body)> Posts { get; } = [];
    public List<string> Gets { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Method == HttpMethod.Post)
        {
            Posts.Add((request.RequestUri!.AbsolutePath, await request.Content!.ReadAsStringAsync(cancellationToken)));
        }
        else
        {
            Gets.Add(request.RequestUri!.PathAndQuery);
        }

        return new HttpResponseMessage(Status) { Content = Body is null ? null : JsonContent.Create(Body, Body.GetType()) };
    }
}
