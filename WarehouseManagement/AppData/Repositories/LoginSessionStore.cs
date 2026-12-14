using Microsoft.EntityFrameworkCore;
using WarehouseManagement.Models;
using WarehouseManagement.Services;

namespace WarehouseManagement.AppData.Repositories;

public sealed class LoginSessionStore(WarehouseDbContext db) : ILoginSessionStore
{
    public async Task CreateAsync(RefreshSession session)
    {
        db.RefreshSessions.Add(session);
        await db.SaveChangesAsync();
    }

    public async Task<bool> RenewAsync(string sessionId, int userId, string? role, DateTime expiresAt) =>
        await db.RefreshSessions
            .Where(session => session.Id == sessionId && session.UserId == userId &&
                session.RevokedAt == null && session.ExpiresAt > DateTime.UtcNow &&
                db.Users.Any(user => user.Id == userId && user.Status == "ACTIVE" && user.Role == role))
            .ExecuteUpdateAsync(setters => setters.SetProperty(session => session.ExpiresAt, expiresAt)) == 1;

    public async Task RevokeAsync(string sessionId, int userId)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var updated = await db.RefreshSessions
            .Where(session => session.Id == sessionId && session.UserId == userId && session.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(session => session.RevokedAt, DateTime.UtcNow));
        if (updated == 1)
        {
            db.AuditLogs.Add(new AuditLog { UserId = userId, Action = "LOGOUT", Module = "AUTH" });
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
    }

    public Task RevokeSilentAsync(string sessionId, int userId) =>
        db.RefreshSessions
            .Where(session => session.Id == sessionId && session.UserId == userId && session.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(session => session.RevokedAt, DateTime.UtcNow));

    public Task RevokeAllForUserAsync(int userId) =>
        db.RefreshSessions
            .Where(session => session.UserId == userId && session.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(session => session.RevokedAt, DateTime.UtcNow));

    public Task<bool> IsActiveAsync(string sessionId, int userId, string? role) =>
        db.RefreshSessions.AnyAsync(session => session.Id == sessionId && session.UserId == userId &&
            session.RevokedAt == null && session.ExpiresAt > DateTime.UtcNow &&
            db.Users.Any(user => user.Id == userId && user.Status == "ACTIVE" && user.Role == role));
}
