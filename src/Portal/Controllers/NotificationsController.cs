using EnterprisePKI.Portal.Services.Notifications;
using EnterprisePKI.Shared.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EnterprisePKI.Portal.Controllers;

[ApiController]
[Route("api/notifications")]
[Authorize]
[Produces("application/json")]
public class NotificationsController(IEnumerable<INotificationChannel> channels, ILogger<NotificationsController> logger) : ControllerBase
{
    /// <summary>Sends a test message to every configured channel and says which ones accepted it.</summary>
    [HttpPost("test")]
    [ProducesResponseType(typeof(IEnumerable<ChannelTestResult>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Test(CancellationToken cancellationToken)
    {
        var message = new NotificationMessage("PKI Manager: test message", ["Reminders about expiring certificates will arrive here."]);
        var results = new List<ChannelTestResult>();
        foreach (var channel in channels.Where(c => c.IsConfigured))
        {
            try
            {
                await channel.SendAsync(message, cancellationToken);
                results.Add(new ChannelTestResult(channel.Name, true, null));
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "The test message was not accepted by {Channel}", channel.Name);
                results.Add(new ChannelTestResult(channel.Name, false, ex.Message));
            }
        }

        return results.Count > 0
            ? Ok(results)
            : Conflict(new ApiError("NotConfigured", $"No channel is configured. Fill in {NotificationOptions.Section}."));
    }
}

public sealed record ChannelTestResult(string Channel, bool Delivered, string? Error);
