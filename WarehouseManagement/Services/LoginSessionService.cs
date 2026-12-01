using WarehouseManagement.Models;

namespace WarehouseManagement.Services;

public interface ILoginSessionStore
{
    Task CreateAsync(RefreshSession session);
    Task<bool> RenewAsync(string sessionId, int userId, string? role, DateTime expiresAt);
    Task RevokeAsync(string sessionId, int userId);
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
}
