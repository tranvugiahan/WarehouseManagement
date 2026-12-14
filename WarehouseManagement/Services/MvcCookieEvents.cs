using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Options;

namespace WarehouseManagement.Services;

public sealed class MvcCookieEvents(ILoginSessionStore store, LoginSessionService sessions,
    IOptionsMonitor<SessionTimeoutOptions> timeoutOptions) : CookieAuthenticationEvents
{
    private const string IdleExpiredKey = "SessionIdleExpired";
    private const string SessionInvalidKey = "SessionInvalid";

    public override Task RedirectToLogin(RedirectContext<CookieAuthenticationOptions> context)
    {
        var expiredReason = context.HttpContext.Items.ContainsKey(IdleExpiredKey)
            ? "idle"
            : context.HttpContext.Items.ContainsKey(SessionInvalidKey)
                ? "invalid"
                : null;
        if (expiredReason is not null)
            context.Response.Headers["X-Session-Expired"] = expiredReason;

        if (IsNonDocumentRequest(context.Request))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        }

        var reason = expiredReason is not null ? $"?reason={expiredReason}" : "";
        context.Response.Redirect($"{context.Request.PathBase}/Auth/Login{reason}");
        return Task.CompletedTask;
    }

    public override Task RedirectToAccessDenied(RedirectContext<CookieAuthenticationOptions> context)
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    }

    public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
    {
        var principal = context.Principal;
        var sessionId = principal?.FindFirstValue("sid");
        var role = principal?.FindFirstValue(ClaimTypes.Role);
        var renewText = principal?.FindFirstValue("renew_after");
        var activityText = principal?.FindFirstValue("last_activity");
        if (string.IsNullOrEmpty(sessionId) ||
            !int.TryParse(principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) ||
            !DateTimeOffset.TryParse(renewText, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var renewAfter) ||
            !DateTimeOffset.TryParse(activityText, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var lastActivity))
        {
            context.HttpContext.Items[SessionInvalidKey] = true;
            await RejectAsync(context);
            return;
        }

        var now = DateTimeOffset.UtcNow;
        if (now - lastActivity >= TimeSpan.FromMinutes(timeoutOptions.CurrentValue.IdleMinutes))
        {
            await store.RevokeSilentAsync(sessionId, userId);
            context.HttpContext.Items[IdleExpiredKey] = true;
            await RejectAsync(context);
            return;
        }

        if (!await store.IsActiveAsync(sessionId, userId, role))
        {
            context.HttpContext.Items[SessionInvalidKey] = true;
            await RejectAsync(context);
            return;
        }

        // Automatic page refreshes, notification polls and SSE reconnects must not count as user activity.
        if (IsBackgroundRefresh(context.Request))
            return;

        if (renewAfter <= now)
        {
            var expiresAt = await sessions.RenewAsync(sessionId, userId, role);
            if (expiresAt is null || !await store.IsActiveAsync(sessionId, userId, role))
            {
                context.HttpContext.Items[SessionInvalidKey] = true;
                await RejectAsync(context);
                return;
            }

            var identity = (ClaimsIdentity)principal!.Identity!;
            identity.RemoveClaim(identity.FindFirst("renew_after")!);
            identity.AddClaim(new Claim("renew_after", now.Add(LoginSessionService.RenewInterval).ToString("O")));
            context.Properties.ExpiresUtc = expiresAt;
        }

        var activityClaim = principal!.FindFirst("last_activity")!;
        var sessionIdentity = (ClaimsIdentity)principal.Identity!;
        sessionIdentity.RemoveClaim(activityClaim);
        sessionIdentity.AddClaim(new Claim("last_activity", now.ToString("O")));
        context.ShouldRenew = true;
    }

    private static bool IsEventStreamRequest(HttpRequest request) =>
        request.Headers.Accept.ToString().Contains("text/event-stream", StringComparison.OrdinalIgnoreCase);

    private static bool IsNonDocumentRequest(HttpRequest request) =>
        request.Headers["X-Requested-With"] == "XMLHttpRequest" ||
        request.Headers["Sec-Fetch-Dest"] == "empty" ||
        request.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase) ||
        IsEventStreamRequest(request);

    private static bool IsBackgroundRefresh(HttpRequest request) =>
        string.Equals(request.RouteValues["controller"] as string,
            "Notification", StringComparison.OrdinalIgnoreCase) ||
        (HttpMethods.IsGet(request.Method) &&
            (string.Equals(request.Headers["X-Auto-Refresh"], "1", StringComparison.Ordinal) ||
             string.Equals(request.Query["autoRefresh"], "1", StringComparison.Ordinal)));

    private static async Task RejectAsync(CookieValidatePrincipalContext context)
    {
        context.RejectPrincipal();
        // EventSource cannot inspect 401 headers or trigger navigation; preserve the cookie so the
        // next fetch or page navigation still surfaces the idle/invalid reason and clears it.
        if (!IsEventStreamRequest(context.Request))
            await context.HttpContext.SignOutAsync("MvcCookie");
    }
}
