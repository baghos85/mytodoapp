namespace MyTodoApp.Application.Common;

/// <summary>
/// The Application's access to Identity users (SPEC 10.3), implemented in Infrastructure over <c>UserManager</c>.
/// Users are not exposed through <see cref="IAppDbContext"/>.
/// </summary>
public interface IIdentityService
{
    /// <summary>The user's email, or <c>null</c> if the user doesn't exist (e.g. deleted on another device).</summary>
    Task<string?> FindEmailAsync(Guid userId, CancellationToken ct);

    /// <summary>Whether the user exists (<c>false</c> e.g. after the account was deleted on another device).</summary>
    Task<bool> UserExistsAsync(Guid userId, CancellationToken ct);

    /// <summary>
    /// Whether <paramref name="password"/> is the user's current password. <c>false</c> if the user doesn't exist.
    /// Does not count towards lockout.
    /// </summary>
    Task<bool> CheckPasswordAsync(Guid userId, string password, CancellationToken ct);

    /// <summary>
    /// Permanently deletes the user's tasks, then their lists, then the Identity user, in one transaction
    /// (SPEC 10.4). Does nothing if the user doesn't exist.
    /// </summary>
    /// <exception cref="Domain.Common.ConflictException">
    /// The user's data kept changing concurrently (retried once first); nothing is deleted.
    /// </exception>
    Task DeleteUserAndDataAsync(Guid userId, CancellationToken ct);
}
