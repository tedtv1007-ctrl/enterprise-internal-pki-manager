using EnterprisePKI.Portal.Services.Notifications;
using FluentAssertions;

namespace Portal.Tests;

public class ExpiryMessageTests
{
    private static readonly DateTime Now = new(2026, 6, 1, 1, 0, 0, DateTimeKind.Utc);
    private static readonly int[] DaysBefore = [30, 14, 7, 1];

    private static ExpiringCertificate Certificate(DateTime notAfter, string name = "CN=app.test", bool isCa = false, params string[] hosts) =>
        new() { Thumbprint = "AB12", Name = name, NotAfter = notAfter, IsCa = isCa, Hosts = hosts };

    [Theory]
    [InlineData("2026-07-02", null)] // 31 days
    [InlineData("2026-07-01", 30)]
    [InlineData("2026-06-16", 30)]
    [InlineData("2026-06-15", 14)]
    [InlineData("2026-06-08", 7)]
    [InlineData("2026-06-02", 1)]
    [InlineData("2026-06-01T12:00:00", 1)] // later today
    [InlineData("2026-06-01T00:30:00", 0)] // expired half an hour ago
    [InlineData("2026-05-20", 0)]
    public void Reminder_IsTheLastOneReached(string notAfter, int? expected) =>
        ExpiryMessage.Reminder(DateTime.Parse(notAfter, System.Globalization.CultureInfo.InvariantCulture), Now, DaysBefore).Should().Be(expected);

    [Fact]
    public void Message_PutsTheMostUrgentFirst_AndNamesTheHosts()
    {
        var message = ExpiryMessage.Create(
        [
            Certificate(Now.AddDays(20), "CN=later"),
            Certificate(Now.AddDays(-1), "CN=gone", hosts: ["WEB-01", "WEB-02"]),
            Certificate(Now.AddDays(5), "CN=Corp Root", isCa: true)
        ], Now, maxItems: 10);

        message.Subject.Should().Be("PKI Manager: 1 certificate expired, 2 expiring soon");
        message.Items.Should().Equal(
            "EXPIRED 2026-05-31: CN=gone (on WEB-01, WEB-02)",
            "5 days left, 2026-06-06: CN=Corp Root [company CA: every certificate it issued stops working too]",
            "20 days left, 2026-06-21: CN=later");
    }

    [Fact]
    public void Message_LongLists_AreCutWithACount()
    {
        var hosts = Enumerable.Range(1, 8).Select(i => $"H{i}").ToArray();
        var message = ExpiryMessage.Create([.. Enumerable.Range(1, 12).Select(i => Certificate(Now.AddDays(i), $"CN={i}", hosts: hosts))], Now, maxItems: 10);

        message.Items.Should().HaveCount(11);
        message.Items[0].Should().Be("1 day left, 2026-06-02: CN=1 (on H1, H2, H3, H4, H5 and 3 more)");
        message.Items[^1].Should().Be("...and 2 more. See the certificate inventory.");
    }

    [Fact]
    public void Message_NamesFromHosts_CannotForgeLines() =>
        ExpiryMessage.Create([Certificate(Now.AddDays(5), "CN=x\r\nEXPIRED: CN=fake")], Now, 10).Items.Single().Should().NotContainAny("\r", "\n");
}
