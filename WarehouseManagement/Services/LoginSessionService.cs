using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using WarehouseManagement.Models;

namespace WarehouseManagement.Services;

public interface ILoginSessionStore
{
    Task CreateAsync(RefreshSession session);
    Task<bool> RenewAsync(string sessionId, int userId, string? role, DateTime expiresAt);
    Task RevokeAsync(string sessionId, int userId);
    Task RevokeSilentAsync(string sessionId, int userId);
    Task RevokeAllForUserAsync(int userId);
    Task<bool> IsActiveAsync(string sessionId, int userId, string? role);
}

public sealed class LoginSessionService(ILoginSessionStore sessions)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);
    public static readonly TimeSpan RenewInterval = TimeSpan.FromMinutes(15);

    public async Task<LoginResult> CreateAsync(User user)
    {
        var session = new RefreshSession
        {
            Id = Guid.NewGuid().ToString("N"),
            UserId = user.Id,
            ExpiresAt = DateTime.UtcNow.Add(Lifetime)
        };
        await sessions.CreateAsync(session);
        return new LoginResult(user.Id, user.FullName, user.Role, session.Id, session.ExpiresAt);
    }

    public async Task<DateTime?> RenewAsync(string sessionId, int userId, string? role)
    {
        var expiresAt = DateTime.UtcNow.Add(Lifetime);
        return await sessions.RenewAsync(sessionId, userId, role, expiresAt) ? expiresAt : null;
    }

    public Task RevokeAllAsync(int userId) => sessions.RevokeAllForUserAsync(userId);

    public static ClaimsPrincipal CreatePrincipal(LoginResult result, DateTimeOffset? now = null)
    {
        var issuedAt = now ?? DateTimeOffset.UtcNow;
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, result.UserId.ToString()),
            new Claim(ClaimTypes.Name, result.FullName),
            new Claim(ClaimTypes.Role, result.Role),
            new Claim("sid", result.SessionId),
            new Claim("last_activity", issuedAt.ToString("O")),
            new Claim("renew_after", issuedAt.Add(RenewInterval).ToString("O"))
        };
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "MvcCookie"));
    }

    public static AuthenticationProperties CreateAuthenticationProperties(LoginResult result) =>
        new() { IsPersistent = true, ExpiresUtc = result.ExpiresAt };
}
