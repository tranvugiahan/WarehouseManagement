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

    public override Task RedirectToLogin(RedirectContext<CookieAuthenticationOptions> context)
    {
        if (context.HttpContext.Items.ContainsKey(IdleExpiredKey))
            context.Response.Headers["X-Session-Expired"] = "idle";

        if (context.Request.Headers["X-Requested-With"] == "XMLHttpRequest" ||
            context.Request.Headers["Sec-Fetch-Dest"] == "empty" ||
            context.Request.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        }

        var reason = context.HttpContext.Items.ContainsKey(IdleExpiredKey) ? "?reason=idle" : "";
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
        if (!DateTimeOffset.TryParse(activityText, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var lastActivity) ||
            DateTimeOffset.UtcNow - lastActivity >= TimeSpan.FromMinutes(timeoutOptions.CurrentValue.IdleMinutes))
        {
            context.HttpContext.Items[IdleExpiredKey] = true;
            await RejectAsync(context);
            return;
        }

        if (string.IsNullOrEmpty(sessionId) ||
            !int.TryParse(principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) ||
            !DateTimeOffset.TryParse(renewText, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var renewAfter) ||
            !await store.IsActiveAsync(sessionId, userId, role))
        {
            await RejectAsync(context);
            return;
        }

        // Automatic refresh and SSE reconnects must not count as user activity.
        if (string.Equals(context.Request.RouteValues["controller"] as string,
                "Notification", StringComparison.OrdinalIgnoreCase))
            return;

        if (renewAfter <= DateTimeOffset.UtcNow)
        {
            var expiresAt = await sessions.RenewAsync(sessionId, userId, role);
            if (expiresAt is null || !await store.IsActiveAsync(sessionId, userId, role))
            {
                await RejectAsync(context);
                return;
            }

            var identity = (ClaimsIdentity)principal!.Identity!;
            identity.RemoveClaim(identity.FindFirst("renew_after")!);
            identity.AddClaim(new Claim("renew_after", DateTimeOffset.UtcNow.Add(LoginSessionService.RenewInterval).ToString("O")));
            context.Properties.ExpiresUtc = expiresAt;
        }

        var activityClaim = principal!.FindFirst("last_activity")!;
        var sessionIdentity = (ClaimsIdentity)principal.Identity!;
        sessionIdentity.RemoveClaim(activityClaim);
        sessionIdentity.AddClaim(new Claim("last_activity", DateTimeOffset.UtcNow.ToString("O")));
        context.ShouldRenew = true;
    }

    private static async Task RejectAsync(CookieValidatePrincipalContext context)
    {
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync("MvcCookie");
    }
}
