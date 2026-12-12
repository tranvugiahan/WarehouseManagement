using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WarehouseManagement.Models;
using WarehouseManagement.Services;

namespace WarehouseManagement.Controllers;

[Authorize(AuthenticationSchemes = "MvcCookie", Roles = "ADMIN,MANAGER,EMPLOYEE")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public class NotificationController(
    NotificationService notifications,
    INotificationBroadcaster broadcaster,
    IHostApplicationLifetime lifetime) : Controller
{
    private static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(25);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [HttpGet]
    public async Task<IActionResult> Summary(CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store, no-cache";
        Response.Headers.Pragma = "no-cache";

        var summary = await notifications.GetSummaryAsync(User, cancellationToken: cancellationToken);
        if (summary is null)
            return Forbid();

        return Ok(summary);
    }

    [HttpGet]
    public async Task Stream(CancellationToken cancellationToken)
    {
        if (!DashboardPolicy.TryResolveActor(User, out _, out _))
        {
            Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        Response.Headers.ContentType = "text/event-stream; charset=utf-8";
        Response.Headers.CacheControl = "no-store, no-cache";
        Response.Headers.Pragma = "no-cache";
        Response.Headers["X-Accel-Buffering"] = "no";

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            HttpContext.RequestAborted,
            lifetime.ApplicationStopping);
        // Periodic reconnects revalidate the session even if the tab stays open.
        linkedCts.CancelAfter(TimeSpan.FromMinutes(5));
        var ct = linkedCts.Token;

        using var subscription = broadcaster.Subscribe(out var reader);

        try
        {
            var initialPayload = JsonSerializer.Serialize(new
            {
                version = broadcaster.Version
            }, JsonOptions);

            await Response.WriteAsync($"retry: 5000\nevent: ready\ndata: {initialPayload}\n\n", ct);
            await Response.Body.FlushAsync(ct);

            while (!ct.IsCancellationRequested)
            {
                using var heartbeatCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                heartbeatCts.CancelAfter(HeartbeatInterval);
                try
                {
                    if (!await reader.WaitToReadAsync(heartbeatCts.Token))
                        break;

                    NotificationChangeEvent? latest = null;
                    while (reader.TryRead(out var item))
                        latest = item;

                    var payload = JsonSerializer.Serialize(latest, JsonOptions);
                    await Response.WriteAsync($"event: notifications-changed\ndata: {payload}\n\n", ct);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested && heartbeatCts.IsCancellationRequested)
                {
                    await Response.WriteAsync(": heartbeat\n\n", ct);
                }
                await Response.Body.FlushAsync(ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Client disconnected, session revalidation is due or host is stopping.
        }
    }
}
