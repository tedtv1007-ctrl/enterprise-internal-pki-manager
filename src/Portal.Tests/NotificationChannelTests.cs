using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using EnterprisePKI.Portal.Services.Notifications;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Portal.Tests;

public class NotificationChannelTests
{
    private static readonly NotificationMessage Message = new("Subject here", ["first item", "[click](http://evil.test) second"]);

    [Fact]
    public async Task Email_IsDeliveredToEveryRecipient()
    {
        using var server = new FakeSmtpServer();

        await Email(server).SendAsync(Message, CancellationToken.None);

        var received = await server.Received.WaitAsync(TimeSpan.FromSeconds(5));
        received.Should().ContainAll("MAIL FROM:<pki@corp.test>", "RCPT TO:<a@corp.test>", "RCPT TO:<b@corp.test>", "Subject: Subject here", "first item");
    }

    [Fact]
    public async Task Email_OneRecipientRefused_StillReachesTheOther()
    {
        using var server = new FakeSmtpServer(refuse: "a@corp.test");

        await Email(server).SendAsync(Message, CancellationToken.None);

        (await server.Received.WaitAsync(TimeSpan.FromSeconds(5))).Should().Contain("first item");
    }

    [Fact]
    public async Task Email_EveryRecipientRefused_IsAFailure()
    {
        using var server = new FakeSmtpServer(refuse: "@corp.test");

        await FluentActions.Awaiting(() => Email(server).SendAsync(Message, CancellationToken.None)).Should().ThrowAsync<Exception>();
    }

    private static EmailChannel Email(FakeSmtpServer server) => new(Options.Create(new NotificationOptions
    {
        Email = new() { Host = "127.0.0.1", Port = server.Port, Security = EmailSecurity.None, From = "pki@corp.test", To = ["a@corp.test", "b@corp.test"] }
    }), NullLogger<EmailChannel>.Instance);

    [Fact]
    public async Task Teams_PostsACard_WithoutInterpretingLinksInNames()
    {
        var handler = new RecordingHandler(HttpStatusCode.Accepted);

        await Teams(handler).SendAsync(Message, CancellationToken.None);

        handler.Uri.Should().Be("https://teams.test/hook?sig=secret");
        using var json = JsonDocument.Parse(handler.Body!);
        var attachment = json.RootElement.GetProperty("attachments")[0];
        attachment.GetProperty("contentType").GetString().Should().Be("application/vnd.microsoft.card.adaptive");
        var body = attachment.GetProperty("content").GetProperty("body");
        body[0].GetProperty("text").GetString().Should().Be("Subject here");
        body[2].GetProperty("type").GetString().Should().Be("RichTextBlock", "a plain TextBlock would turn the text into a link");
        body[2].GetProperty("inlines")[0].GetProperty("text").GetString().Should().Be("[click](http://evil.test) second");
    }

    [Fact]
    public async Task Teams_Refusal_IsAFailure_ThatDoesNotRevealTheSecretUrl()
    {
        var send = () => Teams(new RecordingHandler(HttpStatusCode.Forbidden)).SendAsync(Message, CancellationToken.None);

        (await send.Should().ThrowAsync<HttpRequestException>()).Which.Message.Should().Contain("403").And.NotContain("secret");
    }

    private static TeamsChannel Teams(HttpMessageHandler handler) =>
        new(new HttpClient(handler), Options.Create(new NotificationOptions { TeamsWebhookUrl = "https://teams.test/hook?sig=secret" }));

    [Fact] public void Options_NothingConfigured_IsValid() => new NotificationOptions().FindProblem().Should().BeNull();

    [Fact]
    public void Options_Mistakes_AreExplained()
    {
        static EmailOptions Email(Action<EmailOptions>? change = null)
        {
            var email = new EmailOptions { Host = "smtp.test", From = "pki@corp.test", To = ["a@corp.test"] };
            change?.Invoke(email);
            return email;
        }

        new NotificationOptions { Email = Email() }.FindProblem().Should().BeNull();
        new NotificationOptions { Email = Email(e => e.To = []) }.FindProblem().Should().Contain("Email:To");
        new NotificationOptions { Email = Email(e => e.From = "nonsense") }.FindProblem().Should().Contain("Email:From");
        new NotificationOptions { Email = Email(e => { e.UserName = "u"; e.Security = EmailSecurity.None; }) }.FindProblem().Should().Contain("unencrypted");
        new NotificationOptions { TeamsWebhookUrl = "http://teams.test" }.FindProblem().Should().Contain("https");
        new NotificationOptions { DaysBefore = [0] }.FindProblem().Should().Contain("DaysBefore");
    }

    private sealed class RecordingHandler(HttpStatusCode status) : HttpMessageHandler
    {
        public string? Uri { get; private set; }
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Uri = request.RequestUri!.ToString();
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(status);
        }
    }

    /// <summary>Accepts one message and returns everything the client sent.</summary>
    private sealed class FakeSmtpServer : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

        private readonly string? _refuse;

        public FakeSmtpServer(string? refuse = null)
        {
            _refuse = refuse;
            _listener.Start();
            Received = ReceiveAsync();
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
        public Task<string> Received { get; }

        private async Task<string> ReceiveAsync()
        {
            using var client = await _listener.AcceptTcpClientAsync();
            using var reader = new StreamReader(client.GetStream(), Encoding.UTF8);
            await using var writer = new StreamWriter(client.GetStream(), new UTF8Encoding(false)) { NewLine = "\r\n", AutoFlush = true };
            var log = new StringBuilder();
            var inData = false;
            await writer.WriteLineAsync("220 test");
            while (await reader.ReadLineAsync() is { } line)
            {
                log.AppendLine(line);
                if (inData && line != ".") continue;
                if (line == "QUIT") break;
                inData = line == "DATA";
                var refused = _refuse is not null && line.StartsWith("RCPT", StringComparison.Ordinal) && line.Contains(_refuse, StringComparison.Ordinal);
                await writer.WriteLineAsync(inData ? "354 go" : refused ? "550 unknown user" : "250 ok");
            }

            return log.ToString();
        }

        public void Dispose() => _listener.Stop();
    }
}
