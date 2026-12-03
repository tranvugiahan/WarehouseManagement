using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace WarehouseManagement.Services;

public sealed class MvcCookieEvents(ILoginSessionStore store, LoginSessionService sessions) : CookieAuthenticationEvents
{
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
        if (string.IsNullOrEmpty(sessionId) ||
            !int.TryParse(principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) ||
            !DateTimeOffset.TryParse(renewText, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var renewAfter) ||
            !await store.IsActiveAsync(sessionId, userId, role))
        {
            await RejectAsync(context);
            return;
        }

        if (renewAfter > DateTimeOffset.UtcNow)
            return;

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
        context.ShouldRenew = true;
    }

    private static async Task RejectAsync(CookieValidatePrincipalContext context)
    {
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync("MvcCookie");
    }
}
