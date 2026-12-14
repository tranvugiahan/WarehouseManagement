using Microsoft.AspNetCore.Identity;
using WarehouseManagement.Models;

namespace WarehouseManagement.Services;

public interface IUserStore
{
    Task<IReadOnlyList<User>> ListAsync();
    Task<User?> FindAsync(string identifier);
    Task<User?> FindActiveByIdAsync(int userId);
    Task<User?> TryRecordLoginAsync(int userId, string expectedPasswordHash);
    Task<User?> TryUpdatePasswordAsync(int userId, string expectedPasswordHash, string newPasswordHash);
    Task<bool> CreateAsync(User user, int createdBy);
    Task<User?> FindByIdAsync(int userId);
    Task<bool> UpdateAccountAsync(User user, int updatedBy, bool passwordChanged, bool revokeSessions = false);
    Task ResetPasswordAsync(User user, int resetBy);
    Task<DeactivateUserResult> DeactivateAsync(int userId, int deactivatedBy);
    Task<ActivateUserResult> ActivateAsync(int userId, int activatedBy);
}

public sealed record LoginResult(int UserId, string FullName, string Role, string SessionId, DateTime ExpiresAt);

public sealed class AuthService(IUserStore users, IPasswordHasher<User> passwordHasher,
    LoginSessionService sessions, WarehouseDbContext db)
{
    private static readonly User DummyUser = new();
    private static readonly Lazy<string> DummyPasswordHash = new(() =>
        new PasswordHasher<User>().HashPassword(DummyUser, "dummy-timing-guard-value"));

    public async Task<LoginResult?> LoginAsync(string identifier, string password)
    {
        if (string.IsNullOrWhiteSpace(identifier) || string.IsNullOrEmpty(password))
            return null;

        var user = await users.FindAsync(identifier.Trim());
        if (user is null || user.Status != "ACTIVE" ||
            user.Role is not ("ADMIN" or "MANAGER" or "EMPLOYEE"))
        {
            VerifyPasswordSafe(DummyUser, DummyPasswordHash.Value, password);
            return null;
        }

        if (!VerifyPasswordSafe(user, user.PasswordHash, password))
            return null;

        await using var transaction = await db.Database.BeginTransactionAsync();
        var activeUser = await users.TryRecordLoginAsync(user.Id, user.PasswordHash);
        if (activeUser is null)
            return null;

        var result = await sessions.CreateAsync(activeUser);
        await transaction.CommitAsync();
        return result;
    }

    public async Task<LoginResult?> ChangePasswordAsync(int userId, string currentPassword, string newPassword)
    {
        if (string.IsNullOrEmpty(currentPassword) || string.IsNullOrEmpty(newPassword))
            return null;

        var user = await users.FindActiveByIdAsync(userId);
        if (user is null)
        {
            VerifyPasswordSafe(DummyUser, DummyPasswordHash.Value, currentPassword);
            return null;
        }

        if (!VerifyPasswordSafe(user, user.PasswordHash, currentPassword))
            return null;

        var newHash = passwordHasher.HashPassword(user, newPassword);
        await using var transaction = await db.Database.BeginTransactionAsync();
        var updatedUser = await users.TryUpdatePasswordAsync(user.Id, user.PasswordHash, newHash);
        if (updatedUser is null)
            return null;

        await sessions.RevokeAllAsync(updatedUser.Id);
        var rotatedSession = await sessions.CreateAsync(updatedUser);
        await transaction.CommitAsync();
        return rotatedSession;
    }

    private bool VerifyPasswordSafe(User user, string passwordHash, string providedPassword)
    {
        try
        {
            return passwordHasher.VerifyHashedPassword(user, passwordHash, providedPassword)
                != PasswordVerificationResult.Failed;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
